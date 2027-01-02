using System.Diagnostics;
using System.Text.Json;

namespace PcAgent.Core;

/// <summary>Context the dispatcher needs from the host app.</summary>
public sealed class DispatcherOptions
{
    public required IOsLayer Os { get; init; }
    public required Func<AgentSettings> Settings { get; init; }
    /// <summary>v0.13.0 local settings save (GPU pasand app se
    /// badle to mehfooz ho). Host asal save deta hai.</summary>
    public Action? SaveSettings { get; init; }
    public required Func<bool> IsPaired { get; init; }
    public required string DeviceName { get; init; }
    public string AppVersion { get; init; } = Core.AppVersion.Current;
    public EmergencyStopState Stop { get; init; } = new();
    /// <summary>Gmail+password login session state. Default = logged out
    /// (fail closed): chat/voice/local work does not execute until the
    /// user logs in in the app. Host app supplies the live instance
    /// (the same one its LoginService owns).</summary>
    public LoginSessionState Session { get; init; } = new();
    public RateLimiter RateLimiter { get; init; } = new();
    public ActivityLog? Log { get; init; }
    public SecurityMonitor Security { get; init; } =
        new(new SecurityLog(null));
    public IpLookupClient IpLookup { get; init; } = new();
    /// <summary>Where evidence zips are written (app: %AppData%\PcAgent\evidence).</summary>
    public string EvidenceDirectory { get; init; } =
        Path.Combine(Path.GetTempPath(), "PcAgentEvidence");
    /// <summary>Durable task checkpoints (resume rule). Host supplies a
    /// DPAPI-protected store in the app data dir.</summary>
    public TaskCheckpointManager Tasks { get; init; } = new(
        new ProtectedJsonStore<TaskStoreDocument>(
            Path.Combine(Path.GetTempPath(),
                "PcAgentTasks-" + Guid.NewGuid().ToString("N") + ".json")));
    public WorkspaceManager Workspaces { get; init; } = new(
        new ProtectedJsonStore<WorkspaceStoreDocument>(
            Path.Combine(Path.GetTempPath(),
                "PcAgentWorkspaces-" + Guid.NewGuid().ToString("N") + ".json")),
        Path.GetTempPath());
    /// <summary>Health monitor (solve-first; shutdown only extreme danger).
    /// Host supplies the live instance (popup/email/state store);
    /// default is built from Os/Tasks/Security.</summary>
    public HealthMonitor? Health { get; set; }
    /// <summary>"Har cheez ka khyal" guardian. Host supplies the live
    /// instance (DPAPI state); default built from Os/Shell/Tasks.</summary>
    public CareManager? Care { get; set; }
    /// <summary>Muse-like shell (chats/memory/goals/schedules/
    /// proactive/approvals). Host supplies DPAPI-backed instance.</summary>
    public ShellManager Shell { get; init; } = new(
        new ProtectedJsonStore<ShellStoreDocument>(
            Path.Combine(Path.GetTempPath(),
                "PcAgentShell-" + Guid.NewGuid().ToString("N") + ".json")),
        Path.Combine(Path.GetTempPath(),
            "PcAgentShell-" + Guid.NewGuid().ToString("N")));
    public ConnectorRegistry Connectors { get; init; } = new(
        new ProtectedJsonStore<ConnectorStoreDocument>(
            Path.Combine(Path.GetTempPath(),
                "PcAgentConnectors-" + Guid.NewGuid().ToString("N") + ".json")));
    /// <summary>Comment reply policy guard (duplicate + rate limit).
    /// Host app data dir mein hash-only store deta hai.</summary>
    public CommentReplyGuard CommentGuard { get; init; } = new();
    /// <summary>v0.10.2 status patti + timer: har asal command
    /// yahan kaam/step/gintee deti hai, patti snapshot dikhati
    /// hai. Host app wahi instance patti ko deta hai.</summary>
    public WorkStatusTracker WorkStatus { get; init; } = new();
    /// <summary>Remote Help host session (consent wala full control).
    /// Host app live instance deta hai; default null = remote-help
    /// origin ki har command mana (fail closed).</summary>
    public RemoteHelpHostManager? RemoteHelp { get; init; }
    /// <summary>Sensitive/admin kaam par host ki apne laptop par
    /// ijazat poochne wala UI callback (command, wajah) -> haan/na.
    /// Null ho ya jawab na aye to mana — controller ka approved
    /// flag Remote Help mein kafi nahi hai.</summary>
    public Func<CommandObj, string, Task<bool>>? RemoteHelpApproval
    { get; init; }
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    public long UptimeSec => (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds;
}

/// <summary>
/// Transport-agnostic command dispatcher. Never throws: every command returns
/// a structured result/error per PROTOCOL.md. Safety order:
/// validation -> local-origin check -> emergency stop -> local-only/
/// secret-in-chat -> unknown type -> policy guard (hamesha mana) ->
/// permission center (category OFF = mana) -> comment reply policy ->
/// voice gate -> login gate (chat + voice + local) -> sensitive gate
/// (fresh login + approval) -> rate limit -> execute.
/// </summary>
public sealed partial class CommandDispatcher
{
    private readonly DispatcherOptions _opt;
    // v0.10.4: STOP pehle se ON ho (update/restart) to har command
    // par login revoke NAHI — warna STOP mein login karte hi agla
    // status check session khatam kar deta tha, login hota hi nahi
    // tha. Revoke sirf STOP dabne ki tabdeeli par.
    private bool _wasStopped;
    public HealthMonitor Health { get; }
    public CareManager Care { get; }

    public CommandDispatcher(DispatcherOptions options)
    {
        _opt = options;
        _wasStopped = options.Stop.IsStopped;
        Health = options.Health ?? CreateDefaultHealth(options);
        Care = options.Care ?? CreateDefaultCare(options);
    }

