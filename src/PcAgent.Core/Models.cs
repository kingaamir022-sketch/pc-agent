using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>Shared JSON settings. Wire names are camelCase per PROTOCOL.md.</summary>
public static class JsonUtil
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static JsonNode? ToNode(object? value) =>
        value is null ? null : JsonSerializer.SerializeToNode(value, value.GetType(), Options);
}

/// <summary>Encrypted envelope (PROTOCOL.md section 2).</summary>
public sealed class Envelope
{
    [JsonPropertyName("v")] public int V { get; set; } = 1;
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = "";
    /// <summary>"chat" | "voice" (authenticated in MAC+AAD; cannot be flipped
    /// by relay/device). Missing/unknown is treated as voice (restrictive).</summary>
    [JsonPropertyName("origin")] public string Origin { get; set; } = "";
    [JsonPropertyName("ts")] public long Ts { get; set; }
    [JsonPropertyName("nonce")] public string Nonce { get; set; } = "";
    [JsonPropertyName("ciphertext")] public string Ciphertext { get; set; } = "";
    [JsonPropertyName("mac")] public string Mac { get; set; } = "";
}

/// <summary>Plaintext command object inside an envelope (PROTOCOL.md section 3).</summary>
public sealed class CommandObj
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("params")] public JsonElement Params { get; set; }
    [JsonPropertyName("approved")] public bool Approved { get; set; }
    /// <summary>"chat" | "voice" | "local" (local = app UI only, never remote).</summary>
    [JsonPropertyName("origin")] public string Origin { get; set; } = "";
    [JsonPropertyName("timeoutMs")] public int TimeoutMs { get; set; } = 30000;

    public static CommandObj Create(string type, object? @params = null, bool approved = false, int timeoutMs = 30000, string? id = null, string origin = "chat") => new()
    {
        Id = id ?? Guid.NewGuid().ToString(),
        Type = type,
        Params = @params is null
            ? JsonDocument.Parse("{}").RootElement.Clone()
            : JsonSerializer.SerializeToElement(@params, @params.GetType(), JsonUtil.Options),
        Approved = approved,
        Origin = origin,
        TimeoutMs = timeoutMs,
    };
}

public sealed class ErrorObj
{
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

/// <summary>Plaintext result object inside an envelope.</summary>
public sealed class ResultObj
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("data")] public JsonNode? Data { get; set; }
    [JsonPropertyName("error")] public ErrorObj? Error { get; set; }
    [JsonPropertyName("durationMs")] public long DurationMs { get; set; }
    /// <summary>v0.9.7: failure par rukna-report (wajah/kahan/
    /// ho gaya/baqi/agla step). Kamyabi par null.</summary>
    [JsonPropertyName("report")] public JsonNode? Report { get; set; }

    public static ResultObj Success(string id, object? data, long durationMs = 0) => new()
    { Id = id, Ok = true, Data = JsonUtil.ToNode(data), Error = null, DurationMs = durationMs };

    public static ResultObj Failure(string id, string code, string message, long durationMs = 0) => new()
    {
        Id = id, Ok = false, Data = null,
        Error = new ErrorObj { Code = code, Message = message },
        DurationMs = durationMs,
    };

    /// <summary>Failure ke saath aadha kaam ka data bhi (v0.9.6:
    /// gui.batch beech mein rukay to completed/total + har
    /// action ka result mile, lekin outer ok FALSE ho — aadha
    /// kaam mukammal kabhi na lage).</summary>
    public static ResultObj FailureWithData(string id, string code,
        string message, object? data) => new()
    {
        Id = id, Ok = false, Data = JsonUtil.ToNode(data),
        Error = new ErrorObj { Code = code, Message = message },
    };
}