    /// <summary>Default health wiring from dispatcher dependencies.
    /// Sensor counts reuse the security monitor (unauthorized attempts).</summary>
    public static HealthMonitor CreateDefaultHealth(DispatcherOptions opt,
        IHealthAlertSink? sink = null, IHealthAlertEmailSender? email = null,
        ProtectedJsonStore<HealthStateDocument>? stateStore = null,
        Func<DateTimeOffset>? clock = null)
    {
        return new HealthMonitor(new HealthMonitorOptions
        {
            Settings = opt.Settings,
            Security = opt.Security,
            AlertSink = sink,
            EmailSender = email,
            StateStore = stateStore,
            Clock = clock,
            RunRepairAsync = (code, ct) => opt.Os.RunHealthRepairAsync(code, ct),
            BlockAttackerIpsAsync = async ct =>
            {
                var ips = opt.Security.Recent(200)
                    .Where(e => e.SourceIp is not null &&
                                e.Severity == "high")
                    .Select(e => e.SourceIp!).Distinct().Take(10).ToList();
                int blocked = 0;
                foreach (var ip in ips)
                {
                    try { await opt.Os.BlockIpAsync(ip, ct).ConfigureAwait(false); blocked++; }
                    catch { /* admin may be needed; reported via count */ }
                }
                return blocked;
            },
            ReadSignalsAsync = async ct =>
            {
                var snapshot = await opt.Os.HealthSignalsAsync(ct)
                    .ConfigureAwait(false);
                var since = DateTimeOffset.UtcNow.AddHours(-1);
                int unauthorized = opt.Security.Recent(200).Count(e =>
                    (e.Category.Contains("auth", StringComparison.OrdinalIgnoreCase) ||
                     e.Category.Contains("unknown_device", StringComparison.OrdinalIgnoreCase) ||
                     e.Category.Contains("pairing_failed", StringComparison.OrdinalIgnoreCase)) &&
                    DateTimeOffset.TryParse(e.TimeUtc, out var at) && at >= since);
                return snapshot with
                {
                    UnauthorizedLoginAttemptsRecent = Math.Max(
                        snapshot.UnauthorizedLoginAttemptsRecent, unauthorized),
                };
            },
            Actions = new HealthShutdownActions
            {
                CheckpointRunningTasksAsync = reason =>
                    Task.FromResult(opt.Tasks.PauseActive(reason)),
                WaitForVideoTasksAsync = async (wait, ct) =>
                {
                    var deadline = DateTimeOffset.UtcNow + wait;
                    while (DateTimeOffset.UtcNow < deadline)
                    {
                        var running = opt.Tasks.List(status: TaskStatuses.Active)
                            .Where(IsVideoTask).ToList();
                        if (running.Count == 0) return true;
                        await Task.Delay(TimeSpan.FromSeconds(5), ct)
                            .ConfigureAwait(false);
                    }
                    return opt.Tasks.List(status: TaskStatuses.Active)
                        .All(task => !IsVideoTask(task));
                },
                IsolateNetworkAsync = ct => opt.Os.IsolateNetworkAsync(ct),
                RestoreNetworkAsync = (adapters, ct) =>
                    opt.Os.RestoreNetworkAsync(adapters, ct),
                GracefulCloseAppsAsync = ct => opt.Os.GracefulCloseAppsAsync(ct),
                ExportEvidenceAsync = reason =>
                {
                    Directory.CreateDirectory(opt.EvidenceDirectory);
                    var dest = Path.Combine(opt.EvidenceDirectory,
                        "health-evidence-" +
                        DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss") + ".zip");
                    var result = EvidenceExporter.Export(
                        opt.Security.Log.FilePath, opt.Log?.FilePath, dest,
                        deviceName: opt.DeviceName);
                    return Task.FromResult<string?>(result.ZipPath);
                },
                ShutdownAsync = ct => opt.Os.PowerAsync("shutdown", ct),
                ScheduleWakeAsync = (plan, ct) =>
                    opt.Os.ScheduleWakeAsync(plan, ct),
                HibernateAsync = ct => opt.Os.HibernateAsync(ct),
            },
        });
    }

    /// <summary>Video edit/pipeline task detection for the bounded
    /// completion wait before a non-emergency health shutdown.</summary>
    public static bool IsVideoTask(TaskRecord task) =>
        task.Steps.Any(s => s.CommandType.StartsWith(
            "pipeline.", StringComparison.OrdinalIgnoreCase)) ||
        task.Title.Contains("video", StringComparison.OrdinalIgnoreCase) ||
        task.Title.Contains("capcut", StringComparison.OrdinalIgnoreCase) ||
        task.GoalSummary.Contains("video", StringComparison.OrdinalIgnoreCase) ||
        task.GoalSummary.Contains("capcut", StringComparison.OrdinalIgnoreCase);

    /// <param name="local">True only when called from this app's own UI
    /// (physical access). Remote transports must never pass true; a remote
    /// command claiming origin "local" is refused.</param>
    /// <summary>Default care wiring: Os signals/repairs/backup, shell
    /// approval queue, STOP gate, paused-task count.</summary>
    public static CareManager CreateDefaultCare(DispatcherOptions opt,
        ProtectedJsonStore<CareStateDocument>? stateStore = null,
        Func<DateTimeOffset>? clock = null)
    {
        return new CareManager(new CareManagerOptions
        {
            Settings = opt.Settings,
            Store = stateStore,
            Clock = clock,
            IsStopped = () => opt.Stop.IsStopped,
            PausedTaskCount = () => opt.Tasks.Paused().Count,
            ReadSignalsAsync = (deep, ct) => opt.Os.CareSignalsAsync(deep, ct),
            RunRepairAsync = (code, ct) => opt.Os.RunHealthRepairAsync(code, ct),
            CreateApproval = (title, detail) =>
            {
                opt.Shell.CreateApproval(title, detail, sensitive: true,
                    expiresMinutes: 1440);
                return true;
            },
            FolderReportAsync = ct => opt.Os.CareFolderReportAsync(ct),
            RunBackupAsync = (config, ct) =>
                opt.Os.RunCareBackupAsync(config, ct),
            LogEvent = (evt, detail) =>
                opt.Security.Record(evt, "info", null, null, detail),
        });
    }

    public async Task<ResultObj> DispatchAsync(CommandObj command,
        CancellationToken ct = default, bool local = false)
    {
        var sw = Stopwatch.StartNew();
        string id = string.IsNullOrWhiteSpace(command?.Id) ? Guid.NewGuid().ToString() : command.Id;
        string type = command?.Type ?? "";
        string? category = null;
        ResultObj result;
        // v0.10.2 status patti: asal kaam shuru hotay hi naam +
        // step + gintee + timer. Halat-check wali commands
        // (status/health/care/permission) patti nahi badaltin,
        // warna har check par "Mukammal" jhalakta rahega.
        var workId = BeginWorkStatus(command, id, type, local);
        try
        {
            result = await DispatchInnerAsync(command!, id, type, local,
                c => category = c, ct).ConfigureAwait(false);
        }
        catch (AgentException ex)
        {
            result = ex.ResultData is null
                ? ResultObj.Failure(id, ex.Code, ex.Message)
                : ResultObj.FailureWithData(id, ex.Code,
                    ex.Message, ex.ResultData);
        }
        catch (FileNotFoundException ex)
        {
            result = ResultObj.Failure(id, ErrorCodes.NotFound, ex.Message);
        }
        catch (DirectoryNotFoundException ex)
        {
            result = ResultObj.Failure(id, ErrorCodes.NotFound, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            result = ResultObj.Failure(id, ErrorCodes.OsError, ex.Message);
        }
        catch (OperationCanceledException)
        {
            result = ResultObj.Failure(id, ErrorCodes.Timeout, "Command timed out.");
        }
        catch (Exception ex)
        {
            // Asal wajah inner exception mein hoti hai (masalan
            // UIA type initializer) — sirf upar wala message
            // dikhane se jad kabhi nazar nahi ati thi.
            var detail = ex.Message;
            for (var inner = ex.InnerException; inner is not null;
                 inner = inner.InnerException)
                detail += " <- " + inner.GetType().Name + ": " +
                    inner.Message;
            result = ResultObj.Failure(id, ErrorCodes.Internal, detail);
        }
        sw.Stop();
        result.DurationMs = sw.ElapsedMilliseconds;
        if (!result.Ok && result.Report is null &&
            result.Error is not null)
        {
            // v0.9.7 rukna-report har failure ke saath: wajah,
            // kahan ruka, kya ho gaya, kya baqi, agla step.
            int? completed = null, total = null, failed = null;
            if (result.Data is System.Text.Json.Nodes.JsonObject d)
            {
                completed = d["completed"]?.GetValue<int?>();
                total = d["total"]?.GetValue<int?>();
                failed = d["failedIndex"]?.GetValue<int?>();
            }
            result.Report = JsonUtil.ToNode(StopReport.Build(
                result.Error.Code, type, result.Error.Message,
                completed, total, failed));
        }
        FinishWorkStatus(workId, command, type, result, local);
        // Remote Help: har command host ke remote-help log mein
        // (naam + nateeja, content kabhi nahi) aur banner ki
        // aakhri action/activity taaza.
        if (CommandOrigins.Parse(command?.Origin) ==
                CommandOrigin.RemoteHelp &&
            _opt.RemoteHelp is not null)
        {
            try
            {
                _opt.RemoteHelp.RecordCommand(type, result.Ok,
                    result.Error?.Code);
            }
            catch { /* log ki wajah se jawab na rukay */ }
        }
        _opt.Log?.Append(id, type, result.Ok, result.Error?.Code,
            result.DurationMs, category,
            CommandOrigins.Name(CommandOrigins.Parse(command?.Origin)),
            SafeWorkLabel(command, type));
        return result;
    }


    private static bool IsStatusCheckOnly(string type) =>
        type is CommandTypes.StatusPing or
            CommandTypes.HealthStatus or
            CommandTypes.CareStatus or
            CommandTypes.PermissionStatus;

    private static string? SafeOptString(JsonElement p, string name)
    {
        try { return OptString(p, name); } catch { return null; }
    }

    private static int? SafeOptInt(JsonElement p, string name)
    {
        try { return OptInt(p, name); } catch { return null; }
    }

    private static bool SafeOptBool(JsonElement p, string name)
    {
        try
        {
            return p.ValueKind == JsonValueKind.Object &&
                p.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.True;
        }
        catch { return false; }
    }

    /// <summary>Status patti ke liye kaam shuru karo. Naam/step/
    /// gintee mehfooz jagah se: params workName/workStep/
    /// workCompleted/workTotal (controller bara kaam 23/42 de
    /// sakta hai), bound task ka title/step, gui.batch actions,
    /// warna saade alfaaz mein command ka naam. Script/text/
    /// password/file content kabhi naam nahi banta.</summary>
    private string? BeginWorkStatus(CommandObj? command,
        string id, string type, bool local = false)
    {
        try
        {
            if (command is null || type.Length == 0)
                return null;
            // Fast-lane/status command aam tor par patti
            // session nahi banata (chal rahe kaam ke timer/
            // step ko nahi chhedega, akela ho to jhalak bhi
            // nahi). Magar wazeh workName/workStep ke saath
            // woh poore task ka asal step hai — pehli command
            // status check ho to bhi patti usi se nazar aye,
            // gintee/step naam wahi lage, darmiyan grace bhi
            // taza ho (timer reset ki jad yahi thi).
            var hasExplicitWork =
                SafeOptString(command.Params, "workName") is not null ||
                SafeOptString(command.Params, "workStep") is not null;
            if (!hasExplicitWork &&
                (IsStatusCheckOnly(type) ||
                 RelayReconnect.IsFastLane(type)))
                return null;
            // App ke andar ka local action chal rahe agent
            // task mein nahi ghusega aur usay band bhi nahi
            // karega; task na ho to apni chhoti report dega.
            if (local &&
                _opt.WorkStatus.Snapshot().ViewWorkButtonVisible)
                return null;
            var p = command.Params;
            // v0.10.7 poora task: wazeh workName/taskId hi
            // task ki pehchan hai; auto naam har command par
            // badalta hai, woh pehchan nahi banega warna
            // patti commands ke darmiyan gayab hoti rahegi.
            var explicitName = SafeOptString(p, "workName");
            var workName = explicitName ??
                SafeWorkLabel(command, type) ??
                PlainActivity.Describe(type, true);
            var workNameExplicit = explicitName is not null;
            var groupKey = SafeOptString(p, "taskId") ??
                explicitName;
            var stepName = SafeOptString(p, "workStep");
            int? completed = SafeOptInt(p, "workCompleted");
            int? total = SafeOptInt(p, "workTotal");
            var progressExplicit = completed is not null ||
                total is not null;
            // "Step N/total: asal naam" — gintee label se,
            // step naam asal (patti + status dono par).
            var (parsedStep, parsedDone, parsedTotal) =
                WorkStatusTracker.ParseStepProgress(stepName);
            if (parsedTotal is not null)
            {
                stepName = parsedStep;
                if (!progressExplicit)
                {
                    completed = parsedDone;
                    total = parsedTotal;
                    progressExplicit = true;
                }
            }
            if (SafeOptString(p, "taskId") is { } tid &&
                _opt.Tasks.Get(tid) is { } task)
            {
                progressExplicit = true;
                if (explicitName is null &&
                    task.Title.Length > 0)
                {
                    workName = task.Title;
                    workNameExplicit = true;
                }
                var stepIndex = SafeOptInt(p, "stepIndex");
                var step = stepIndex is not null
                    ? task.Steps.FirstOrDefault(
                        x => x.Index == stepIndex.Value)
                    : task.NextStep();
                stepName ??= step?.Title;
                total ??= task.Steps.Count > 0
                    ? task.Steps.Count : null;
                completed ??= task.Steps.Count(x =>
                    x.Status == StepStatuses.Done);
            }
            if ((type == CommandTypes.GuiBatch || type == CommandTypes.UiBatch) &&
                (Prop(p, "actions") ?? Prop(p, "steps")) is { ValueKind:
                    JsonValueKind.Array } actions)
            {
                total ??= actions.GetArrayLength();
                completed ??= 0;
                stepName ??= "Screen par kaam shuru";
            }
            if (type == CommandTypes.TaskCreate &&
                Prop(p, "steps") is { ValueKind:
                    JsonValueKind.Array } steps)
            {
                total ??= steps.GetArrayLength();
                completed ??= 0;
            }
            return _opt.WorkStatus.Begin(workName, stepName,
                completed, total, id: id, groupKey: groupKey,
                workNameExplicit: workNameExplicit,
                progressExplicit: progressExplicit,
                // Sirf batch har step par progress bhejta hai.
                // Akeli lambi command (shell/export/wait) ke
                // doran progress nahi ata — patti usay jhoota
                // "ruka hua" nahi kahegi.
                expectProgress: type is CommandTypes.GuiBatch
                    or CommandTypes.UiBatch);
        }
        catch { return null; }
    }

    private void FinishWorkStatus(string? workId,
        CommandObj? command, string type, ResultObj result,
        bool local = false)
    {
        if (workId is null) return;
        try
        {
            int? completed = null, total = null;
            if (result.Data is System.Text.Json.Nodes.JsonObject d)
            {
                completed = d["completed"]?.GetValue<int?>();
                total = d["total"]?.GetValue<int?>();
            }
            if (command is not null &&
                SafeOptString(command.Params, "taskId") is { } tid &&
                _opt.Tasks.Get(tid) is { } task &&
                task.Steps.Count > 0)
            {
                total ??= task.Steps.Count;
                completed ??= task.Steps.Count(x =>
                    x.Status == StepStatuses.Done);
            }
            completed ??= SafeOptInt(
                command?.Params ?? default, "workCompleted");
            total ??= SafeOptInt(
                command?.Params ?? default, "workTotal");
            // Step label wali task gintee (Step 25/28) batch
            // ke andar ki gintee (3/3) par jeetay gi.
            var (_, labelDone, labelTotal) =
                WorkStatusTracker.ParseStepProgress(
                    SafeOptString(command?.Params ?? default,
                        "workStep"));
            if (labelTotal is not null &&
                SafeOptInt(command?.Params ?? default,
                    "workTotal") is null)
            {
                completed = labelDone;
                total = labelTotal;
            }
            // v0.10.7: ek command khatam honay se poora task
            // khatam nahi. Task band sirf wazeh signal par:
            // params workFinal:true, task.complete,
            // task.cancel. Warna patti + timer + Samne dekho
            // commands ke darmiyan lagatar, agli command
            // wahin se jaari; khamoshi ki hadd par tracker
            // khud mukammal/ruka report de kar chhupayega.
            var p = command?.Params ?? default;
            var progressExplicit =
                SafeOptInt(p, "workCompleted") is not null ||
                SafeOptInt(p, "workTotal") is not null ||
                SafeOptString(p, "taskId") is not null ||
                labelTotal is not null;
            // App ke andar ka ek-dafa local action (CapCut
            // kholo button) agent task nahi: wahin mukammal,
            // patti 3 minute jaari nahi latkegi.
            var workFinal = local || SafeOptBool(p, "workFinal");
            if (result.Ok)
            {
                if (type == CommandTypes.TaskPause)
                    _opt.WorkStatus.PauseCommand(workId,
                        "kaam roka gaya hai — resume par wahin se " +
                        "jaari hoga");
                else if (type == CommandTypes.TaskCancel)
                    _opt.WorkStatus.Fail(workId,
                        "kaam band kar diya gaya hai",
                        completed, total);
                else if (workFinal ||
                         type == CommandTypes.TaskComplete)
                    _opt.WorkStatus.Complete(workId,
                        completed, total);
                else
                    _opt.WorkStatus.CompleteCommand(workId,
                        completed, total, progressExplicit);
            }
            else
            {
                var reason = result.Error?.Message ??
                    "kaam ke darmiyan masla aa gaya";
                // Report ki saaf wajah patti par (lamba English
                // error nahi).
                if (result.Report is
                    System.Text.Json.Nodes.JsonObject report &&
                    report["reason"]?.GetValue<string>() is
                        { Length: > 0 } cleanReason)
                    reason = cleanReason;
                if (workFinal)
                    _opt.WorkStatus.Fail(workId, reason,
                        completed, total);
                else
                    _opt.WorkStatus.FailCommand(workId, reason,
                        completed, total, progressExplicit);
            }
        }
        catch { /* patti ki wajah se kaam ka jawab na rukay */ }
    }

    /// <summary>Recent-work ke liye asal kaam ka mehfooz naam:
    /// bound task ka title, ya app.open ka app naam, ya task.create
    /// ka title. Script/text/password/file content KABHI label nahi
    /// banta — sirf yahi teen mehfooz jagahen.</summary>
    private string? SafeWorkLabel(CommandObj? command, string type)
    {
        try
        {
            if (command is null ||
                command.Params.ValueKind != JsonValueKind.Object)
                return null;
            if (OptString(command.Params, "taskId") is { } tid &&
                _opt.Tasks.Get(tid)?.Title is { Length: > 0 } title)
                return title;
            return type switch
            {
                "app.open" => OptString(command.Params, "target"),
                "task.create" => OptString(command.Params, "title"),
                _ => null,
            };
        }
        catch { return null; }
    }

    private async Task<ResultObj> DispatchInnerAsync(CommandObj command, string id,
        string type, bool local, Action<string> setCategory, CancellationToken ct)
    {
        if (command is null || string.IsNullOrWhiteSpace(command.Type))
            return ResultObj.Failure(id, ErrorCodes.InvalidCommand, "Command type missing.");
        if (command.Params.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined))
            return ResultObj.Failure(id, ErrorCodes.InvalidCommand, "params must be a JSON object.");

        var origin = CommandOrigins.Parse(command.Origin);
        if (origin == CommandOrigin.Local && !local)
        {
            setCategory("local_origin_spoof");
            return ResultObj.Failure(id, ErrorCodes.LocalOnly,
                "Remote command 'local' origin ka dawa nahi kar sakta. " +
                "(A remote command cannot claim local origin.)");
        }

        // Emergency stop: only status.ping / health.status /
        // health.alertAck pass; only local re-enable. Active tasks are
        // safely paused at the current step and the login session is
        // revoked, so work cannot continue after re-enable without a
        // fresh login in the app.
        if (_opt.Stop.IsStopped)
        {
            _opt.Tasks.PauseActive("emergency_stop");
            if (!_wasStopped) _opt.Session.Revoke();
            _wasStopped = true;
        }
        else _wasStopped = false;
        if (_opt.Stop.IsStopped && type != CommandTypes.StatusPing &&
            type != CommandTypes.HealthStatus &&
            type != CommandTypes.CareStatus &&
            type != CommandTypes.PermissionStatus &&
            type != CommandTypes.HealthAlertAck)
            return ResultObj.Failure(id, ErrorCodes.Stopped,
                "Agent STOP mode mein hai. PC par app se dobara ON karein. (Emergency stop is active; re-enable locally on the PC.)");

        // Pairing/settings/Gmail-login are local-only; password/OTP
        // material in remote params is refused (never travels in chat).
        var localOnlyMessage = "";
        var localOnlyError = local
            ? null
            : OriginGate.LocalOnlyViolation(command,
                out localOnlyMessage);
        if (localOnlyError is not null)
        {
            setCategory(localOnlyError);
            return ResultObj.Failure(id, localOnlyError, localOnlyMessage);
        }

        if (!CommandTypes.All.Contains(type))
            return ResultObj.Failure(id, ErrorCodes.UnknownType, "Unknown command type: " + type);

        var policy = PolicyGuard.Evaluate(command);
        if (!policy.Allowed)
        {
            setCategory(policy.Category ?? "policy");
            return ResultObj.Failure(id, ErrorCodes.PolicyRefused, policy.Message!);
        }

        // Remote Help gate: code milna/join hona ijazat NAHI hai.
        // Command sirf tab chalegi jab host ne consent screen par
        // ijazat di ho (session Active), command usi session se
        // bandhi ho (params.helpSessionId), aur kaam hamesha-mana
        // list mein na ho. Login gate ki jagah yahi consent hai —
        // lekin STOP, policy aur Ijazat page waisay hi lagu hain.
        bool isRemoteHelp = origin == CommandOrigin.RemoteHelp;
        if (isRemoteHelp)
        {
            var helpSessionId = OptString(command.Params, "helpSessionId");
            if (_opt.RemoteHelp is null ||
                !_opt.RemoteHelp.IsCommandAllowed(helpSessionId))
            {
                setCategory("remote_help_not_active");
                return ResultObj.Failure(id,
                    ErrorCodes.RemoteHelpNotActive,
                    "Remote Help session active nahi hai. Host ko pehle " +
                    "code banana hoga, phir apni screen par ijazat deni " +
                    "hogi — us ke baghair koi control nahi milta. " +
                    "(No consented Remote Help session is active.)");
            }
            if (RemoteHelpPolicy.IsForbidden(command,
                    out var forbiddenCategory, out var forbiddenMessage))
            {
                setCategory(forbiddenCategory);
                return ResultObj.Failure(id, ErrorCodes.PolicyRefused,
                    forbiddenMessage);
            }
        }

        // Permission center (v0.5.0): har kaam ki category Ijazat page
        // par ON/OFF hai (default sab ON, user ijazat). OFF ho to
        // saaf mana — running task ka scope ya approval isay bypass
        // nahi karta; user ne band kiya hai to band hai. Hamesha-mana
        // kaam upar PolicyGuard se pehle hi ruk chuka hai.
        string? commentReplyText = null;
        {
            var boundTaskTitle = OptString(command.Params, "taskId") is { } tid
                ? _opt.Tasks.Get(tid)?.Title : null;
            // User ke khud add kiye mana-kaam: task ke alfaaz milen
            // to mana + wajah (builtin hamesha-mana upar pehle hi).
            var settingsNow = _opt.Settings();
            if (type != CommandTypes.PermissionStatus)
            {
                var texts = PolicyGuard.ExtractTextFields(command.Params)
                    .Append(boundTaskTitle ?? "").ToList();
                foreach (var text in texts)
                {
                    var forbiddenHit =
                        settingsNow.MatchCustomForbidden(text);
                    if (forbiddenHit is not null)
                    {
                        setCategory("custom_forbidden:" + forbiddenHit.Id);
                        return ResultObj.Failure(id,
                            ErrorCodes.PolicyRefused,
                            $"Yeh kaam aap ne khud mana kiya hua hai: " +
                            $"\"{forbiddenHit.Label}\"" +
                            (forbiddenHit.Description.Length > 0
                                ? " — " + forbiddenHit.Description : "") +
                            ". Agar badalna hai to PC par app ke Ijazat " +
                            "page se is mana-kaam ko edit/delete kar dein.");
                    }
                }
                // Custom ijazat OFF ho aur task us se mile to mana —
                // builtin category ke saath saath (bypass nahi).
                foreach (var text in texts)
                {
                    var customHit =
                        settingsNow.MatchCustomPermission(text);
                    if (customHit is not null && !customHit.Enabled)
                    {
                        setCategory("permission_off:" + customHit.Id);
                        return ResultObj.Failure(id,
                            ErrorCodes.PermissionOff,
                            $"Yeh kaam abhi band hai: \"{customHit.Label}\" " +
                            "ki ijazat app ke Ijazat page par OFF hai. " +
                            "Wahin se ON kar dein, phir dobara kahein.");
                    }
                }
            }
            var categoryId = PermissionClassifier.CategoryFor(
                command, boundTaskTitle);
            if (categoryId is not null)
            {
                var category = PermissionCatalog.Find(categoryId)!;
                if (!_opt.Settings().IsPermissionEnabled(categoryId))
                {
                    setCategory("permission_off:" + categoryId);
                    return ResultObj.Failure(id,
                        ErrorCodes.PermissionOff,
                        PermissionClassifier.RefusalMessage(category));
                }
                if (categoryId == PermissionCatalog.CommentReply)
                {
                    commentReplyText =
                        OptString(command.Params, "replyText") ??
                        OptString(command.Params, "commentReply") ??
                        (type == CommandTypes.KeyboardType
                            ? OptString(command.Params, "text") : null);
                    if (!string.IsNullOrWhiteSpace(commentReplyText))
                    {
                        var replyDecision =
                            _opt.CommentGuard.Check(commentReplyText);
                        if (!replyDecision.Allowed)
                        {
                            setCategory(replyDecision.Category ??
                                        "comment_policy");
                            return ResultObj.Failure(id,
                                ErrorCodes.PolicyRefused,
                                replyDecision.Message!);
                        }
                    }
                }
            }
        }

        // Voice rule: normal work only, even with approved=true.
        if (origin == CommandOrigin.Voice)
        {
            var voiceCategory = OriginGate.VoiceRefusalCategory(command);
            if (voiceCategory is null && type == CommandTypes.TaskResume)
            {
                var resumeTaskId = OptString(command.Params, "taskId");
                var resumeTask = resumeTaskId is null ? null : _opt.Tasks.Get(resumeTaskId);
                if (resumeTask is not null && resumeTask.HasSensitiveRemaining)
                    voiceCategory = "voice_sensitive:task.resume";
            }
            if (voiceCategory is not null)
            {
                setCategory(voiceCategory);
                return ResultObj.Failure(id, ErrorCodes.VoiceRefused,
                    OriginGate.VoiceRefusalMessage(voiceCategory));
            }
        }

        // Login rule (user 2026-12-24): chat AUR voice dono login ke
        // baghair kaam nahi karte; local quick actions bhi login ke
        // baad hi. Sirf status.ping + health.status hamesha allowed
        // hain (controller halat bata sakay), aur local health.* bhi
        // (PC par app se health alert ka jawab login se pehle bhi).
        bool loginExempt = type == CommandTypes.StatusPing ||
            type == CommandTypes.HealthStatus ||
            type == CommandTypes.CareStatus ||
            type == CommandTypes.PermissionStatus ||
            // Remote Help mein login ki jagah host ki consent hai
            // (upar active session check ho chuka hai).
            isRemoteHelp ||
            (origin == CommandOrigin.Local &&
             (type.StartsWith("health.", StringComparison.OrdinalIgnoreCase) ||
              type.StartsWith("care.", StringComparison.OrdinalIgnoreCase)));
        if (!loginExempt && !_opt.Session.IsLoggedIn() &&
            !IsInScopeRunningTaskWork(command))
        {
            // Session expired/logged out: NEW tasks/commands and NEW
            // sensitive approvals are blocked, but an already-started
            // approved task (e.g. a CapCut video edit) keeps running to
            // completion inside its recorded scope — it is NOT paused by
            // expiry. Out-of-scope work on a running task pauses that
            // task for a fresh login.
            PauseOutOfScopeTask(command);
            setCategory("login_required");
            return ResultObj.Failure(id, ErrorCodes.LoginRequired,
                "Kaam shuru karne se pehle PC par app mein Gmail+password se " +
                "login karein — password chat mein kabhi nahi likhna. " +
                "(Log in with Gmail+password in the app on the PC first; " +
                "never type the password in chat.)");
        }

        // v0.11.0 sliding renewal: asal authenticated kaam par
        // normal session aage barhta hai (fresh nahi), taake
        // kaam ke darmiyan/roz login khatam na ho.
        if (!loginExempt && _opt.Session.IsLoggedIn())
            _opt.Session.TouchActivity();

        // Resume after absence needs a FRESH login (password entered in
        // the app within 30 minutes), not just any still-valid session.
        if (origin != CommandOrigin.Local && type == CommandTypes.TaskResume &&
            !_opt.Session.IsFresh())
        {
            setCategory("login_fresh_required:task.resume");
            return ResultObj.Failure(id, ErrorCodes.LoginFreshRequired,
                "Ruka hua kaam dobara shuru karne ke liye app mein Gmail+password " +
                "se fresh login karein (password chat mein kabhi nahi). Login " +
                "hote hi kaam wahin se shuru hoga jahan ruka tha. " +
                "(Resuming needs a fresh login in the app.)");
        }

        // Boot/health gate: never resume into danger. If boot health is
        // extreme danger remains or its shutdown flow is running, resume
        // is refused until the problem is fixed / alert answered.
        if (type == CommandTypes.TaskResume &&
            Health.ResumeBlocked(out var healthBlock))
        {
            setCategory("health_critical:task.resume");
            return ResultObj.Failure(id, ErrorCodes.HealthCritical, healthBlock);
        }

        if (origin != CommandOrigin.Local &&
            type == CommandTypes.HealthRepairApprove &&
            !_opt.Session.IsFresh())
        {
            setCategory("login_fresh_required:health.repairApprove");
            return ResultObj.Failure(id, ErrorCodes.LoginFreshRequired,
                "Destructive repair ke liye app mein Gmail+password se fresh " +
                "login karein (password chat mein kabhi nahi).");
        }

        // "Abhi band karo" via chat is a power action: explicit approval.
        if (type == CommandTypes.HealthAlertAck)
        {
            var response = (OptString(command.Params, "response") ?? "")
                .ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
            if (response is "shutdown_now" or "abhi_band_karo" or "band_karo"
                && !command.Approved && origin != CommandOrigin.Local)
            {
                setCategory("approval_required:health.alertAck");
                return ResultObj.Failure(id, ErrorCodes.ApprovalRequired,
                    "PC abhi band karne ke liye user ki wazeh approval chahiye.");
            }
        }

        // Connector use that spends credits needs cost approval first.
        if (type == CommandTypes.ConnectorUse)
        {
            var cost = OptDouble(command.Params, "estimatedCredits") ?? 0;
            var rotation = ConnectorPolicyGuard.RotationRefusal(
                OptString(command.Params, "purpose") ?? "");
            if (rotation is not null)
            {
                setCategory("account_rotation_evasion");
                return ResultObj.Failure(id, ErrorCodes.PolicyRefused, rotation);
            }
            var purchase = ZeroCostPolicy.PurchaseRefusal(
                OptString(command.Params, "purpose") ?? "");
            if (purchase is not null)
            {
                setCategory("zero_cost_purchase_refused");
                return ResultObj.Failure(id, ErrorCodes.PolicyRefused, purchase);
            }
            var useConnectorId = OptString(command.Params, "connectorId");
            var useConnector = useConnectorId is null ? null
                : _opt.Connectors.Get(useConnectorId);
            bool paidTier = useConnector is not null &&
                            ZeroCostPolicy.CostsMoney(useConnector.CostTier);
            if ((cost > 0 || paidTier) && !command.Approved &&
                !IsInScopeRunningTaskWork(command))
            {
                setCategory("connector_cost_approval");
                var warning = useConnector is null
                    ? $"Is connector step par takreeban {cost} credits kharch honge."
                    : ZeroCostPolicy.CostWarning(useConnector, cost,
                        OptString(command.Params, "taskKind") ?? "");
                return ResultObj.Failure(id, ErrorCodes.ApprovalRequired,
                    warning + " Kharch se pehle user ki approval chahiye. " +
                    "Kharcha: 0 wala free/local tareeqa pehle try karein. " +
                    "(Paid/credit use needs explicit approval first.)");
            }
        }

        // Remote Help sensitive/admin kaam: host ki apne laptop par
        // ijazat lazmi hai, controller ka approved flag kafi nahi.
        // Jawab na aye (60s) ya UI na ho to mana (fail closed).
        if (isRemoteHelp &&
            RemoteHelpPolicy.RequiresHostApproval(command,
                out var hostApprovalReason))
        {
            setCategory("remote_help_host_approval:" + hostApprovalReason);
            bool hostApproved = false;
            if (_opt.RemoteHelpApproval is not null)
            {
                try
                {
                    var approvalTask = _opt.RemoteHelpApproval(
                        command, hostApprovalReason);
                    var finishedApproval = await Task.WhenAny(
                        approvalTask,
                        Task.Delay(RemoteHelpLimits.ApprovalTimeout, ct))
                        .ConfigureAwait(false);
                    hostApproved = finishedApproval == approvalTask &&
                                   await approvalTask.ConfigureAwait(false);
                }
                catch { hostApproved = false; }
            }
            _opt.RemoteHelp?.Log.Append(
                _opt.RemoteHelp.Session.SessionId ?? "",
                hostApproved ? "host_approved" : "host_refused",
                controllerName: _opt.RemoteHelp.Session.ControllerName,
                commandType: type, ok: hostApproved,
                detail: "Sensitive kaam (" + hostApprovalReason +
                        ") par host ne " +
                        (hostApproved ? "ijazat di." : "ijazat nahi di."));
            if (!hostApproved)
                return ResultObj.Failure(id, ErrorCodes.ApprovalRequired,
                    "Host ne is sensitive kaam ki ijazat nahi di (" +
                    hostApprovalReason + "). Kaam nahi hua. Host se " +
                    "baat karke dobara try karein. (The host did not " +
                    "approve this sensitive action on their laptop.)");
        }
        else if (SensitiveGate.IsSensitive(command, out var sensitiveReason))
        {
            setCategory(sensitiveReason);
            // Sensitive work additionally needs a FRESH login (password
            // in the app within 30 minutes) — unless it is inside a
            // running task's already-approved scope (that task must
            // complete) or it is the local app UI itself.
            if (origin != CommandOrigin.Local && !_opt.Session.IsFresh() &&
                !IsInScopeRunningTaskWork(command))
                return ResultObj.Failure(id, ErrorCodes.LoginFreshRequired,
                    "Yeh sensitive kaam hai (" + sensitiveReason + "). Is ke liye app " +
                    "mein Gmail+password se fresh login chahiye — password chat " +
                    "mein kabhi nahi. (Sensitive actions need a fresh login.)");
            if (!command.Approved && !IsInScopeRunningTaskWork(command))
                return ResultObj.Failure(id, ErrorCodes.ApprovalRequired,
                    "Yeh sensitive kaam hai (" + sensitiveReason + "), pehle user ki approval chahiye. " +
                    "Sensitive action requires user approval first.");
        }

        if (!_opt.RateLimiter.TryAcquire(type, origin))
            return ResultObj.Failure(id, ErrorCodes.RateLimited,
                "Bohat zyada commands aa gaye, thodi dair ruk kar try karein. (Rate limit exceeded.)");

        int timeoutMs = Math.Clamp(command.TimeoutMs <= 0 ? 30000 : command.TimeoutMs, 1000, 300000);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);
        var token = timeoutCts.Token;

        // Optional task binding: params.taskId + params.stepIndex records
        // begin BEFORE executing and complete AFTER success, so a later
        // resume never repeats a finished step. Timeout/failure leaves the
        // step 'uncertain' (verify, do not blindly repeat).
        var boundTaskId = type.StartsWith("task.", StringComparison.OrdinalIgnoreCase)
            ? null : OptString(command.Params, "taskId");
        var boundStep = boundTaskId is null ? null : OptInt(command.Params, "stepIndex");
        if (boundTaskId is not null && boundStep is not null)
        {
            try
            {
                _opt.Tasks.Checkpoint(boundTaskId, boundStep, "begin",
                    null, null, null, null, null, null, null, null, null);
            }
            catch (AgentException ex)
            {
                return ResultObj.Failure(id, ex.Code, ex.Message);
            }
        }
        object? data;
        try
        {
            var executeTask = ExecuteAsync(command, timeoutMs, token);
            var finished = await Task.WhenAny(executeTask,
                Task.Delay(timeoutMs, CancellationToken.None)).ConfigureAwait(false);
            if (finished != executeTask)
            {
                if (boundTaskId is not null && boundStep is not null)
                    SafeCheckpoint(boundTaskId, boundStep.Value, "uncertain");
                return ResultObj.Failure(id, ErrorCodes.Timeout,
                    $"Command {timeoutMs} ms mein complete nahi hua.");
            }
            data = await executeTask.ConfigureAwait(false); // propagates AgentException etc.
        }
        catch
        {
            if (boundTaskId is not null && boundStep is not null)
                SafeCheckpoint(boundTaskId, boundStep.Value, "uncertain");
            throw;
        }
        // Kamyab comment reply yaad rakho (duplicate/rate ke liye;
        // sirf hash save hota hai, reply text kabhi nahi).
        if (!string.IsNullOrWhiteSpace(commentReplyText))
            _opt.CommentGuard.Record(commentReplyText);
        if (boundTaskId is not null && boundStep is not null)
            SafeCheckpoint(boundTaskId, boundStep.Value, "complete");

        if (type == CommandTypes.Screenshot && data is ScreenshotResult shot &&
            shot.ImageBase64.Length > EnvelopeCrypto.MaxScreenshotPlaintextBytes)
            return ResultObj.Failure(id, ErrorCodes.TooLarge,
                "Screenshot 8 MiB cap se bara hai; chhota region ya maxWidth use karein.");

        return ResultObj.Success(id, data);
    }

    private async Task<object?> ExecuteAsync(CommandObj cmd, int timeoutMs, CancellationToken ct)
    {
        var p = cmd.Params;
        var os = _opt.Os;
        switch (cmd.Type)
        {
            case CommandTypes.StatusPing:
            {
                var screen = os.GetScreenSize();
                return new
                {
                    appVersion = _opt.AppVersion,
                    deviceName = _opt.DeviceName,
                    paired = _opt.IsPaired(),
                    stopped = _opt.Stop.IsStopped,
                    permissionMode = _opt.Settings().NormalizedPermissionMode,
                    loginConfigured = EmailUtil.IsGmail(_opt.Settings().LoginEmail),
                    loginEmailMasked = EmailUtil.Mask(_opt.Settings().LoginEmail),
                    session = _opt.Session.Snapshot(),
                    pausedTasks = _opt.Tasks.Paused().Select(t => new
                    {
                        taskId = t.TaskId,
                        workspaceId = t.WorkspaceId,
                        title = t.Title,
                        currentStepIndex = t.CurrentStepIndex,
                        pausedReason = t.PausedReason,
                        pausedAtUtc = t.PausedAtUtc,
                        pausedAtPkt = t.PausedAtUtc is null ? null
                            : PktTime.FormatSafe(t.PausedAtUtc),
                        pendingApproval = t.PendingApproval,
                    }).ToList(),
                    workStatus = _opt.WorkStatus.Snapshot()
                        .ToPayload(),
                    activeWorkspaceId = _opt.Workspaces.ActiveWorkspaceId,
                    channels = _opt.Connectors.ListChannels().Select(
                        c => ChannelPayload(c)).ToList(),
                    activeChannelId = _opt.Connectors.ActiveChannelId,
                    activeChannelName =
                        _opt.Connectors.ActiveChannel()?.Name ?? "",
                    queuedReports = _opt.Tasks.List()
                        .Where(t => t.ReportQueued)
                        .Select(t => new
                        {
                            taskId = t.TaskId,
                            title = t.Title,
                            completionReport = t.CompletionReport,
                            updatedAtUtc = t.UpdatedAtUtc,
                        }).ToList(),
                    health = Health.PingSummary(),
                    care = Care.Status(),
                    permissions = PermissionCatalog.StatusPayload(
                        _opt.Settings()),
                    remoteHelp = _opt.RemoteHelp?.Session.Snapshot(),
                    kharcha = "Kharcha: 0",
                    zeroCost = ZeroCostPolicy.StatusPayload(
                        _opt.Connectors.List()),
                    uptimeSec = _opt.UptimeSec,
                    screen = new { width = screen.Width, height = screen.Height },
                };
            }
            case CommandTypes.RemoteHelpStatus:
                return new
                {
                    remoteHelp = _opt.RemoteHelp?.Session.Snapshot(),
                    scope = RemoteHelpPolicy.ConsentScopeLines,
                    never = RemoteHelpPolicy.ConsentNeverLines,
                };
            case CommandTypes.HealthStatus:
                // Fresh sensor read + evaluation (voice may ask status).
                return await Health.CheckOnceAsync(ct).ConfigureAwait(false);
            case CommandTypes.HealthAlertAck:
            {
                var origin = CommandOrigins.Parse(cmd.Origin);
                var result = await Health.RespondAsync(
                    ReqString(p, "response"), origin,
                    _opt.Session.IsLoggedIn(),
                    local: origin == CommandOrigin.Local, ct)
                    .ConfigureAwait(false);
                return new
                {
                    accepted = result.Accepted,
                    cancelled = result.Cancelled,
                    shutdownStarted = result.ShutdownStarted,
                    message = result.Message,
                    health = Health.StatusPayload(),
                };
            }
            case CommandTypes.HealthRepairApprove:
            {
                var origin = CommandOrigins.Parse(cmd.Origin);
                var result = await Health.ApprovePendingRepairsAsync(
                    origin, _opt.Session.IsFresh(), cmd.Approved,
                    local: origin == CommandOrigin.Local, ct)
                    .ConfigureAwait(false);
                return new
                {
                    accepted = result.Accepted,
                    message = result.Message,
                    health = Health.StatusPayload(),
                };
            }
            case CommandTypes.HealthSettings:
                // Reached only locally (remote refused by OriginGate).
                return new
                {
                    message = "Health settings sirf PC par app se badalti hain.",
                    health = Health.StatusPayload(),
                };
            // ---------- "Har cheez ka khyal" guardian ----------
            case CommandTypes.CareStatus:
                return Care.Status();
            case CommandTypes.CareCheck:
            {
                var deep = OptBool(p, "deep") ?? false;
                var origin = CommandOrigins.Parse(cmd.Origin);
                var r = await Care.CheckAsync(deep,
                    manual: origin == CommandOrigin.Local, ct)
                    .ConfigureAwait(false);
                return new
                {
                    score = r.Score,
                    scoreWords = CareEvaluator.ScoreWords(r.Score),
                    tiles = r.Tiles.Select(t => t.Structured()).ToList(),
                    solved = r.Solved,
                    approvalsCreated = r.ApprovalsCreated,
                    alerts = r.Alerts,
                    deep = r.Deep,
                    skippedStopped = r.SkippedStopped,
                    care = Care.Status(),
                };
            }
            case CommandTypes.CareReport:
                return new
                {
                    pktDate = Care.State.DailyReportPktDate,
                    text = Care.State.DailyReportText.Length > 0
                        ? Care.State.DailyReportText
                        : Care.BuildDailyReport(),
                    care = Care.Status(),
                };
            case CommandTypes.CareFolderReport:
                return await Care.FolderReportAsync(ct).ConfigureAwait(false);
            case CommandTypes.CareBackupConfigure:
            {
                // Reached only locally (remote refused by OriginGate).
                var folders = OptStringArray(p, "folders") ?? new();
                var (ok, message) = Care.ConfigureBackupLocal(folders,
                    OptString(p, "destination") ?? "",
                    OptString(p, "schedule") ?? "rozana");
                return new { ok, message, care = Care.Status() };
            }
            case CommandTypes.CareBackupRun:
            {
                var (ok, message) = await Care.RunBackupAsync(ct)
                    .ConfigureAwait(false);
                return new { ok, message, care = Care.Status() };
            }
            // ---------- Permission center (Ijazat) ----------
            case CommandTypes.PermissionStatus:
                return PermissionCatalog.StatusPayload(_opt.Settings());
            case CommandTypes.PermissionSet:
                // Reached only locally (remote refused by OriginGate).
                // Asal tabdeeli app UI host se karti hai (settings save
                // + log wahan hota hai); yahan sirf halat wapis.
                return new
                {
                    message = "Ijazat sirf PC par app ke Ijazat page se badalti hai.",
                    permissions = PermissionCatalog.StatusPayload(
                        _opt.Settings()),
                };
            // ---------- Muse-like shell ----------
            case CommandTypes.ShellChatCreate:
                return ShellPayload(_opt.Shell.CreateChat(
                    ReqString(p, "name"), OptString(p, "workspaceId") ?? ""));
            case CommandTypes.ShellChatList:
                return new
                {
                    chats = _opt.Shell.ListChats(
                        OptBool(p, "includeArchived") ?? false)
                        .Select(c => ShellPayload(c)).ToList(),
                };
            case CommandTypes.ShellChatRename:
                return ShellPayload(_opt.Shell.RenameChat(
                    ReqString(p, "chatId"), ReqString(p, "name")));
            case CommandTypes.ShellChatArchive:
                return ShellPayload(_opt.Shell.ArchiveChat(
                    ReqString(p, "chatId")));
            case CommandTypes.ShellChatPost:
            {
                var message = _opt.Shell.PostChatMessage(
                    ReqString(p, "chatId"),
                    OptString(p, "role") ?? "user",
                    ReqString(p, "text"));
                return new { role = message.Role, text = message.Text,
                             timeUtc = message.TimeUtc };
            }
            case CommandTypes.ShellChatHistory:
                return new
                {
                    chatId = ReqString(p, "chatId"),
                    messages = _opt.Shell.ChatHistory(
                        ReqString(p, "chatId"), OptInt(p, "limit") ?? 100)
                        .Select(m => new { role = m.Role, text = m.Text,
                                           timeUtc = m.TimeUtc }).ToList(),
                };
            case CommandTypes.ShellMemoryList:
                return new
                {
                    memory = _opt.Shell.ListMemory().Select(m => new
                    {
                        key = m.Key, value = m.Value,
                        updatedAtUtc = m.UpdatedAtUtc,
                    }).ToList(),
                    note = "Memory sirf PC par app se badalti hai; " +
                           "password/secret kabhi save nahi hota.",
                };
            case CommandTypes.ShellMemorySet:
            {
                // Local-only (remote refused by OriginGate).
                var entry = _opt.Shell.SetMemoryLocal(
                    ReqString(p, "key"), ReqString(p, "value"));
                return new { key = entry.Key, value = entry.Value };
            }
            case CommandTypes.ShellGoalCreate:
                return ShellPayload(_opt.Shell.CreateGoal(
                    ReqString(p, "title"),
                    OptInt(p, "totalCount") ?? 0,
                    OptString(p, "nextStep") ?? ""));
            case CommandTypes.ShellGoalList:
                return new
                {
                    goals = _opt.Shell.ListGoals()
                        .Select(g => ShellPayload(g)).ToList(),
                };
            case CommandTypes.ShellGoalUpdate:
                return ShellPayload(_opt.Shell.UpdateGoal(
                    ReqString(p, "goalId"),
                    OptInt(p, "completedCount"),
                    OptInt(p, "totalCount"),
                    OptString(p, "nextStep"),
                    OptString(p, "blockedOn"),
                    OptString(p, "state")));
            case CommandTypes.ShellScheduleCreate:
                return ShellPayload(_opt.Shell.CreateSchedule(
                    ReqString(p, "title"),
                    OptString(p, "kind") ?? "once",
                    OptString(p, "timePkt") ?? "09:00",
                    OptInt(p, "dayOfWeek") ?? 1,
                    OptInt(p, "intervalMinutes") ?? 60,
                    OptString(p, "commandType") ?? "",
                    OptBool(p, "approvedScope") ?? false,
                    OptBool(p, "sensitive") ?? false));
            case CommandTypes.ShellScheduleList:
                return new
                {
                    schedules = _opt.Shell.ListSchedules()
                        .Select(s => ShellPayload(s)).ToList(),
                };
            case CommandTypes.ShellScheduleCancel:
                return ShellPayload(_opt.Shell.CancelSchedule(
                    ReqString(p, "scheduleId")));
            case CommandTypes.ShellProactiveStatus:
            {
                var proactive = _opt.Shell.Proactive;
                var summary = _opt.Shell.BuildProactiveSummary(
                    Health.SummaryText(), _opt.Tasks.Paused().Count,
                    _opt.Tasks.List().Count(t => t.ReportQueued));
                return new
                {
                    enabled = proactive.Enabled,
                    quietStartPkt = proactive.QuietStartPkt,
                    quietEndPkt = proactive.QuietEndPkt,
                    summary,
                };
            }
            case CommandTypes.ShellProactiveConfigure:
            {
                // Local-only (remote refused by OriginGate).
                var proactive = _opt.Shell.ConfigureProactiveLocal(
                    OptBool(p, "enabled") ?? true,
                    OptString(p, "quietStartPkt") ?? "23:00",
                    OptString(p, "quietEndPkt") ?? "07:00");
                return new
                {
                    enabled = proactive.Enabled,
                    quietStartPkt = proactive.QuietStartPkt,
                    quietEndPkt = proactive.QuietEndPkt,
                };
            }
            case CommandTypes.ShellApprovalCreate:
                return ShellPayload(_opt.Shell.CreateApproval(
                    ReqString(p, "action"),
                    OptString(p, "detail") ?? "",
                    OptBool(p, "sensitive") ?? false,
                    OptInt(p, "expiresMinutes") ?? 30));
            case CommandTypes.ShellApprovalList:
                return new
                {
                    approvals = _opt.Shell.ListApprovals(
                        OptBool(p, "pendingOnly") ?? true)
                        .Select(a => ShellPayload(a)).ToList(),
                };
            case CommandTypes.ShellApprovalApprove:
            case CommandTypes.ShellApprovalDeny:
            {
                var origin = CommandOrigins.Parse(cmd.Origin);
                return ShellPayload(_opt.Shell.DecideApproval(
                    ReqString(p, "approvalId"),
                    approve: cmd.Type == CommandTypes.ShellApprovalApprove,
                    freshSession: _opt.Session.IsFresh(),
                    local: origin == CommandOrigin.Local));
            }
            case CommandTypes.ShellProgress:
                return new
                {
                    tasks = _opt.Tasks.List().Select(t => new
                    {
                        taskId = t.TaskId,
                        title = t.Title,
                        status = t.Status,
                        stepsDone = t.Steps.Count(
                            s => s.Status == StepStatuses.Done),
                        stepsTotal = t.Steps.Count,
                        currentStepIndex = t.CurrentStepIndex,
                        pausedReason = t.PausedReason,
                    }).ToList(),
                    goals = _opt.Shell.ListGoals()
                        .Select(g => ShellPayload(g)).ToList(),
                    queuedReports = _opt.Tasks.List()
                        .Where(t => t.ReportQueued)
                        .Select(t => new
                        {
                            taskId = t.TaskId, title = t.Title,
                            completionReport = t.CompletionReport,
                        }).ToList(),
                    health = Health.PingSummary(),
                    kharcha = "Kharcha: 0",
                    zeroCost = ZeroCostPolicy.StatusPayload(
                        _opt.Connectors.List()),
                };
            case CommandTypes.Screenshot:
            {
                var format = (OptString(p, "format") ?? "jpeg").ToLowerInvariant();
                if (format is not ("jpeg" or "jpg" or "png"))
                    throw Invalid("format must be jpeg|png");
                bool full = OptBool(p, "full") ?? false;
                // v0.6.4 fast: chhoti tez tasveer (960/q55) GUI check
                // ke liye; region x/y/width/height pehle se hai.
                bool fast = (OptBool(p, "fast") ?? false) && !full;
                var shotOptions = new ScreenshotOptions(
                    format == "jpg" ? "jpeg" : format,
                    OptInt(p, "quality") ??
                        (fast ? ScreenshotOptions.FastQuality : 70), full);
                int? maxWidth = OptInt(p, "maxWidth")
                    ?? (full ? null : fast
                        ? ScreenshotOptions.FastMaxWidth
                        : ScreenshotOptions.DefaultMaxWidth);
                return await os.ScreenshotAsync(
                    OptInt(p, "x"), OptInt(p, "y"), OptInt(p, "width"),
                    OptInt(p, "height"), maxWidth, shotOptions, ct)
                    .ConfigureAwait(false);
            }
            case CommandTypes.GuiBatch:
                return await ExecuteGuiBatchAsync(cmd, timeoutMs, ct)
                    .ConfigureAwait(false);
            case CommandTypes.UiDigest:
                return await ExecuteUiDigestAsync(p, ct)
                    .ConfigureAwait(false);
            case CommandTypes.UiFind:
                return await ExecuteUiFindAsync(p, ct)
                    .ConfigureAwait(false);
            case CommandTypes.UiClick:
            case CommandTypes.UiType:
            case CommandTypes.UiSelect:
            case CommandTypes.UiToggle:
                return await ExecuteUiActAsync(cmd, p, ct)
                    .ConfigureAwait(false);
            case CommandTypes.UiWait:
                return await ExecuteUiWaitAsync(p, ct)
                    .ConfigureAwait(false);
            case CommandTypes.UiBatch:
                return await ExecuteUiBatchAsync(cmd, timeoutMs, ct)
                    .ConfigureAwait(false);
            case CommandTypes.PcSearch:
                return await ExecutePcSearchAsync(p, ct)
                    .ConfigureAwait(false);
            case CommandTypes.AgentPlan:
                return ExecuteAgentPlan(p);
            case CommandTypes.GpuStatus:
                return await ExecuteGpuStatusAsync(p, ct)
                    .ConfigureAwait(false);
            case CommandTypes.GpuSetMode:
                // Local-only: remote OriginGate par ruk jata hai.
                return await ExecuteGpuSetModeAsync(p, ct)
                    .ConfigureAwait(false);
            case CommandTypes.GpuApplyCapCut:
                return await ExecuteGpuApplyCapCutAsync(ct)
                    .ConfigureAwait(false);
            case CommandTypes.MouseMove:
                await os.MouseMoveAsync(ReqInt(p, "x"), ReqInt(p, "y"), ct).ConfigureAwait(false);
                return new { moved = true };
            case CommandTypes.MouseClick:
            {
                var button = OptString(p, "button") ?? "left";
                if (button is not ("left" or "right" or "middle"))
                    throw Invalid("button must be left|right|middle");
                int count = OptInt(p, "count") ?? 1;
                if (count is not (1 or 2)) throw Invalid("count must be 1 or 2");
                int? cx = OptInt(p, "x"), cy = OptInt(p, "y");
                // Screenshot image point se click: agent tasveer
                // mein naapa point deta hai, app asal physical
                // point khud hisaab karti hai (150% offset ki
                // jad yahi thi — conversion sirf test mein tha,
                // production params mein nahi). Params:
                // imageX/imageY (ya x/y) + imageWidth/
                // imageHeight (screenshot width/height) +
                // regionWidth/regionHeight/originX/originY
                // (screenshot result se; na dein to poori
                // screen region, origin 0,0).
                int? imageX = OptInt(p, "imageX");
                int? imageY = OptInt(p, "imageY");
                int? imageWidth = OptInt(p, "imageWidth");
                int? imageHeight = OptInt(p, "imageHeight");
                bool fromImage = imageX is not null ||
                    imageY is not null || imageWidth is not null ||
                    imageHeight is not null;
                int? usedRegionWidth = null, usedRegionHeight = null;
                int usedOriginX = 0, usedOriginY = 0;
                if (fromImage)
                {
                    int ix = imageX ?? cx ?? throw Invalid(
                        "image click needs imageX (or x)");
                    int iy = imageY ?? cy ?? throw Invalid(
                        "image click needs imageY (or y)");
                    if (imageWidth is not > 0 ||
                        imageHeight is not > 0)
                        throw Invalid(
                            "image click needs imageWidth/" +
                            "imageHeight (screenshot width/height)");
                    if (ix < 0 || ix >= imageWidth ||
                        iy < 0 || iy >= imageHeight)
                        throw Invalid(
                            $"image point ({ix},{iy}) image " +
                            $"{imageWidth}x{imageHeight} se bahir hai");
                    int? regionWidth = OptInt(p, "regionWidth");
                    int? regionHeight = OptInt(p, "regionHeight");
                    if ((regionWidth is null) !=
                        (regionHeight is null) ||
                        regionWidth is <= 0 ||
                        regionHeight is <= 0)
                        throw Invalid(
                            "regionWidth/regionHeight dono " +
                            "positive dein (screenshot result se)");
                    var screenSize = os.GetScreenSize();
                    usedRegionWidth = regionWidth ??
                        screenSize.Width;
                    usedRegionHeight = regionHeight ??
                        screenSize.Height;
                    usedOriginX = OptInt(p, "originX") ?? 0;
                    usedOriginY = OptInt(p, "originY") ?? 0;
                    (cx, cy) = CoordinateMap.ImageRegionToPhysical(
                        ix, iy, imageWidth.Value,
                        imageHeight.Value, usedOriginX,
                        usedOriginY, usedRegionWidth.Value,
                        usedRegionHeight.Value);
                    imageX = ix;
                    imageY = iy;
                }
                // v0.11.0 coordinate click andha nahi: point ke
                // neeche element confirm karo; expectName diya ho
                // aur na mile to click hi mat karo (offset par
                // ghalat cheez dabne se behtar rukna hai).
                // expectWindow/expectProcess diya ho to pehle
                // saboot ke samne wahi window hai; Chrome samne
                // ho aur Settings ka click ho to click hi nahi
                // hoga (v0.14.2 ghalat click ki jad).
                var expectWindow = OptString(p, "expectWindow");
                var expectProcess = OptString(p, "expectProcess");
                if (expectWindow is not null ||
                    expectProcess is not null)
                {
                    var nowDigest = await os.UiDigestAsync(50, ct)
                        .ConfigureAwait(false);
                    var guard = ScreenMemory.WindowGuard(
                        nowDigest, expectWindow, expectProcess);
                    if (guard is not null)
                        throw new AgentException(
                            ErrorCodes.NotFound, guard +
                            " Click nahi kiya.");
                }
                UiElementInfo? under = null;
                if (cx is not null && cy is not null)
                {
                    try
                    {
                        under = await os.UiAtPointAsync(
                            cx.Value, cy.Value, ct)
                            .ConfigureAwait(false);
                    }
                    catch { /* UIA na mile to purana rasta */ }
                    var expect = OptString(p, "expectName") ??
                        OptString(p, "expectContains");
                    if (expect is not null &&
                        (under is null ||
                         !under.Name.Contains(expect,
                            StringComparison.OrdinalIgnoreCase)))
                        throw new AgentException(
                            ErrorCodes.NotFound,
                            $"Click point ({cx},{cy}) ke neeche " +
                            $"\"{expect}\" nahi hai" +
                            (under is null ? " (element nahi mila)"
                                : $" — wahan \"{under.Name}\" " +
                                  $"({under.ControlType}) hai") +
                            ". Click nahi kiya; ui.find se element " +
                            "naam se dhoond kar ui.click karein.");
                }
                await os.MouseClickAsync(cx, cy, button, count, ct)
                    .ConfigureAwait(false);
                UiDisplayInfo? display = null;
                try
                {
                    display = await os.UiDisplayAsync(ct)
                        .ConfigureAwait(false);
                }
                catch { }
                return new
                {
                    clicked = true,
                    x = cx, y = cy,
                    convertedFromImage = fromImage,
                    imageX, imageY, imageWidth, imageHeight,
                    regionWidth = usedRegionWidth,
                    regionHeight = usedRegionHeight,
                    originX = fromImage ? usedOriginX : (int?)null,
                    originY = fromImage ? usedOriginY : (int?)null,
                    elementUnderPoint = under,
                    cursorX = display?.CursorX,
                    cursorY = display?.CursorY,
                    scale = display?.Scale,
                    physicalWidth = display?.PhysicalWidth,
                    physicalHeight = display?.PhysicalHeight,
                };
            }
            case CommandTypes.MouseDrag:
                await os.MouseDragAsync(ReqInt(p, "fromX"), ReqInt(p, "fromY"),
                    ReqInt(p, "toX"), ReqInt(p, "toY"),
                    Math.Clamp(OptInt(p, "durationMs") ?? 300, 0, 10000), ct).ConfigureAwait(false);
                return new { dragged = true };
            case CommandTypes.MouseScroll:
                await os.MouseScrollAsync(OptInt(p, "x"), OptInt(p, "y"),
                    ReqInt(p, "deltaY"), OptInt(p, "deltaX") ?? 0, ct).ConfigureAwait(false);
                return new { scrolled = true };
            case CommandTypes.KeyboardType:
            {
                var text = ReqString(p, "text", allowEmpty: true);
                if (text.Length > 10000) throw Invalid("text exceeds 10000 chars cap");
                // v0.11.0: password field mein agent kabhi type
                // nahi (mana kaam). Focused element password ho
                // to saaf mana; UIA na mile to purana rasta.
                UiElementInfo? focused = null;
                try
                {
                    focused = await os.UiFocusedAsync(ct)
                        .ConfigureAwait(false);
                }
                catch { }
                if (focused is { IsPassword: true })
                    throw new AgentException(
                        ErrorCodes.PolicyRefused,
                        "Password field mein agent type nahi karta " +
                        "— password Aamir khud likhein.");
                var before = focused?.Value;
                await os.KeyboardTypeAsync(text, ct).ConfigureAwait(false);
                // Readback saboot jab field value deta ho:
                // pehla harf gira ho to yahin pakra jayega.
                // Sust field value dair se update karta hai —
                // ek foran readback par mismatch nahi, poll
                // karo. Kata hua (200 char) value exact ka
                // saboot nahi ban sakta: exact null (maloom
                // nahi), jhoota false nahi.
                string? readback = null;
                bool? exact = null;
                if (focused is not null && before is not null &&
                    !focused.ValueTruncated)
                {
                    try
                    {
                        var expected = before + text;
                        var poll = await ReadbackPoll
                            .UntilExactAsync(async () =>
                            {
                                var nowFocused = await os
                                    .UiFocusedAsync(ct)
                                    .ConfigureAwait(false);
                                // Focus badal gaya (Enter se
                                // agli field) to doosri field
                                // ki value saboot nahi.
                                if (nowFocused is null ||
                                    nowFocused.ValueTruncated ||
                                    !UiMatching.SameElement(
                                        focused, nowFocused))
                                    return null;
                                return nowFocused.Value;
                            }, expected, timeoutMs: 800,
                            intervalMs: 100, ct)
                            .ConfigureAwait(false);
                        readback = poll.Last;
                        if (readback is not null)
                            exact = poll.Exact;
                    }
                    catch { }
                }
                return new
                {
                    typed = text.Length,
                    focusedElement = focused?.Name,
                    readback,
                    readbackExact = exact,
                };
            }
            case CommandTypes.KeyboardKey:
                await os.KeyboardKeyAsync(ReqString(p, "key"), ct).ConfigureAwait(false);
                return new { pressed = true };
            case CommandTypes.KeyboardHotkey:
            {
                var keys = ReqStringArray(p, "keys");
                if (keys.Count is 0 or > 6) throw Invalid("keys must have 1-6 entries");
                await os.KeyboardHotkeyAsync(keys, ct).ConfigureAwait(false);
                return new { pressed = true };
            }
            case CommandTypes.ClipboardGet:
                return new { text = await os.ClipboardGetAsync(ct).ConfigureAwait(false) };
            case CommandTypes.ClipboardSet:
            {
                var text = ReqString(p, "text", allowEmpty: true);
                if (text.Length > 100000) throw Invalid("clipboard text too large");
                await os.ClipboardSetAsync(text, ct).ConfigureAwait(false);
                return new { set = true };
            }
            case CommandTypes.AppOpen:
            {
                // elevated:true = admin haq se kholo; Windows UAC
                // host apne laptop par dega (sensitive gate pehle
                // host/chat ijazat check kar chuka hai).
                var launched = OptBool(p, "elevated") == true
                    ? await os.AppOpenElevatedAsync(
                        ReqString(p, "target"), OptString(p, "args"), ct)
                        .ConfigureAwait(false)
                    : await os.AppOpenAsync(
                        ReqString(p, "target"), OptString(p, "args"), ct)
                        .ConfigureAwait(false);
                return new { opened = true, launched };
            }
            case CommandTypes.WindowList:
                return await os.WindowListAsync(ct).ConfigureAwait(false);
            case CommandTypes.WindowFocus:
            {
                long? handle = OptLong(p, "handle");
                var title = OptString(p, "titleContains");
                if (handle is null && string.IsNullOrWhiteSpace(title))
                    throw Invalid("window.focus needs handle or titleContains");
                await os.WindowFocusAsync(handle, title, ct).ConfigureAwait(false);
                return new { focused = true };
            }
            case CommandTypes.ProcessList:
                return await os.ProcessListAsync(ct).ConfigureAwait(false);
            case CommandTypes.ProcessKill:
            {
                int pid = ReqInt(p, "pid");
                if (pid <= 0) throw Invalid("pid must be positive");
                await os.ProcessKillAsync(pid, ct).ConfigureAwait(false);
                return new { killed = pid };
            }
            case CommandTypes.ShellRun:
            {
                var shell = ReqString(p, "shell").ToLowerInvariant();
                if (shell is not ("powershell" or "cmd"))
                    throw Invalid("shell must be powershell|cmd");
                var script = ReqString(p, "script");
                if (script.Length > 50000) throw Invalid("script too large");
                // elevated:true = admin shell (driver install waghera);
                // UAC ijazat host khud dega, mana kare to saaf error.
                return OptBool(p, "elevated") == true
                    ? await os.ShellRunElevatedAsync(shell, script,
                        OptString(p, "cwd"), timeoutMs, ct)
                        .ConfigureAwait(false)
                    : await os.ShellRunAsync(shell, script,
                        OptString(p, "cwd"), timeoutMs, ct)
                        .ConfigureAwait(false);
            }
            case CommandTypes.FileList:
                return await os.FileListAsync(ReqString(p, "path"), ct).ConfigureAwait(false);
            case CommandTypes.FileRead:
            {
                int maxBytes = OptInt(p, "maxBytes") ?? FileOps.MaxReadBytes;
                if (maxBytes <= 0) throw Invalid("maxBytes must be positive");
                return await os.FileReadAsync(ReqString(p, "path"),
                    Math.Min(maxBytes, FileOps.MaxReadBytes), ct).ConfigureAwait(false);
            }
            case CommandTypes.FileWrite:
            {
                var b64 = ReqString(p, "contentBase64", allowEmpty: true);
                if (b64.Length > FileOps.MaxReadBytes * 4 / 3 + 1024)
                    throw new AgentException(ErrorCodes.TooLarge,
                        "file.write exceeds 4 MiB cap.");
                byte[] content;
                try { content = Convert.FromBase64String(b64); }
                catch (FormatException) { throw Invalid("contentBase64 is not valid base64"); }
                if (content.Length > FileOps.MaxReadBytes)
                    throw new AgentException(ErrorCodes.TooLarge, "file.write exceeds 4 MiB cap.");
                await os.FileWriteAsync(ReqString(p, "path"), content,
                    OptBool(p, "overwrite") ?? false, ct).ConfigureAwait(false);
                return new { written = content.Length };
            }
            case CommandTypes.FileCopy:
                await os.FileCopyAsync(ReqString(p, "from"), ReqString(p, "to"),
                    OptBool(p, "overwrite") ?? false, ct).ConfigureAwait(false);
                return new { copied = true };
            case CommandTypes.FileMove:
                await os.FileMoveAsync(ReqString(p, "from"), ReqString(p, "to"),
                    OptBool(p, "overwrite") ?? false, ct).ConfigureAwait(false);
                return new { moved = true };
            case CommandTypes.FileMkdir:
                await os.FileMkdirAsync(ReqString(p, "path"), ct).ConfigureAwait(false);
                return new { created = true };
            case CommandTypes.FileDelete:
                await os.FileDeleteAsync(ReqString(p, "path"),
                    OptBool(p, "recursive") ?? false, ct).ConfigureAwait(false);
                return new { deleted = true };
            case CommandTypes.FileZip:
            {
                var sources = ReqStringArray(p, "sources");
                if (sources.Count == 0) throw Invalid("sources must not be empty");
                await os.FileZipAsync(sources, ReqString(p, "zipPath"), ct).ConfigureAwait(false);
                return new { zipped = true };
            }
            case CommandTypes.FileUnzip:
                await os.FileUnzipAsync(ReqString(p, "zipPath"), ReqString(p, "destDir"), ct)
                    .ConfigureAwait(false);
                return new { unzipped = true };
            case CommandTypes.FileSearch:
                return await os.FileSearchAsync(ReqString(p, "root"),
                    ReqString(p, "nameContains"),
                    Math.Clamp(OptInt(p, "maxResults") ?? 100, 1, FileOps.MaxSearchResultsCap),
                    ct).ConfigureAwait(false);
            case CommandTypes.SystemInfo:
                return await os.SystemInfoAsync(ct).ConfigureAwait(false);
            case CommandTypes.SystemStartup:
                return await os.SystemStartupAsync(ct).ConfigureAwait(false);
            case CommandTypes.SystemServices:
                return await os.SystemServicesAsync(ct).ConfigureAwait(false);
            case CommandTypes.SystemEvents:
                return await os.SystemEventsAsync(
                    Math.Clamp(OptInt(p, "count") ?? 50, 1, 500), ct).ConfigureAwait(false);
            case CommandTypes.PowerLock:
                await os.PowerAsync("lock", ct).ConfigureAwait(false);
                return new { action = "lock" };
            case CommandTypes.PowerSleep:
                await os.PowerAsync("sleep", ct).ConfigureAwait(false);
                return new { action = "sleep" };
            case CommandTypes.PowerRestart:
                await os.PowerAsync("restart", ct).ConfigureAwait(false);
                return new { action = "restart" };
            case CommandTypes.PowerShutdown:
                await os.PowerAsync("shutdown", ct).ConfigureAwait(false);
                return new { action = "shutdown" };
            case CommandTypes.SecurityStatus:
            {
                var snapshot = await os.SecurityStatusAsync(ct).ConfigureAwait(false);
                var recent = _opt.Security.Recent(100);
                return new
                {
                    firewallEnabled = snapshot.FirewallEnabled,
                    defenderEnabled = snapshot.DefenderEnabled,
                    defenderRealTimeProtection = snapshot.DefenderRealTimeProtection,
                    detail = snapshot.Detail,
                    recentEventCount = recent.Count,
                    highSeverityCount = recent.Count(e => e.Severity == "high"),
                    lastEventPkt = recent.FirstOrDefault()?.TimePkt,
                    recoveryChecklist = RecoveryChecklist.Items,
                    note = "IP ke peeche asal shakhs sirf police/court ISP se maloom kar sakti hai. " +
                           "Hack-back ghair-qanooni hai.",
                };
            }
            case CommandTypes.SecurityEvents:
            {
                int limit = Math.Clamp(OptInt(p, "limit") ?? 50, 1, 200);
                return _opt.Security.Recent(limit);
            }
            case CommandTypes.SecurityIpLookup:
                return await _opt.IpLookup.LookupAsync(ReqString(p, "ip"), ct)
                    .ConfigureAwait(false);
            case CommandTypes.SecurityBlockIp:
            {
                var ip = ReqString(p, "ip");
                if (!System.Net.IPAddress.TryParse(ip, out _))
                    throw Invalid("Valid IP address nahi hai: " + ip);
                await os.BlockIpAsync(ip, ct).ConfigureAwait(false);
                _opt.Security.Record("ip_blocked", "info", ip, null,
                    "User approval ke baad IP local firewall mein block kiya gaya.");
                return new { blocked = ip };
            }
            case CommandTypes.SecurityEvidenceExport:
            {
                byte[]? screenshot = null;
                if (OptBool(p, "includeScreenshot") ?? false)
                {
                    try
                    {
                        var shot = await os.ScreenshotAsync(null, null, null, null, 1280, new ScreenshotOptions(), ct)
                            .ConfigureAwait(false);
                        screenshot = Convert.FromBase64String(shot.ImageBase64);
                    }
                    catch { screenshot = null; } // evidence still exports without it
                }
                Directory.CreateDirectory(_opt.EvidenceDirectory);
                var zipPath = Path.Combine(_opt.EvidenceDirectory,
                    "evidence-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss") + ".zip");
                var exported = EvidenceExporter.Export(
                    _opt.Security.Log.FilePath, _opt.Log?.FilePath, zipPath,
                    screenshot, _opt.DeviceName);
                // {path, sha256, sizeBytes}; small zips also inline as
                // contentBase64 so the controller can save directly.
                string? contentBase64 = exported.SizeBytes <= 4 * 1024 * 1024
                    ? Convert.ToBase64String(File.ReadAllBytes(exported.ZipPath))
                    : null;
                return new
                {
                    path = exported.ZipPath,
                    sha256 = exported.Sha256,
                    sizeBytes = exported.SizeBytes,
                    contentBase64,
                };
            }

            // ---------- task checkpoints (resume rule) ----------
            case CommandTypes.TaskCreate:
            {
                var workspaceId = ResolveWorkspaceId(p);
                var paths = ParsePaths(p);
                ValidateOutputPaths(workspaceId, paths, null);
                var task = _opt.Tasks.Create(
                    ReqString(p, "title"),
                    OptString(p, "goalSummary") ?? "",
                    CommandOrigins.Name(CommandOrigins.Parse(cmd.Origin)),
                    workspaceId, ParseSteps(p), paths,
                    approvedSensitive: cmd.Approved,
                    approvedCostCredits: OptDouble(p, "approvedCostCredits") ?? 0,
                    scopeNote: OptString(p, "scopeNote") ?? "");
                AppendWorkspaceActivity(task, cmd.Type, true, null, cmd.Origin);
                return TaskPayload(task);
            }
            case CommandTypes.TaskCheckpoint:
            {
                var taskId = ReqString(p, "taskId");
                var existing = _opt.Tasks.Get(taskId)
                    ?? throw new AgentException(ErrorCodes.NotFound,
                        "Task checkpoint nahi mila: " + taskId);
                if (OptBool(p, "gateApproved") == true &&
                    CommandOrigins.Parse(cmd.Origin) == CommandOrigin.Voice)
                    throw new AgentException(ErrorCodes.VoiceRefused,
                        "Approval gate voice se approve nahi hota; " +
                        "chat se approval dein.");
                var paths = Prop(p, "paths") is null ? null : ParsePaths(p);
                ValidateOutputPaths(existing.WorkspaceId, paths,
                    OptString(p, "outputPath"));
                var task = _opt.Tasks.Checkpoint(taskId,
                    OptInt(p, "stepIndex"), OptString(p, "stepAction"),
                    OptString(p, "detail"), OptString(p, "pendingApproval"),
                    OptString(p, "stateSummary"), paths,
                    OptString(p, "source"), OptDouble(p, "costCredits"),
                    OptString(p, "outputPath"), OptStringArray(p, "policyChecklist"),
                    OptString(p, "note"), OptBool(p, "gateApproved"));
                AppendWorkspaceActivity(task, cmd.Type, true, null, cmd.Origin);
                return TaskPayload(task);
            }
            case CommandTypes.TaskGet:
            {
                var task = _opt.Tasks.Get(ReqString(p, "taskId"))
                    ?? throw new AgentException(ErrorCodes.NotFound,
                        "Task checkpoint nahi mila.");
                return TaskPayload(task);
            }
            case CommandTypes.TaskList:
            {
                var workspaceId = OptString(p, "workspaceId");
                return _opt.Tasks.List(workspaceId, OptString(p, "status"))
                    .Select(t => TaskSummary(t)).ToList();
            }
            case CommandTypes.TaskPause:
            {
                var task = _opt.Tasks.Pause(ReqString(p, "taskId"),
                    OptString(p, "reason") ?? "user_pause");
                AppendWorkspaceActivity(task, cmd.Type, true, null, cmd.Origin);
                return TaskPayload(task);
            }
            case CommandTypes.TaskResume:
            {
                // Fresh-login / voice-sensitive gates already ran.
                var task = _opt.Tasks.MarkResumed(ReqString(p, "taskId"));
                AppendWorkspaceActivity(task, cmd.Type, true, null, cmd.Origin);
                return await ResumePayloadAsync(task, ct).ConfigureAwait(false);
            }
            case CommandTypes.TaskComplete:
            {
                var task = _opt.Tasks.Complete(ReqString(p, "taskId"),
                    OptString(p, "completionReport") ?? "",
                    queueReport: !_opt.Session.IsLoggedIn());
                AppendWorkspaceActivity(task, cmd.Type, true, null, cmd.Origin);
                return TaskPayload(task);
            }
            case CommandTypes.TaskCancel:
            {
                // Cancel requires a login session (login gate above).
                var task = _opt.Tasks.Cancel(ReqString(p, "taskId"));
                AppendWorkspaceActivity(task, cmd.Type, true, null, cmd.Origin);
                return TaskPayload(task);
            }
            // ---------- workspaces (isolation) ----------
            case CommandTypes.WorkspaceCreate:
            {
                var workspace = _opt.Workspaces.Create(
                    ReqString(p, "name"), OptString(p, "contextSummary") ?? "");
                return WorkspacePayload(workspace);
            }
            case CommandTypes.WorkspaceList:
                return _opt.Workspaces.List(OptBool(p, "includeArchived") ?? false)
                    .Select(w => WorkspacePayload(w)).ToList();
            case CommandTypes.WorkspaceSwitch:
                return WorkspacePayload(_opt.Workspaces.Switch(ReqString(p, "workspaceId")));
            case CommandTypes.WorkspaceArchive:
                return WorkspacePayload(_opt.Workspaces.Archive(
                    ReqString(p, "workspaceId"), OptBool(p, "archived") ?? true));
            case CommandTypes.WorkspaceGet:
            {
                var workspace = _opt.Workspaces.Get(ReqString(p, "workspaceId"))
                    ?? throw new AgentException(ErrorCodes.NotFound,
                        "Workspace nahi mila.");
                return WorkspacePayload(workspace);
            }
            // ---------- connector registry ----------
            case CommandTypes.ConnectorRegister:
            {
                // Channel lazmi (naam/id ya app mein chuna hua).
                var regChannel = ResolveChannel(p,
                    "connector register");
                var connector = _opt.Connectors.Register(
                    ReqString(p, "label"), ReqString(p, "platform"),
                    OptString(p, "accountLabel") ?? "",
                    ReqString(p, "loginRoute"),
                    OptStringArray(p, "allowedTasks"),
                    OptString(p, "creditCostNotes") ?? "",
                    OptStringArray(p, "policyFlags"),
                    OptBool(p, "policyAttestation") ?? false,
                    OptString(p, "costTier"), regChannel);
                var workspaceId = OptString(p, "workspaceId");
                if (!string.IsNullOrWhiteSpace(workspaceId))
                    _opt.Workspaces.SetConnectorAllowed(workspaceId,
                        connector.ConnectorId, true);
                return connector;
            }
            case CommandTypes.ConnectorList:
            {
                var listChannelKey = ChannelParam(p);
                var listChannel = listChannelKey is null
                    ? null : _opt.Connectors.RequireChannel(
                        listChannelKey, "connector list");
                return _opt.Connectors.List(OptString(p, "platform"),
                    listChannel?.ChannelId);
            }
            // ---------- channels (v0.7.2) ----------
            case CommandTypes.ChannelList:
            {
                // v0.7.3: search (naam ka hissa) + har channel
                // card ka khulasa (avatar/counts/aakhri kaam).
                var search = OptString(p, "search") ?? "";
                return new
                {
                    channels = _opt.Connectors
                        .SearchChannels(search)
                        .Select(c => ChannelPayload(c)).ToList(),
                    search,
                    activeChannelId = _opt.Connectors.ActiveChannelId,
                    activeChannelName =
                        _opt.Connectors.ActiveChannel()?.Name ?? "",
                    note = "Har channel ke apne connectors hain. " +
                           "Kaam se pehle channel chunna lazmi hai; " +
                           "doosre channel se kuch nahi liya jayega.",
                };
            }
            case CommandTypes.ChannelCreate:
                // Local-only (OriginGate): naam user app mein likhta hai.
                return ChannelPayload(_opt.Connectors.CreateChannel(
                    ReqString(p, "name")));
            case CommandTypes.ChannelRename:
                return ChannelPayload(_opt.Connectors.RenameChannel(
                    ReqString(p, "channelId"), ReqString(p, "name")));
            case CommandTypes.ChannelDelete:
            {
                var (deleted, removed) =
                    _opt.Connectors.DeleteChannel(
                        ReqString(p, "channelId"));
                return new { deleted, connectorsRemoved = removed };
            }
            case CommandTypes.ChannelSelect:
                return ChannelPayload(_opt.Connectors.SelectChannel(
                    ReqString(p, "channelId")));
            case CommandTypes.ChannelCalendar:
            {
                // v0.7.3 calendar: kis channel ki kis tarikh ko
                // konsi video upload, kitni tayyar/baqi; aur ek
                // production din mein sab channels ki videos.
                var today = ChannelSchedule.TodayPkt(
                    DateTimeOffset.UtcNow);
                DateOnly? from = ChannelSchedule.TryParseDate(
                    OptString(p, "from"), out var f) ? f : null;
                DateOnly? to = ChannelSchedule.TryParseDate(
                    OptString(p, "to"), out var t2) ? t2 : null;
                var productionText = OptString(p, "productionDate");
                // Default production din: pehli production
                // (aaj+5) agar woh aane wali hai, warna aaj.
                var firstProduction = ChannelSchedule.ProductionDate(
                    ChannelSchedule.FirstUploadDate(today));
                var productionDay = ChannelSchedule.TryParseDate(
                    productionText, out var pd)
                    ? pd
                    : firstProduction > today
                        ? firstProduction : today;
                var days = ChannelCalendar.Build(
                    _opt.Tasks.List(), from, to);
                return new
                {
                    todayPkt = ChannelSchedule.DateFolderName(today),
                    firstUploadDate = ChannelSchedule
                        .DateFolderName(
                            ChannelSchedule.FirstUploadDate(today)),
                    productionBeforeUploadDays = ChannelSchedule
                        .ProductionBeforeUploadDays,
                    days,
                    readyTotal = days.Sum(d => d.ReadyCount),
                    remainingTotal = days.Sum(d => d.RemainingCount),
                    productionPlan = new
                    {
                        productionDate = ChannelSchedule
                            .DateFolderName(productionDay),
                        uploadDate = ChannelSchedule.DateFolderName(
                            productionDay.AddDays(ChannelSchedule
                                .ProductionBeforeUploadDays)),
                        entries = ChannelCalendar.ProductionPlan(
                            _opt.Tasks.List(), productionDay),
                    },
                    note = "Uploading aaj se 15 din baad start; " +
                           "video upload se 10 din pehle banna " +
                           "start. Folder tartib: Channel Naam/" +
                           "tarikh — video + material usi mein, " +
                           "Drive/PC dono par. Ek production din " +
                           "mein sab channels ki us din wali " +
                           "videos, har ek apni folder mein.",
                };
            }
            case CommandTypes.VoiceDirectPlan:
            {
                // v0.7.4 direct voice: channel lazmi, usi
                // channel ke Gmail/profile label ke saath
                // AnyVoiceLab direct page plan. Script hisso
                // mein (50,000 tak), clipboard copy-ready.
                var voiceChannel = ResolveChannel(p,
                    "voice direct plan");
                var record = _opt.Connectors.List(
                        ConnectorPlatforms.AnyVoiceLab,
                        voiceChannel.ChannelId).FirstOrDefault();
                var script = OptString(p, "script") ?? "";
                var plan = DirectVoice.Plan(voiceChannel.Name,
                    record?.AccountLabelMasked ?? "",
                    voiceChannel.VoiceName, script,
                    OptString(p, "uploadDate") ?? "");
                var includeChunks =
                    OptBool(p, "includeChunks") ?? false;
                return new
                {
                    plan.ButtonLabel, plan.Url,
                    channelId = voiceChannel.ChannelId,
                    plan.ChannelName, plan.AccountLabelMasked,
                    plan.AccountNote, plan.VoiceName,
                    plan.MaxCharacters, plan.ScriptCharacters,
                    plan.ChunkCount, plan.ChunkCharacters,
                    chunks = includeChunks
                        ? DirectVoice.SplitScript(script)
                        : new List<string>(),
                    plan.EstimatedVoiceMinutes,
                    plan.VideoDurationNote,
                    plan.VoiceFileRelativePath, plan.ClipsNote,
                    plan.CapCutSteps, plan.TermsNote, plan.Note,
                };
            }
            case CommandTypes.VoiceSave:
            {
                // Download ki hui voice channel/tarikh folder
                // mein voice.mp3 save + verify; galat folder
                // ya overwrite bina tasdeeq rok.
                var saveChannel = ResolveChannel(p, "voice save");
                return DirectVoice.SaveVoiceFile(
                    ReqString(p, "sourcePath"),
                    ReqString(p, "destinationRoot"),
                    saveChannel.Name,
                    OptString(p, "uploadDate") ?? "",
                    OptBool(p, "overwrite") ?? false);
            }
            case CommandTypes.ConnectorCatalog:
            {
                // Is channel ke catalog connectors + halat. Channel
                // na chuna ho to pehle channel banane/chunne ko kaho
                // (halat kisi doosre channel ki nahi dikhti).
                var catKey = ChannelParam(p);
                var catChannel = catKey is not null
                    ? _opt.Connectors.RequireChannel(catKey,
                        "connector catalog")
                    : _opt.Connectors.ActiveChannel();
                return new
                {
                    channelId = catChannel?.ChannelId ?? "",
                    channelName = catChannel?.Name ?? "",
                    channels = _opt.Connectors.ListChannels()
                        .Select(c => ChannelPayload(c)).ToList(),
                    connectors = catChannel is null
                        ? new List<ConnectorStatus>()
                        : _opt.Connectors.CatalogStatus(catChannel),
                    pipelinePlan = ConnectorCatalog.PipelinePlan.Select(
                        plan => new
                        {
                            purpose = plan.Purpose,
                            purposeLabel =
                                ConnectorPurposes.Label(plan.Purpose),
                            platforms = plan.Platforms,
                        }).ToList(),
                    note = (catChannel is null
                        ? "Pehle Connectors page par channel ka " +
                          "naam likh kar channel banayen/chunein — " +
                          "har channel ke connectors alag hain. "
                        : "Channel \"" + catChannel.Name +
                          "\" ke connectors. ") +
                           "Login hamesha aap khud browser/app mein " +
                           "karenge — agent password/OTP kabhi nahi " +
                           "dalti. Paid/credits par kharch se pehle " +
                           "approval lazmi hai. Kharcha: 0 default.",
                };
            }
            case CommandTypes.ConnectorConnect:
                // Local-only (OriginGate): user ne browser mein khud
                // login karke app mein tasdeeq ki — isi channel ke
                // neeche, doosre channel ki halat nahi badalti.
                return _opt.Connectors.MarkConnected(
                    ReqString(p, "platform"),
                    ResolveChannel(p, "connector connect"),
                    OptString(p, "accountLabel") ?? "");
            case CommandTypes.ConnectorDisconnect:
                return new
                {
                    disconnected = _opt.Connectors.MarkDisconnected(
                        ReqString(p, "platform"),
                        ResolveChannel(p, "connector disconnect")),
                };
            case CommandTypes.ConnectorTest:
            {
                // Halat check ka natija likho. Asal check app/browser
                // mein hota hai; yahan sirf waqt + saade alfaaz.
                var platform = ReqString(p, "platform");
                var testChannel = ResolveChannel(p, "connector test");
                var record = _opt.Connectors.List(platform,
                        testChannel.ChannelId).FirstOrDefault();
                if (record is null || !record.Connected)
                    return new
                    {
                        platform,
                        channelId = testChannel.ChannelId,
                        channelName = testChannel.Name,
                        connected = false,
                        ok = false,
                        note = "Channel \"" + testChannel.Name +
                               "\" mein yeh connector abhi connect " +
                               "nahi hai. Connectors page par yahi " +
                               "channel chun kar Connect dabayen, " +
                               "browser mein khud login karein, phir " +
                               "tasdeeq dabayen. Doosre channel ka " +
                               "connector nahi liya jayega.",
                    };
                var tested = _opt.Connectors.MarkTested(platform,
                    testChannel,
                    OptBool(p, "ok") ?? true,
                    OptString(p, "note") ??
                    "Connect halat maujood hai.");
                return new
                {
                    platform,
                    channelId = testChannel.ChannelId,
                    channelName = testChannel.Name,
                    connected = true,
                    ok = OptBool(p, "ok") ?? true,
                    lastTestedAtUtc = tested.LastTestedAtUtc,
                    lastTestResult = tested.LastTestResult,
                };
            }
            case CommandTypes.ConnectorChoose:
            {
                // Pipeline maqsad ke liye connector chunna:
                // script=Claude, thumbnail=ChatGPT, voice=ElevenLabs…
                var purpose = ReqString(p, "purpose")
                    .Trim().ToLowerInvariant();
                if (!ConnectorPurposes.All.Contains(purpose))
                    throw Invalid("Maqsad in mein se ho: " +
                        string.Join(", ", ConnectorPurposes.All));
                // Channel lazmi; task bound ho to usi task ka
                // channel, param se mismatch ho to rok.
                var chooseChannel = ResolveChannel(p,
                    "connector choose");
                return ConnectorCatalog.ChooseForPurpose(purpose,
                    _opt.Connectors.List(
                        channelId: chooseChannel.ChannelId),
                    chooseChannel);
            }
            case CommandTypes.ConnectorGet:
                return _opt.Connectors.Get(ReqString(p, "connectorId"))
                    ?? throw new AgentException(ErrorCodes.NotFound,
                        "Connector nahi mila.");
            case CommandTypes.ConnectorRemove:
            {
                var removeId = ReqString(p, "connectorId");
                if (ChannelParam(p) is not null)
                {
                    var removeChannel = ResolveChannel(p,
                        "connector remove");
                    var existing = _opt.Connectors.Get(removeId);
                    if (existing is not null)
                        ChannelRules.EnsureSameChannel(
                            removeChannel, existing);
                }
                return new { removed = _opt.Connectors.Remove(removeId) };
            }
            case CommandTypes.ConnectorUse:
            {
                // Gate/record only: the actual platform work happens through
                // browser/app commands. Cost approval + rotation gates ran
                // earlier; workspace permission + allowed-task checks here.
                // Channel lazmi aur connector sirf isi channel ka:
                // doosre channel ka connector manga jaye to saaf rok.
                var useChannel = ResolveChannel(p, "connector use");
                var requestedId = OptString(p, "connectorId");
                var connector = (string.IsNullOrWhiteSpace(requestedId)
                    ? ZeroCostPolicy.SelectDefault(
                        _opt.Connectors.List(
                            channelId: useChannel.ChannelId),
                        OptString(p, "taskKind") ?? "")
                    : _opt.Connectors.Get(requestedId))
                    ?? throw new AgentException(ErrorCodes.NotFound,
                        "Channel \"" + useChannel.Name + "\" mein " +
                        "connector nahi mila. Pehle isi channel ke " +
                        "neeche connect karein.");
                ChannelRules.EnsureSameChannel(useChannel, connector);
                var workspaceId = ResolveWorkspaceId(p);
                var workspace = string.IsNullOrWhiteSpace(workspaceId)
                    ? null : _opt.Workspaces.Get(workspaceId);
                if (workspace is null ||
                    !workspace.AllowedConnectorIds.Contains(connector.ConnectorId))
                    throw new AgentException(ErrorCodes.PolicyRefused,
                        "Yeh connector is workspace mein allowed nahi hai. " +
                        "Pehle workspace mein connector allow karein.");
                var taskKind = OptString(p, "taskKind") ?? "";
                if (connector.AllowedTasks.Count > 0 &&
                    !connector.AllowedTasks.Contains(taskKind,
                        StringComparer.OrdinalIgnoreCase))
                    throw new AgentException(ErrorCodes.PolicyRefused,
                        "Yeh kaam (" + taskKind + ") is connector ke allowed " +
                        "tasks mein nahi hai.");
                var cost = OptDouble(p, "estimatedCredits") ?? 0;
                if (OptString(p, "taskId") is { } spendTaskId)
                    _opt.Tasks.RecordSpend(spendTaskId, cost);
                _opt.Workspaces.AppendActivity(workspace,
                    OptString(p, "taskId") ?? "", cmd.Type, true, null, cmd.Origin);
                return new
                {
                    authorized = true,
                    channelId = useChannel.ChannelId,
                    channelName = useChannel.Name,
                    connectorId = connector.ConnectorId,
                    platform = connector.Platform,
                    label = connector.Label,
                    accountLabelMasked = connector.AccountLabelMasked,
                    loginRoute = connector.LoginRoute,
                    workspaceId = workspace.WorkspaceId,
                    taskKind,
                    estimatedCredits = cost,
                    costTier = connector.CostTier,
                    kharcha = ZeroCostPolicy.CostsMoney(connector.CostTier)
                        ? "paid/credits (approval ke saath)" : "Kharcha: 0",
                    freeAlternative = ZeroCostPolicy.FreeAlternative(
                        connector.Platform, taskKind),
                    note = "Credits kharch record checkpoint mein likhein. " +
                           "Password/API key kabhi chat/command mein nahi.",
                };
            }
            // ---------- video pipeline ----------
            case CommandTypes.PipelineCreate:
            {
                var workspaceId = ResolveWorkspaceId(p);
                if (string.IsNullOrWhiteSpace(workspaceId))
                    throw Invalid("pipeline.create ke liye workspaceId lazmi hai " +
                                  "(ya pehle workspace switch karein).");
                var workspace = _opt.Workspaces.Get(workspaceId)
                    ?? throw new AgentException(ErrorCodes.NotFound,
                        "Workspace nahi mila: " + workspaceId);
                // Channel lazmi: pipeline sirf isi channel ke
                // connectors se chalegi (naam/id ya app mein chuna).
                var pipeChannel = ResolveChannel(p, "video pipeline",
                    warnIfDifferentFromActive: true);
                var saveDestination = OptString(p, "saveDestination") ?? "";
                if (saveDestination.Trim().Length > 0 &&
                    SaveDestinations.Normalize(saveDestination).Length == 0)
                    throw Invalid("saveDestination in mein se ho: " +
                        string.Join(", ", SaveDestinations.All));
                // v0.7.3 schedule: upload tarikh di ho to wahi
                // (pehli upload aaj+15 se pehle mana), na di ho
                // to is channel ki agli khali tarikh auto.
                // Production upload se 10 din pehle start.
                var todayPkt = ChannelSchedule.TodayPkt(
                    DateTimeOffset.UtcNow);
                var uploadDateText = OptString(p, "uploadDate");
                var uploadDate = string.IsNullOrWhiteSpace(
                        uploadDateText)
                    ? ChannelSchedule.NextUploadDate(todayPkt,
                        _opt.Tasks.List()
                            .Where(t => string.Equals(t.ChannelId,
                                pipeChannel.ChannelId,
                                StringComparison.OrdinalIgnoreCase) &&
                                ChannelSchedule.TryParseDate(
                                    t.UploadDate, out _))
                            .Select(t =>
                            {
                                ChannelSchedule.TryParseDate(
                                    t.UploadDate, out var d);
                                return d;
                            }))
                    : ChannelSchedule.RequireUploadDate(
                        uploadDateText, todayPkt);
                var productionDate =
                    ChannelSchedule.ProductionDate(uploadDate);
                var steps = VideoPipelineTemplate.Steps(
                    OptString(p, "materialSource") ?? "",
                    OptString(p, "competitorOrNiche") ?? "",
                    OptString(p, "clipSource") ?? "",
                    saveDestination, pipeChannel.Name,
                    ChannelSchedule.DateFolderName(uploadDate),
                    pipeChannel.VoicePlatform,
                    pipeChannel.VoiceName);
                // Folder tartib auto banao + verify (PC):
                // Channel Naam/tarikh/clips — video + material
                // (script/title/caption/thumbnail) tarikh
                // folder mein, clips us ke andar.
                var channelFolder = ChannelSchedule
                    .ChannelFolderPath(
                        _opt.Workspaces.FolderPath(workspace),
                        pipeChannel.Name);
                var dateFolder = ChannelSchedule.DateFolderPath(
                    _opt.Workspaces.FolderPath(workspace),
                    pipeChannel.Name, uploadDate);
                var clipsFolder = Path.Combine(dateFolder, "clips");
                Directory.CreateDirectory(clipsFolder);
                if (!Directory.Exists(channelFolder) ||
                    !Directory.Exists(dateFolder) ||
                    !Directory.Exists(clipsFolder))
                    throw new AgentException(ErrorCodes.OsError,
                        "Channel/tarikh folder nahi ban saka: " +
                        dateFolder);
                var pipeTitle = OptString(p, "title") ??
                    "Video pipeline";
                if (!pipeTitle.Contains(pipeChannel.Name,
                        StringComparison.OrdinalIgnoreCase))
                    pipeTitle += " — " + pipeChannel.Name;
                var task = _opt.Tasks.Create(
                    pipeTitle,
                    OptString(p, "goalSummary") ??
                        "Checkpointed video pipeline (original content).",
                    CommandOrigins.Name(CommandOrigins.Parse(cmd.Origin)),
                    workspaceId, steps,
                    approvedSensitive: cmd.Approved,
                    approvedCostCredits: OptDouble(p, "approvedCostCredits") ?? 0,
                    scopeNote: OptString(p, "scopeNote") ??
                        "Video pipeline: export + verify tak complete hoga.",
                    paths: new List<TaskPath>
                    {
                        new() { Kind = "output",
                                Path = _opt.Workspaces.FolderPath(workspace) },
                        new() { Kind = "output", Path = channelFolder },
                        new() { Kind = "output", Path = dateFolder },
                        new() { Kind = "output", Path = clipsFolder },
                    },
                    channelId: pipeChannel.ChannelId,
                    channelName: pipeChannel.Name,
                    uploadDate: ChannelSchedule.DateFolderName(
                        uploadDate));
                AppendWorkspaceActivity(task, cmd.Type, true, null, cmd.Origin);
                return new
                {
                    task = TaskPayload(task),
                    channelId = pipeChannel.ChannelId,
                    channelName = pipeChannel.Name,
                    channelFolder,
                    channelFolderName =
                        ChannelRules.FolderName(pipeChannel.Name),
                    driveChannelFolderName =
                        ChannelRules.FolderName(pipeChannel.Name),
                    // v0.7.3: folder naam+count verify dono jagah.
                    channelFolderCheck = new
                    {
                        pc = ChannelRules.VerifyLocalFolder(
                            channelFolder, pipeChannel.Name),
                        googleDrive = ChannelRules.VerifyDriveFolder(
                            ChannelRules.FolderName(pipeChannel.Name),
                            pipeChannel.Name),
                    },
                    // v0.7.3 schedule + folder tartib.
                    uploadDate = ChannelSchedule.DateFolderName(
                        uploadDate),
                    productionDate = ChannelSchedule.DateFolderName(
                        productionDate),
                    firstUploadDate = ChannelSchedule.DateFolderName(
                        ChannelSchedule.FirstUploadDate(todayPkt)),
                    dateFolder,
                    dateFolderName = ChannelSchedule.DateFolderName(
                        uploadDate),
                    driveDateFolderPath = ChannelSchedule
                        .DriveDateFolderPath(pipeChannel.Name,
                            uploadDate),
                    materialPaths = ChannelSchedule.MaterialPaths(
                        dateFolder),
                    clipsFolder,
                    policyChecklistRequired =
                        VideoPipelineTemplate.PolicyChecklistItems,
                    workspaceFolder = _opt.Workspaces.FolderPath(workspace),
                    workflow = VideoPipelineTemplate.WorkflowOrder,
                    gates = steps.Where(st => st.ApprovalGate.Length > 0)
                        .Select(st => new
                        {
                            step = st.CommandType,
                            gate = st.ApprovalGate,
                            label = ApprovalGates.Label(st.ApprovalGate),
                            approved = st.GateApproved,
                        }).ToList(),
                    saveDestinations = SaveDestinations.All.ToArray(),
                    rules = new[]
                    {
                        "Tartib: title search -> title analyze tools -> cloud AI final title (title-ok) -> script analyze tools -> cloud AI final script (script-ok) -> cloud prompts -> clips prompts clip generator ko + thumbnail prompt ChatGPT ko -> clips folder save -> CapCut editing animation/effect sab -> save jagah select -> wahan bhejo.",
                        "Thumbnail sirf ChatGPT se; final title/script/prompts sirf cloud AI (Claude) se.",
                        "Voice channel ki select ki hui: AnyVoiceLab free long-form (terms: free plan commercial use mana, monetization ke liye Premium/ElevenLabs paid) ya ElevenLabs paid option. Music Suno/Udio ya free, stock Pexels/Pixabay, edit CapCut.",
                        "Paid/credits par kharcha pehle dikha kar approval (paid-approval gate); gate voice se approve nahi hota.",
                        "Channel \"" + pipeChannel.Name + "\" ke connectors hi use honge — doosre channel se kuch nahi liya jayega; mismatch par rok.",
                        "Folder tartib: Channel Naam/tarikh — video + script/title/caption/thumbnail/clips sab usi tarikh folder mein, Drive ho ya PC; galat channel/tarikh folder mein save rok hai.",
                        "Schedule: uploading aaj se 15 din baad start, video upload tarikh se 10 din pehle banna start. Is video ki upload " + ChannelSchedule.DateFolderName(uploadDate) + ", production " + ChannelSchedule.DateFolderName(productionDate) + " se.",
                        "Jo connector connect nahi, pehle Connectors page par yahi channel chun kar connect karein (login user khud).",
                        "Script policy checklist lazmi (reused/repetitious, AI disclosure, copyright, advertiser-friendly).",
                        "ElevenLabs account rotation/limit evasion mana hai.",
                        "Har step ka connector, halat, source + cost + output path checkpoint mein likhein; resume wahin se hoga.",
                    },
                };
            }
            default:
                throw new AgentException(ErrorCodes.UnknownType, "Unknown command type: " + cmd.Type);
        }
    }