/// <summary>Error codes from PROTOCOL.md section 3.</summary>
public static class ErrorCodes
{
    public const string InvalidCommand = "invalid_command";
    public const string UnknownType = "unknown_type";
    public const string ApprovalRequired = "approval_required";
    public const string PolicyRefused = "policy_refused";
    public const string Stopped = "stopped";
    public const string RateLimited = "rate_limited";
    public const string Timeout = "timeout";
    public const string OsError = "os_error";
    public const string NotFound = "not_found";
    public const string TooLarge = "too_large";
    public const string Internal = "internal";
    public const string VoiceRefused = "voice_refused";
    public const string LoginRequired = "login_required";
    public const string LoginFreshRequired = "login_fresh_required";
    public const string LocalOnly = "local_only";
    public const string HealthCritical = "health_critical";
    /// <summary>Permission center: category Ijazat page par OFF hai.</summary>
    public const string PermissionOff = "permission_off";
    /// <summary>Channel-wise connectors (v0.7.2): kaam se pehle
    /// channel chunna lazmi hai.</summary>
    public const string ChannelRequired = "channel_required";
    /// <summary>Doosre channel ka connector lene ki koshish = rok.</summary>
    public const string ChannelMismatch = "channel_mismatch";
    /// <summary>v0.7.3: kaam wala channel app mein chune channel
    /// se alag hai — pehle saaf warning, tasdeeq ke baad kaam.</summary>
    public const string ChannelConfirmRequired =
        "channel_confirm_required";
    /// <summary>Remote Help: ijazat wala active session nahi hai
    /// (code/join ijazat nahi; consent screen par host ka
    /// "Ijazat do" lazmi hai).</summary>
    public const string RemoteHelpNotActive = "remote_help_not_active";
}

/// <summary>Exception carrying a protocol error code; dispatcher turns it into a result.</summary>
public sealed class AgentException : Exception
{
    public string Code { get; }
    /// <summary>Aadha kaam ka data (masalan gui.batch partial).</summary>
    public object? ResultData { get; init; }
    public AgentException(string code, string message) : base(message) => Code = code;
}