    // ---- task / workspace / connector helpers ----

    /// <summary>
    /// User correction 2026-12-24: an already-started, already-approved
    /// task (especially a CapCut video edit) must COMPLETE even if the
    /// login session expires while the user is away. Commands bound to an active
    /// task and inside its recorded scope are allowed unverified;
    /// checkpoint/complete bookkeeping for that task too. Everything else
    /// (new tasks, unbound commands, out-of-scope steps) stays blocked.
    /// </summary>
    private bool IsInScopeRunningTaskWork(CommandObj command)
    {
        var taskId = OptString(command.Params, "taskId");
        if (string.IsNullOrWhiteSpace(taskId)) return false;
        var task = _opt.Tasks.Get(taskId);
        if (task is null || task.Status != TaskStatuses.Active) return false;
        if (command.Type is CommandTypes.TaskCheckpoint
            or CommandTypes.TaskComplete or CommandTypes.TaskGet)
            return true;
        return TaskCheckpointManager.ScopeViolation(task, command) is null;
    }

    /// <summary>Out-of-scope work on a running task pauses it at the
    /// current step, waiting for fresh login + approval (decision needed).</summary>
    private void PauseOutOfScopeTask(CommandObj command)
    {
        var taskId = OptString(command.Params, "taskId");
        if (string.IsNullOrWhiteSpace(taskId)) return;
        var task = _opt.Tasks.Get(taskId);
        if (task is null || task.Status != TaskStatuses.Active) return;
        var violation = TaskCheckpointManager.ScopeViolation(task, command);
        if (violation is null) return;
        try
        {
            _opt.Tasks.Checkpoint(taskId, null, null, null,
                "fresh login + approval chahiye: " + violation, null, null,
                null, null, null, null, null);
            _opt.Tasks.Pause(taskId, "awaiting_fresh_login_approval");
        }
        catch { /* pausing must not mask the refusal */ }
    }

    private void SafeCheckpoint(string taskId, int stepIndex, string action)
    {
        try
        {
            _opt.Tasks.Checkpoint(taskId, stepIndex, action,
                null, null, null, null, null, null, null, null, null);
        }
        catch { /* checkpoint bookkeeping must not mask the real result */ }
    }

    /// <summary>Command mein diya channel (channel / channelName /
    /// channelId — jo bhi aye).</summary>
    private static string? ChannelParam(JsonElement p)
    {
        foreach (var key in new[] { "channel", "channelName",
                     "channelId" })
        {
            var value = OptString(p, key);
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        }
        return null;
    }

    /// <summary>
    /// Kaam ka channel pakka karo (v0.7.2): task bound ho to usi
    /// task ka channel lazmi hai (param doosra channel de to
    /// mismatch rok); warna param ka naam/id; warna app mein
    /// chuna active channel; kuch na ho to channel_required rok.
    /// </summary>
    private ChannelRecord ResolveChannel(JsonElement p, string kaam,
        bool warnIfDifferentFromActive = false)
    {
        var taskId = OptString(p, "taskId");
        var task = string.IsNullOrWhiteSpace(taskId)
            ? null : _opt.Tasks.Get(taskId);
        var param = ChannelParam(p);
        if (task is not null && task.ChannelId.Length > 0)
        {
            var taskChannel = _opt.Connectors.GetChannel(task.ChannelId)
                ?? throw new AgentException(ErrorCodes.ChannelRequired,
                    "Is kaam ka channel \"" + task.ChannelName +
                    "\" ab nahi mila (delete ho gaya?). Connectors " +
                    "page par channel dobara banayen/chunein — " +
                    "doosre channel se kuch nahi liya jayega.");
            if (param is not null)
            {
                var paramChannel = _opt.Connectors.RequireChannel(
                    param, kaam);
                if (!string.Equals(paramChannel.ChannelId,
                        taskChannel.ChannelId,
                        StringComparison.OrdinalIgnoreCase))
                    throw new AgentException(
                        ErrorCodes.ChannelMismatch,
                        "Rok diya: yeh kaam channel \"" +
                        taskChannel.Name + "\" ke liye hai, lekin " +
                        "\"" + paramChannel.Name + "\" diya gaya. " +
                        "Doosre channel se kuch nahi liya jayega.");
            }
            return taskChannel;
        }
        var resolved = _opt.Connectors.RequireChannel(param, kaam);
        // v0.7.3 warning: kaam shuru honay wala hai aur kaam ka
        // channel app mein chune channel se alag hai to pehle
        // saaf warning — tasdeeq (confirmChannel) ke baghair
        // galat channel par kaam shuru nahi hoga.
        if (warnIfDifferentFromActive && param is not null &&
            !(OptBool(p, "confirmChannel") ?? false))
        {
            var active = _opt.Connectors.ActiveChannel();
            if (active is not null && !string.Equals(
                    active.ChannelId, resolved.ChannelId,
                    StringComparison.OrdinalIgnoreCase))
                throw ChannelRules.ConfirmRequired(
                    active.Name, resolved.Name);
        }
        return resolved;
    }