/// <summary>All v1 command types (PROTOCOL.md section 3).</summary>
public static class CommandTypes
{
    public const string StatusPing = "status.ping";
    public const string Screenshot = "screen.screenshot";
    public const string MouseMove = "mouse.move";
    public const string MouseClick = "mouse.click";
    public const string MouseDrag = "mouse.drag";
    public const string MouseScroll = "mouse.scroll";
    public const string KeyboardType = "keyboard.type";
    public const string KeyboardKey = "keyboard.key";
    public const string KeyboardHotkey = "keyboard.hotkey";
    /// <summary>v0.6.4 speed: kai GUI actions ek hi command mein
    /// (click/type/hotkey/wait/screenshot), ek hi reply.</summary>
    public const string GuiBatch = "gui.batch";
    // v0.11.0 element-first operator: element naam/role/id se
    // kaam, coordinate aakhri fallback. ui.batch = local batch
    // runner (find/click/type/wait/assert ek command mein).
    public const string UiDigest = "ui.digest";
    public const string UiFind = "ui.find";
    public const string UiClick = "ui.click";
    public const string UiType = "ui.type";
    public const string UiSelect = "ui.select";
    public const string UiToggle = "ui.toggle";
    public const string UiWait = "ui.wait";
    public const string UiBatch = "ui.batch";
    /// <summary>v0.11.0 foran search: apps/files/settings/
    /// processes/windows/elements parallel, pehla natija jaldi.</summary>
    public const string PcSearch = "pc.search";
    /// <summary>v0.12.0 advance: hukum se plan, action nahi.</summary>
    public const string AgentPlan = "agent.plan";
    /// <summary>v0.13.0 GPU halat dekhna (remote ho sakta hai):
    /// device naam/VRAM/driver, mode, faisla, CapCut preference.</summary>
    public const string GpuStatus = "gpu.status";
    /// <summary>Local-only: CPU/GPU/Auto pasand sirf app se.</summary>
    public const string GpuSetMode = "gpu.setMode";
    /// <summary>Local-only: CapCut ko high-performance GPU
    /// preference sirf user ke app mein dabane par.</summary>
    public const string GpuApplyCapCut = "gpu.applyCapCut";
    public const string ClipboardGet = "clipboard.get";
    public const string ClipboardSet = "clipboard.set";
    public const string AppOpen = "app.open";
    public const string WindowList = "window.list";
    public const string WindowFocus = "window.focus";
    public const string ProcessList = "process.list";
    public const string ProcessKill = "process.kill";
    public const string ShellRun = "shell.run";
    public const string FileList = "file.list";
    public const string FileRead = "file.read";
    public const string FileWrite = "file.write";
    public const string FileCopy = "file.copy";
    public const string FileMove = "file.move";
    public const string FileMkdir = "file.mkdir";
    public const string FileDelete = "file.delete";
    public const string FileZip = "file.zip";
    public const string FileUnzip = "file.unzip";
    public const string FileSearch = "file.search";
    public const string SystemInfo = "system.info";
    public const string SystemStartup = "system.startup";
    public const string SystemServices = "system.services";
    public const string SystemEvents = "system.events";
    public const string PowerLock = "power.lock";
    public const string PowerSleep = "power.sleep";
    public const string PowerRestart = "power.restart";
    public const string PowerShutdown = "power.shutdown";
    public const string SecurityStatus = "security.status";
    public const string SecurityEvents = "security.events";
    public const string SecurityIpLookup = "security.ipLookup";
    public const string SecurityBlockIp = "security.blockIp";
    public const string SecurityEvidenceExport = "security.evidenceExport";
    public const string TaskCreate = "task.create";
    public const string TaskCheckpoint = "task.checkpoint";
    public const string TaskGet = "task.get";
    public const string TaskList = "task.list";
    public const string TaskPause = "task.pause";
    public const string TaskResume = "task.resume";
    public const string TaskComplete = "task.complete";
    public const string TaskCancel = "task.cancel";
    public const string WorkspaceCreate = "workspace.create";
    public const string WorkspaceList = "workspace.list";
    public const string WorkspaceSwitch = "workspace.switch";
    public const string WorkspaceArchive = "workspace.archive";
    public const string WorkspaceGet = "workspace.get";
    public const string ConnectorRegister = "connector.register";
    public const string ConnectorList = "connector.list";
    public const string ConnectorGet = "connector.get";
    public const string ConnectorRemove = "connector.remove";
    public const string ConnectorUse = "connector.use";
    // v0.6.7 connector catalog: halat dekhna remote, connect/test
    // tasdeeq sirf app se (login user khud browser mein karta hai).
    public const string ConnectorCatalog = "connector.catalog";
    /// <summary>Local-only: connect tasdeeq sirf app ke Connectors
    /// page se, login ke baad user khud dabata hai.</summary>
    public const string ConnectorConnect = "connector.connect";
    /// <summary>Local-only: disconnect halat bhi sirf app se.</summary>
    public const string ConnectorDisconnect = "connector.disconnect";
    public const string ConnectorTest = "connector.test";
    public const string ConnectorChoose = "connector.choose";
    // v0.7.2 channel-wise connectors: har channel ke apne
    // connectors, channel naam lazmi. Channel add/edit/delete
    // sirf app se (local-only); list remote ho sakti hai.
    public const string ChannelList = "channel.list";
    /// <summary>Local-only: channel banana sirf app se.</summary>
    public const string ChannelCreate = "channel.create";
    /// <summary>Local-only: channel naam badalna sirf app se.</summary>
    public const string ChannelRename = "channel.rename";
    /// <summary>Local-only: channel delete sirf app se.</summary>
    public const string ChannelDelete = "channel.delete";
    /// <summary>Local-only: active channel chunna sirf app se.</summary>
    public const string ChannelSelect = "channel.select";
    /// <summary>v0.7.3 calendar/schedule view (halat dekhna
    /// remote; voice par channel mana rehta hai).</summary>
    public const string ChannelCalendar = "channel.calendar";
    // v0.7.4 direct voice: AnyVoiceLab direct page plan
    // (channel lazmi) + voice.mp3 channel/tarikh folder mein
    // save/verify. Login agent kabhi nahi dalti.
    public const string VoiceDirectPlan = "voice.directPlan";
    public const string VoiceSave = "voice.save";
    public const string PipelineCreate = "pipeline.create";
    public const string HealthStatus = "health.status";
    public const string HealthAlertAck = "health.alertAck";
    /// <summary>Local-only: health settings change only in the app.</summary>
    public const string HealthSettings = "health.settings";
    public const string HealthRepairApprove = "health.repairApprove";
    // "Har cheez ka khyal" guardian (v0.4.0)
    public const string CareStatus = "care.status";
    public const string CareCheck = "care.check";
    public const string CareReport = "care.report";
    public const string CareFolderReport = "care.folderReport";
    /// <summary>Local-only: backup folders sirf user app mein chunta hai.</summary>
    public const string CareBackupConfigure = "care.backupConfigure";
    public const string CareBackupRun = "care.backupRun";
    // Permission center (v0.5.0): halat dekhna remote ho sakta hai,
    // badalna sirf app ke Ijazat page se (local-only).
    public const string PermissionStatus = "permission.status";
    /// <summary>Local-only: ijazat sirf app ke andar badalti hai.</summary>
    public const string PermissionSet = "permission.set";
    // Muse-like shell (chats/memory/goals/schedules/proactive/approvals)
    public const string ShellChatCreate = "shell.chatCreate";
    public const string ShellChatList = "shell.chatList";
    public const string ShellChatRename = "shell.chatRename";
    public const string ShellChatArchive = "shell.chatArchive";
    public const string ShellChatPost = "shell.chatPost";
    public const string ShellChatHistory = "shell.chatHistory";
    public const string ShellMemoryList = "shell.memoryList";
    public const string ShellMemorySet = "shell.memorySet"; // local-only
    public const string ShellGoalCreate = "shell.goalCreate";
    public const string ShellGoalList = "shell.goalList";
    public const string ShellGoalUpdate = "shell.goalUpdate";
    public const string ShellScheduleCreate = "shell.scheduleCreate";
    public const string ShellScheduleList = "shell.scheduleList";
    public const string ShellScheduleCancel = "shell.scheduleCancel";
    public const string ShellProactiveStatus = "shell.proactiveStatus";
    public const string ShellProactiveConfigure = "shell.proactiveConfigure"; // local-only
    public const string ShellApprovalCreate = "shell.approvalCreate";
    public const string ShellApprovalList = "shell.approvalList";
    public const string ShellApprovalApprove = "shell.approvalApprove";
    public const string ShellApprovalDeny = "shell.approvalDeny";
    public const string ShellProgress = "shell.progress";
    /// <summary>Remote Help session ki halat (host/controller dono
    /// taraf; code sirf host ki WaitingJoin halat mein ata hai).</summary>
    public const string RemoteHelpStatus = "remoteHelp.status";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        StatusPing, Screenshot, MouseMove, MouseClick, MouseDrag, MouseScroll,
        KeyboardType, KeyboardKey, KeyboardHotkey, GuiBatch,
        UiDigest, UiFind, UiClick, UiType, UiSelect, UiToggle,
        UiWait, UiBatch, PcSearch, AgentPlan,
        GpuStatus, GpuSetMode, GpuApplyCapCut,
        ClipboardGet, ClipboardSet,
        AppOpen, WindowList, WindowFocus, ProcessList, ProcessKill, ShellRun,
        FileList, FileRead, FileWrite, FileCopy, FileMove, FileMkdir, FileDelete,
        FileZip, FileUnzip, FileSearch, SystemInfo, SystemStartup, SystemServices,
        SystemEvents, PowerLock, PowerSleep, PowerRestart, PowerShutdown,
        SecurityStatus, SecurityEvents, SecurityIpLookup, SecurityBlockIp,
        SecurityEvidenceExport,
        TaskCreate, TaskCheckpoint, TaskGet, TaskList, TaskPause, TaskResume,
        TaskComplete, TaskCancel,
        WorkspaceCreate, WorkspaceList, WorkspaceSwitch, WorkspaceArchive,
        WorkspaceGet,
        ConnectorRegister, ConnectorList, ConnectorGet, ConnectorRemove,
        ConnectorUse, ConnectorCatalog, ConnectorConnect,
        ConnectorDisconnect, ConnectorTest, ConnectorChoose,
        ChannelList, ChannelCreate, ChannelRename, ChannelDelete,
        ChannelSelect, ChannelCalendar,
        VoiceDirectPlan, VoiceSave,
        PipelineCreate,
        HealthStatus, HealthAlertAck, HealthSettings, HealthRepairApprove,
        CareStatus, CareCheck, CareReport, CareFolderReport,
        CareBackupConfigure, CareBackupRun,
        PermissionStatus, PermissionSet,
        ShellChatCreate, ShellChatList, ShellChatRename, ShellChatArchive,
        ShellChatPost, ShellChatHistory, ShellMemoryList, ShellMemorySet,
        ShellGoalCreate, ShellGoalList, ShellGoalUpdate,
        ShellScheduleCreate, ShellScheduleList, ShellScheduleCancel,
        ShellProactiveStatus, ShellProactiveConfigure,
        ShellApprovalCreate, ShellApprovalList, ShellApprovalApprove,
        ShellApprovalDeny, ShellProgress,
        RemoteHelpStatus,
    };
}