    private object ChannelPayload(ChannelRecord c)
    {
        // v0.7.3 khulasa: avatar + counts + aakhri kaam.
        var s = ChannelSummaries.Build(
            new[] { c }, _opt.Connectors.List(), _opt.Tasks.List(),
            _opt.Connectors.ActiveChannelId).Single();
        return new
        {
            channelId = c.ChannelId,
            name = c.Name,
            active = s.Active,
            avatarInitial = s.AvatarInitial,
            avatarColorHex = s.AvatarColorHex,
            connectorsConnected = s.ConnectorsConnected,
            connectorsTotal = s.ConnectorsTotal,
            videoCount = s.VideoCount,
            completedVideoCount = s.CompletedVideoCount,
            lastWorkAtUtc = s.LastWorkAtUtc,
            lastWorkLabel = s.LastWorkLabel,
            countsLine = s.CountsLine,
            voicePlatform = c.VoicePlatform,
            voiceName = c.VoiceName,
            channelFolderName = s.FolderName,
            driveChannelFolderName = s.DriveFolderName,
            clipsFolderName = ChannelRules.ClipsFolderName(c.Name),
            createdAtUtc = c.CreatedAtUtc,
            updatedAtUtc = c.UpdatedAtUtc,
        };
    }

    private string ResolveWorkspaceId(JsonElement p)
    {
        var workspaceId = OptString(p, "workspaceId");
        return string.IsNullOrWhiteSpace(workspaceId)
            ? _opt.Workspaces.ActiveWorkspaceId
            : workspaceId.Trim();
    }

    private void ValidateOutputPaths(string workspaceId,
        IReadOnlyList<TaskPath>? paths, string? outputPath)
    {
        if (string.IsNullOrWhiteSpace(workspaceId)) return;
        var workspace = _opt.Workspaces.Get(workspaceId);
        if (workspace is null) return;
        var outputs = (paths ?? Array.Empty<TaskPath>())
            .Where(x => x.Kind == "output").Select(x => x.Path).ToList();
        if (!string.IsNullOrWhiteSpace(outputPath)) outputs.Add(outputPath);
        foreach (var output in outputs)
        {
            if (!_opt.Workspaces.IsPathInsideWorkspace(workspace, output))
                throw new AgentException(ErrorCodes.PolicyRefused,
                    "Output path workspace folder ke andar hona chahiye " +
                    "(isolation: ek workspace ka kaam doosre mein nahi jayega): " +
                    output);
        }
    }

    private void AppendWorkspaceActivity(TaskRecord task, string type, bool ok,
        string? errorCode, string origin)
    {
        if (string.IsNullOrWhiteSpace(task.WorkspaceId)) return;
        var workspace = _opt.Workspaces.Get(task.WorkspaceId);
        if (workspace is not null)
            _opt.Workspaces.AppendActivity(workspace, task.TaskId, type, ok,
                errorCode, origin);
    }

    private static object TaskSummary(TaskRecord t) => new
    {
        taskId = t.TaskId,
        workspaceId = t.WorkspaceId,
        channelId = t.ChannelId,
        channelName = t.ChannelName,
        uploadDate = t.UploadDate,
        title = t.Title,
        status = t.Status,
        currentStepIndex = t.CurrentStepIndex,
        stepCount = t.Steps.Count,
        doneSteps = t.Steps.Count(s => s.Status == StepStatuses.Done),
        pausedReason = t.PausedReason,
        pendingApproval = t.PendingApproval,
        updatedAtUtc = t.UpdatedAtUtc,
    };

    private static object TaskPayload(TaskRecord t) => new
    {
        taskId = t.TaskId,
        workspaceId = t.WorkspaceId,
        channelId = t.ChannelId,
        channelName = t.ChannelName,
        uploadDate = t.UploadDate,
        title = t.Title,
        goalSummary = t.GoalSummary,
        origin = t.Origin,
        status = t.Status,
        currentStepIndex = t.CurrentStepIndex,
        steps = t.Steps,
        paths = t.Paths,
        pendingApproval = t.PendingApproval,
        pausedReason = t.PausedReason,
        lastVerifiedStateSummary = t.LastVerifiedStateSummary,
        createdAtUtc = t.CreatedAtUtc,
        updatedAtUtc = t.UpdatedAtUtc,
        pausedAtUtc = t.PausedAtUtc,
        pausedAtPkt = t.PausedAtUtc is null ? null
            : PktTime.FormatSafe(t.PausedAtUtc),
        resumedAtUtc = t.ResumedAtUtc,
        approvedStepIndexes = t.ApprovedStepIndexes,
        approvedSensitive = t.ApprovedSensitive,
        approvedCostCredits = t.ApprovedCostCredits,
        spentCostCredits = t.SpentCostCredits,
        scopeNote = t.ScopeNote,
        completionReport = t.CompletionReport,
        reportQueued = t.ReportQueued,
    };

    private object WorkspacePayload(WorkspaceRecord w) => new
    {
        workspaceId = w.WorkspaceId,
        name = w.Name,
        contextSummary = w.ContextSummary,
        folderPath = _opt.Workspaces.FolderPath(w),
        allowedConnectorIds = w.AllowedConnectorIds,
        archived = w.Archived,
        active = string.Equals(_opt.Workspaces.ActiveWorkspaceId, w.WorkspaceId,
            StringComparison.OrdinalIgnoreCase),
        createdAtUtc = w.CreatedAtUtc,
        updatedAtUtc = w.UpdatedAtUtc,
    };

    /// <summary>Resume payload: exact checkpoint + mandatory state re-check.
    /// Completed steps are listed so Muse never repeats them; uncertain
    /// steps must be verified first. Current PC state is compared with the
    /// last verified summary and differences are surfaced.</summary>
    private static object ShellPayload(ShellChat c) => new
    {
        chatId = c.ChatId, name = c.Name, workspaceId = c.WorkspaceId,
        isMain = c.IsMain, archived = c.Archived,
        createdAtUtc = c.CreatedAtUtc, updatedAtUtc = c.UpdatedAtUtc,
    };
    private static object ShellPayload(ShellGoal g) => new
    {
        goalId = g.GoalId, title = g.Title, state = g.State,
        completedCount = g.CompletedCount, totalCount = g.TotalCount,
        progress = g.TotalCount > 0
            ? $"{g.CompletedCount}/{g.TotalCount}" : g.CompletedCount.ToString(),
        nextStep = g.NextStep, blockedOn = g.BlockedOn,
        updatedAtUtc = g.UpdatedAtUtc,
    };
    private static object ShellPayload(ShellSchedule s) => new
    {
        scheduleId = s.ScheduleId, title = s.Title, kind = s.Kind,
        timePkt = s.TimePkt, dayOfWeek = s.DayOfWeek,
        intervalMinutes = s.IntervalMinutes, nextRunUtc = s.NextRunUtc,
        nextRunPkt = PktTime.FormatSafe(s.NextRunUtc),
        commandType = s.CommandType, approvedScope = s.ApprovedScope,
        sensitive = s.Sensitive, cancelled = s.Cancelled,
        lastRunUtc = s.LastRunUtc, missedRuns = s.MissedRuns,
    };
    private static object ShellPayload(ShellApproval a) => new
    {
        approvalId = a.ApprovalId, action = a.Action, detail = a.Detail,
        sensitive = a.Sensitive, status = a.Status,
        createdAtUtc = a.CreatedAtUtc, expiresAtUtc = a.ExpiresAtUtc,
        decidedAtUtc = a.DecidedAtUtc,
    };

    private async Task<object> ResumePayloadAsync(TaskRecord task, CancellationToken ct)
    {
        var screen = _opt.Os.GetScreenSize();
        var windowTitles = new List<string>();
        try
        {
            var windows = await _opt.Os.WindowListAsync(ct).ConfigureAwait(false);
            windowTitles = windows.Select(w => w.Title)
                .Where(t => !string.IsNullOrWhiteSpace(t)).Take(20).ToList();
        }
        catch { /* state re-check continues without window list */ }
        var currentSummary =
            $"screen {screen.Width}x{screen.Height}; windows: " +
            (windowTitles.Count == 0 ? "(koi window maloom nahi)"
                : string.Join(" | ", windowTitles));
        var next = task.NextStep();
        return new
        {
            task = TaskPayload(task),
            resumeFromStepIndex = next?.Index ?? task.CurrentStepIndex,
            nextStep = next,
            completedStepIndexes = task.Steps
                .Where(s => s.Status == StepStatuses.Done).Select(s => s.Index).ToList(),
            uncertainStepIndexes = task.Steps
                .Where(s => s.Status == StepStatuses.Uncertain)
                .Select(s => s.Index).ToList(),
            requiresStateRecheck = true,
            recheckInstructions =
                "Pehle status.ping + screenshot se PC ki mojooda halat check karein. " +
                "Done steps dobara NA karein. Uncertain step pehle verify karein " +
                "(file/shell/power dobara blindly na chalayein), phir aage barhein.",
            lastVerifiedStateSummary = task.LastVerifiedStateSummary,
            currentStateSummary = currentSummary,
            stateMayHaveChanged =
                !string.Equals(task.LastVerifiedStateSummary, currentSummary,
                    StringComparison.OrdinalIgnoreCase),
            pendingApproval = task.PendingApproval,
        };
    }

    private static List<TaskStep> ParseSteps(JsonElement p)
    {
        var steps = new List<TaskStep>();
        var v = Prop(p, "steps");
        if (v is null) return steps;
        if (v.Value.ValueKind != JsonValueKind.Array)
            throw Invalid("steps must be an array");
        foreach (var item in v.Value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                steps.Add(new TaskStep { Title = item.GetString() ?? "" });
                continue;
            }
            if (item.ValueKind != JsonValueKind.Object)
                throw Invalid("steps entries must be strings or objects");
            steps.Add(new TaskStep
            {
                Title = OptString(item, "title") ?? "",
                Detail = OptString(item, "detail") ?? "",
                CommandType = OptString(item, "commandType") ?? "",
                Sensitive = OptBool(item, "sensitive") ?? false,
                Source = OptString(item, "source") ?? "",
                CostCredits = OptDouble(item, "costCredits") ?? 0,
                OutputPath = OptString(item, "outputPath") ?? "",
                PolicyChecklist = OptStringArray(item, "policyChecklist") ?? new(),
                ConnectorPurpose = OptString(item, "connectorPurpose") ?? "",
                ApprovalGate = OptString(item, "approvalGate") ?? "",
                GateApproved = OptBool(item, "gateApproved") ?? false,
            });
        }
        return steps;
    }

    private static List<TaskPath> ParsePaths(JsonElement p)
    {
        var paths = new List<TaskPath>();
        var v = Prop(p, "paths");
        if (v is null) return paths;
        if (v.Value.ValueKind != JsonValueKind.Array)
            throw Invalid("paths must be an array");
        foreach (var item in v.Value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                paths.Add(new TaskPath { Kind = "source", Path = item.GetString() ?? "" });
                continue;
            }
            if (item.ValueKind != JsonValueKind.Object)
                throw Invalid("paths entries must be strings or objects");
            paths.Add(new TaskPath
            {
                Kind = OptString(item, "kind") ?? "source",
                Path = OptString(item, "path") ?? "",
            });
        }
        return paths;
    }

    // ---- v0.6.4 speed: gui.batch ----
    // Ek command mein kai GUI actions tartib se, ek hi reply. Har
    // action se pehle STOP + policy + custom mana/ijazat + category
    // Ijazat + comment policy + voice/sensitive check dobara hota
    // hai — batch koi gate bypass nahi karta. Ek action rukay to
    // baqi nahi chalte; reply mein completed/total + wajah + har
    // action ka result (screenshot samet) ek saath ata hai.
    public const int GuiBatchMaxActions = 50;
    public const int GuiBatchMaxWaitMs = 30000;

    private static readonly Dictionary<string, string> GuiActionTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["click"] = CommandTypes.MouseClick,
            ["mouse.click"] = CommandTypes.MouseClick,
            ["move"] = CommandTypes.MouseMove,
            ["mouse.move"] = CommandTypes.MouseMove,
            ["drag"] = CommandTypes.MouseDrag,
            ["mouse.drag"] = CommandTypes.MouseDrag,
            ["scroll"] = CommandTypes.MouseScroll,
            ["mouse.scroll"] = CommandTypes.MouseScroll,
            ["type"] = CommandTypes.KeyboardType,
            ["keyboard.type"] = CommandTypes.KeyboardType,
            ["key"] = CommandTypes.KeyboardKey,
            ["keyboard.key"] = CommandTypes.KeyboardKey,
            ["hotkey"] = CommandTypes.KeyboardHotkey,
            ["keyboard.hotkey"] = CommandTypes.KeyboardHotkey,
            ["screenshot"] = CommandTypes.Screenshot,
            ["screen.screenshot"] = CommandTypes.Screenshot,
            ["wait"] = "wait",
            // v0.11.0 element actions purane batch mein bhi.
            ["find"] = CommandTypes.UiFind,
            ["clickElement"] = CommandTypes.UiClick,
            ["typeElement"] = CommandTypes.UiType,
            ["select"] = CommandTypes.UiSelect,
            ["toggle"] = CommandTypes.UiToggle,
            ["waitFor"] = CommandTypes.UiWait,
            ["digest"] = CommandTypes.UiDigest,
        };

    private static string el0Label(JsonElement el)
    {
        var name = el.ValueKind == JsonValueKind.Object
            ? SafeOptString(el, "action") ??
              SafeOptString(el, "type") : null;
        return name?.Trim().ToLowerInvariant() switch
        {
            "click" or "mouse.click" => "click",
            "move" or "mouse.move" => "mouse move",
            "drag" or "mouse.drag" => "drag",
            "scroll" or "mouse.scroll" => "scroll",
            "type" or "keyboard.type" => "likhna",
            "key" or "keyboard.key" => "key dabana",
            "hotkey" or "keyboard.hotkey" => "shortcut",
            "screenshot" or "screen.screenshot" =>
                "screen ki tasveer",
            "wait" => "intezar",
            _ => "screen kaam",
        };
    }

    private async Task<object> ExecuteGuiBatchAsync(CommandObj cmd,
        int timeoutMs, CancellationToken ct)
    {
        var p = cmd.Params;
        var actionsEl = Prop(p, "actions") ??
            throw Invalid("gui.batch needs params.actions array");
        if (actionsEl.ValueKind != JsonValueKind.Array)
            throw Invalid("actions must be an array");
        var actions = actionsEl.EnumerateArray().ToList();
        if (actions.Count is 0 or > GuiBatchMaxActions)
            throw Invalid(
                $"actions must have 1-{GuiBatchMaxActions} entries");

        var results = new List<object>();
        int totalWaitMs = 0;
        string? boundTaskTitle = OptString(p, "taskId") is { } tid
            ? _opt.Tasks.Get(tid)?.Title : null;

        // v0.9.6 har kaam complete: batch beech mein rukay to
        // outer result bhi FAIL ho (pehle ok=true ke andar
        // data.ok=false tha, aadha kaam kamyab lagta tha).
        // completed/total + results phir bhi milte hain taake
        // wahi se aage kaam ho, dobara shuru na karna pare.
        object Partial(int failedIndex, string code, string message) =>
            throw new AgentException(code, message)
            {
                ResultData = new
                {
                    ok = false,
                    completed = results.Count,
                    total = actions.Count,
                    failedIndex,
                    error = new { code, message },
                    results,
                },
            };

        for (int i = 0; i < actions.Count; i++)
        {
            // v0.10.2 patti: abhi konsa action + gintee i/total.
            try
            {
                var actionLabel = el0Label(actions[i]);
                _opt.WorkStatus.UpdateStep(cmd.Id,
                    $"Action {i + 1}/{actions.Count}: {actionLabel}",
                    i, actions.Count);
            }
            catch { }
            var el = actions[i];
            if (el.ValueKind != JsonValueKind.Object)
                return Partial(i, ErrorCodes.InvalidCommand,
                    $"actions[{i}] must be an object");
            var name = OptString(el, "action") ?? OptString(el, "type");
            // v0.14.2: click ke saath element ka naam/expect diya
            // ho to woh element-first click hai, coordinate
            // click nahi. Pehle naam ignore ho kar x/y par andha
            // click chal jata tha — Chrome samne ho to Settings
            // ki jagah Chrome mein ghalat cheez dab jati thi.
            bool namedClick = name is not null &&
                (name.Trim().Equals("click",
                     StringComparison.OrdinalIgnoreCase) ||
                 name.Trim().Equals("mouse.click",
                     StringComparison.OrdinalIgnoreCase)) &&
                (OptString(el, "name") is not null ||
                 OptString(el, "nameContains") is not null ||
                 OptString(el, "automationId") is not null ||
                 OptString(el, "expectName") is not null);
            if (namedClick) name = "clickElement";
            if (name is null ||
                !GuiActionTypes.TryGetValue(name.Trim(), out var actionType))
                return Partial(i, ErrorCodes.InvalidCommand,
                    $"actions[{i}] action maloom nahi: {name ?? "(khali)"}. " +
                    "click/move/drag/scroll/type/key/hotkey/wait/" +
                    "screenshot mein se ek dein.");

            // STOP har action se pehle: beech mein STOP dabay to
            // baqi actions nahi chalte.
            if (_opt.Stop.IsStopped)
            {
                _opt.Tasks.PauseActive("emergency_stop");
                if (!_wasStopped) _opt.Session.Revoke();
                _wasStopped = true;
                return Partial(i, ErrorCodes.Stopped,
                    "Agent STOP mode mein hai. PC par app se dobara ON " +
                    "karein. (Emergency stop is active.)");
            }

            if (actionType == "wait")
            {
                int ms = Math.Clamp(OptInt(el, "ms") ??
                    OptInt(el, "waitMs") ?? 0, 0, 10000);
                totalWaitMs += ms;
                if (totalWaitMs > GuiBatchMaxWaitMs)
                    return Partial(i, ErrorCodes.InvalidCommand,
                        $"batch ka kul wait {GuiBatchMaxWaitMs} ms se zyada hai");
                if (ms > 0) await Task.Delay(ms, ct).ConfigureAwait(false);
                results.Add(new { index = i, action = name, ok = true,
                    data = new { waitedMs = ms } });
                try
                {
                    _opt.WorkStatus.Progress(cmd.Id, i + 1,
                        actions.Count);
                }
                catch { }
                continue;
            }

            // Synthetic command: action ke params + batch-level
            // task/purpose/category/replyText (action wala jeetay).
            var merged = new Dictionary<string, JsonElement>();
            foreach (var key in new[] { "task", "purpose", "taskKind",
                         "permissionCategory", "replyText",
                         "commentReply", "taskId" })
                if (Prop(p, key) is { } batchVal)
                    merged[key] = batchVal.Clone();
            foreach (var prop in el.EnumerateObject())
                if (prop.Name is not ("action" or "type"))
                    merged[prop.Name] = prop.Value.Clone();
            // Screenshot batch mein default fast (960/q55), jab tak
            // action khud maxWidth/quality/full na de.
            if (actionType == CommandTypes.Screenshot &&
                !merged.ContainsKey("fast") &&
                !merged.ContainsKey("maxWidth") &&
                !merged.ContainsKey("full"))
                merged["fast"] = JsonDocument.Parse("true")
                    .RootElement.Clone();
            if (actionType == CommandTypes.UiClick &&
                !merged.ContainsKey("name") &&
                !merged.ContainsKey("nameContains") &&
                merged.TryGetValue("expectName", out var expectEl))
                merged["nameContains"] = expectEl.Clone();
            var actionParams = JsonSerializer.SerializeToElement(
                merged, JsonUtil.Options);
            var synthetic = new CommandObj
            {
                Id = cmd.Id + ":" + i,
                Type = actionType,
                Params = actionParams,
                Approved = cmd.Approved,
                Origin = cmd.Origin,
                TimeoutMs = cmd.TimeoutMs,
            };

            // Har action par wahi gates jo akeli command par hain.
            var policy = PolicyGuard.Evaluate(synthetic);
            if (!policy.Allowed)
                return Partial(i, ErrorCodes.PolicyRefused,
                    policy.Message!);
            var settingsNow = _opt.Settings();
            var texts = PolicyGuard.ExtractTextFields(actionParams)
                .Append(boundTaskTitle ?? "").ToList();
            foreach (var text in texts)
            {
                var forbiddenHit = settingsNow.MatchCustomForbidden(text);
                if (forbiddenHit is not null)
                    return Partial(i, ErrorCodes.PolicyRefused,
                        $"Yeh kaam aap ne khud mana kiya hua hai: " +
                        $"\"{forbiddenHit.Label}\". Ijazat page se badal " +
                        "sakte hain.");
                var customHit = settingsNow.MatchCustomPermission(text);
                if (customHit is not null && !customHit.Enabled)
                    return Partial(i, ErrorCodes.PermissionOff,
                        $"Yeh kaam abhi band hai: \"{customHit.Label}\" " +
                        "ki ijazat Ijazat page par OFF hai.");
            }
            string? commentReplyText = null;
            var categoryId = PermissionClassifier.CategoryFor(
                synthetic, boundTaskTitle);
            if (categoryId is not null)
            {
                var category = PermissionCatalog.Find(categoryId)!;
                if (!settingsNow.IsPermissionEnabled(categoryId))
                    return Partial(i, ErrorCodes.PermissionOff,
                        PermissionClassifier.RefusalMessage(category));
                if (categoryId == PermissionCatalog.CommentReply)
                {
                    commentReplyText =
                        OptString(actionParams, "replyText") ??
                        OptString(actionParams, "commentReply") ??
                        (actionType == CommandTypes.KeyboardType
                            ? OptString(actionParams, "text") : null);
                    if (!string.IsNullOrWhiteSpace(commentReplyText))
                    {
                        var decision =
                            _opt.CommentGuard.Check(commentReplyText);
                        if (!decision.Allowed)
                            return Partial(i, ErrorCodes.PolicyRefused,
                                decision.Message!);
                    }
                }
            }
            if (CommandOrigins.Parse(cmd.Origin) == CommandOrigin.Voice)
            {
                var voiceCategory =
                    OriginGate.VoiceRefusalCategory(synthetic);
                if (voiceCategory is not null)
                    return Partial(i, ErrorCodes.VoiceRefused,
                        OriginGate.VoiceRefusalMessage(voiceCategory));
            }
            // Remote Help: host beech mein band kar de to baqi
            // actions nahi chalte (har action se pehle dobara check).
            if (CommandOrigins.Parse(cmd.Origin) ==
                    CommandOrigin.RemoteHelp &&
                (_opt.RemoteHelp is null ||
                 !_opt.RemoteHelp.Session.CanAcceptCommands))
                return Partial(i, ErrorCodes.RemoteHelpNotActive,
                    "Remote Help session band ho gaya hai, baqi " +
                    "actions nahi chale.");
            if (CommandOrigins.Parse(cmd.Origin) ==
                    CommandOrigin.RemoteHelp &&
                RemoteHelpPolicy.IsForbidden(synthetic,
                    out var helpCategory, out var helpMessage))
                return Partial(i, ErrorCodes.PolicyRefused,
                    helpMessage + " (" + helpCategory + ")");
            if (SensitiveGate.IsSensitive(synthetic, out var sensReason))
                return Partial(i, ErrorCodes.ApprovalRequired,
                    "Yeh sensitive kaam hai (" + sensReason +
                    "), batch mein nahi hota; alag command + approval " +
                    "chahiye.");

            object? data;
            try
            {
                data = await ExecuteAsync(synthetic, timeoutMs, ct)
                    .ConfigureAwait(false);
            }
            catch (AgentException ex)
            {
                return Partial(i, ex.Code, ex.Message);
            }
            catch (OperationCanceledException)
            {
                return Partial(i, ErrorCodes.Timeout,
                    $"action {i + 1} ({name}) waqt par mukammal " +
                    "nahi hua; GUI atak sakta hai, step uncertain hai");
            }
            catch (Exception ex)
            {
                // v0.9.7: koi bhi masla ho, aadha batch report
                // ke saath rukay — khamoshi/poora fail nahi.
                return Partial(i, ErrorCodes.OsError,
                    $"action {i + 1} ({name}) par masla: " +
                    ex.Message);
            }
            if (!string.IsNullOrWhiteSpace(commentReplyText))
                _opt.CommentGuard.Record(commentReplyText);
            results.Add(new { index = i, action = name, ok = true, data });
            try
            {
                _opt.WorkStatus.Progress(cmd.Id, i + 1,
                    actions.Count);
            }
            catch { }
        }
        return new
        {
            ok = true,
            completed = results.Count,
            total = actions.Count,
            results,
        };
    }

    // ---- param helpers (validation) ----

    private static AgentException Invalid(string msg) =>
        new(ErrorCodes.InvalidCommand, msg);

    private static JsonElement? Prop(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) &&
        v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? v : null;

    private static string ReqString(JsonElement p, string name, bool allowEmpty = false)
    {
        var v = Prop(p, name) ?? throw Invalid($"Missing param: {name}");
        if (v.ValueKind != JsonValueKind.String) throw Invalid($"Param {name} must be a string");
        var s = v.GetString() ?? "";
        if (!allowEmpty && string.IsNullOrWhiteSpace(s)) throw Invalid($"Param {name} must not be empty");
        return s;
    }

    private static string? OptString(JsonElement p, string name)
    {
        var v = Prop(p, name);
        if (v is null) return null;
        if (v.Value.ValueKind != JsonValueKind.String) throw Invalid($"Param {name} must be a string");
        return v.Value.GetString();
    }

    private static int ReqInt(JsonElement p, string name)
    {
        var v = Prop(p, name) ?? throw Invalid($"Missing param: {name}");
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n))
            throw Invalid($"Param {name} must be an integer");
        return n;
    }

    private static int? OptInt(JsonElement p, string name)
    {
        var v = Prop(p, name);
        if (v is null) return null;
        if (v.Value.ValueKind != JsonValueKind.Number || !v.Value.TryGetInt32(out var n))
            throw Invalid($"Param {name} must be an integer");
        return n;
    }

    private static long? OptLong(JsonElement p, string name)
    {
        var v = Prop(p, name);
        if (v is null) return null;
        if (v.Value.ValueKind != JsonValueKind.Number || !v.Value.TryGetInt64(out var n))
            throw Invalid($"Param {name} must be an integer");
        return n;
    }

    private static bool? OptBool(JsonElement p, string name)
    {
        var v = Prop(p, name);
        if (v is null) return null;
        if (v.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw Invalid($"Param {name} must be a boolean");
        return v.Value.GetBoolean();
    }

    private static double? OptDouble(JsonElement p, string name)
    {
        var v = Prop(p, name);
        if (v is null) return null;
        if (v.Value.ValueKind != JsonValueKind.Number || !v.Value.TryGetDouble(out var n))
            throw Invalid($"Param {name} must be a number");
        return n;
    }

    private static List<string>? OptStringArray(JsonElement p, string name)
    {
        var v = Prop(p, name);
        if (v is null) return null;
        if (v.Value.ValueKind != JsonValueKind.Array)
            throw Invalid($"Param {name} must be an array");
        var list = new List<string>();
        foreach (var item in v.Value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw Invalid($"Param {name} must contain only strings");
            list.Add(item.GetString() ?? "");
        }
        return list;
    }

    private static List<string> ReqStringArray(JsonElement p, string name)
    {
        var v = Prop(p, name) ?? throw Invalid($"Missing param: {name}");
        if (v.ValueKind != JsonValueKind.Array) throw Invalid($"Param {name} must be an array");
        var list = new List<string>();
        foreach (var item in v.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw Invalid($"Param {name} must contain only strings");
            list.Add(item.GetString() ?? "");
        }
        return list;
    }
}

/// <summary>
/// Envelope-level handling shared by relay + loopback transports:
/// size cap, replay check, MAC/decrypt, dispatch, encrypt result.
/// Returns null result-envelope + error code when the envelope itself is
/// unacceptable (tamper/replay/stale/wrong device) — nothing is executed.
/// </summary>
public sealed class EnvelopeProcessor
{
    private readonly CommandDispatcher _dispatcher;
    private readonly ReplayCache _replay;
    private readonly Func<byte[]?> _sharedSecret;
    private readonly string _deviceId;
    // v0.10.0: serial lane sirf asal kaam ke liye; status/care/
    // permission fast lane mein lambi GUI command ke peeche nahi
    // rukte. Duplicate delivery (relay redeliver / reconnect)
    // par wahi cached result wapas, kaam dobara kabhi nahi.
    private readonly SemaphoreSlim _serialLane = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<
        string, Task<(string?, string?)>> _inFlight = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<
        string, (string Json, DateTimeOffset At)> _doneResults = new();

    public EnvelopeProcessor(CommandDispatcher dispatcher, Func<byte[]?> sharedSecret,
        string deviceId, ReplayCache? replay = null)
    {
        _dispatcher = dispatcher;
        _sharedSecret = sharedSecret;
        _deviceId = deviceId;
        _replay = replay ?? new ReplayCache();
    }

    public async Task<(string? ResultEnvelopeJson, string? ErrorCode)> HandleAsync(
        string envelopeJson, CancellationToken ct = default)
    {
        var secret = _sharedSecret();
        if (secret is null) return (null, "not_paired");
        Envelope env;
        try { env = EnvelopeCrypto.Deserialize(envelopeJson); }
        catch (AgentException ex) { return (null, ex.Code); }
        catch { return (null, ErrorCodes.InvalidCommand); }

        if (env.Kind != "command") return (null, ErrorCodes.InvalidCommand);
        if (!string.Equals(env.DeviceId, _deviceId, StringComparison.OrdinalIgnoreCase))
            return (null, "wrong_device");

        string plaintext;
        try { plaintext = EnvelopeCrypto.Decrypt(env, secret); }
        catch { return (null, "decrypt_failed"); }
        // Duplicate delivery: wahi result wapas (kaam dobara
        // nahi, command gum nahi). Sirf authenticated envelope
        // yahan tak pohanchta hai, is liye mehfooz hai.
        if (_doneResults.TryGetValue(env.Id, out var done))
            return (done.Json, null);
        if (_inFlight.TryGetValue(env.Id, out var running))
            return await running.ConfigureAwait(false);
        // Replay sirf MAC/decrypt ke BAAD: unauthenticated metadata
        // asal envelope ki Id poison nahi kar sakta.
        var replayError = _replay.TryAccept(env.Id, env.Ts);
        if (replayError is not null) return (null, replayError);

        CommandObj? command;
        try
        {
            command = JsonSerializer.Deserialize<CommandObj>(plaintext, JsonUtil.Options);
        }
        catch { return (null, ErrorCodes.InvalidCommand); }
        if (command is null) return (null, ErrorCodes.InvalidCommand);
        if (!string.Equals(command.Id, env.Id, StringComparison.OrdinalIgnoreCase))
            return (null, ErrorCodes.InvalidCommand);
        // Origin must match between envelope metadata and encrypted command;
        // both are MAC/AAD-authenticated, so a mismatch means tampering.
        // Remote envelopes may never claim "local" origin.
        var envelopeOrigin = CommandOrigins.Parse(env.Origin);
        if (envelopeOrigin == CommandOrigin.Local ||
            envelopeOrigin != CommandOrigins.Parse(command.Origin))
            return (null, "origin_mismatch");

        var work = RunOnceAsync(command, env, secret,
            envelopeOrigin, ct);
        _inFlight[env.Id] = work;
        try { return await work.ConfigureAwait(false); }
        finally { _inFlight.TryRemove(env.Id, out _); }
    }

    private async Task<(string?, string?)> RunOnceAsync(
        CommandObj command, Envelope env, byte[] secret,
        CommandOrigin envelopeOrigin, CancellationToken ct)
    {
        bool fast = RelayReconnect.IsFastLane(command.Type);
        if (!fast) await _serialLane.WaitAsync(ct)
            .ConfigureAwait(false);
        try
        {
            var result = await _dispatcher
                .DispatchAsync(command, ct).ConfigureAwait(false);
            var resultJson = JsonSerializer.Serialize(
                result, JsonUtil.Options);
            var resultEnv = EnvelopeCrypto.Encrypt("result",
                env.Id, _deviceId, resultJson, secret,
                origin: CommandOrigins.Name(envelopeOrigin));
            var serialized = EnvelopeCrypto.Serialize(resultEnv);
            _doneResults[env.Id] =
                (serialized, DateTimeOffset.UtcNow);
            var cutoff = DateTimeOffset.UtcNow -
                TimeSpan.FromMinutes(10);
            foreach (var kv in _doneResults)
                if (kv.Value.At < cutoff)
                    _doneResults.TryRemove(kv.Key, out _);
            return (serialized, null);
        }
        finally
        {
            if (!fast) _serialLane.Release();
        }
    }
}
