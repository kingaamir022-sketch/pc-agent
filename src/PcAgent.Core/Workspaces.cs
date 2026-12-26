using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>
/// Per-task workspaces + connector registry + video pipeline template
/// (user phase module, 2026-12-24).
///
/// Workspace isolation: each workspace has its own folder, context summary,
/// allowed connectors, task checkpoints (filtered by workspaceId) and
/// activity log file. Work from one workspace never leaks into another:
/// task lists are workspace-scoped and output paths recorded for a
/// workspace task must live inside that workspace's folder.
///
/// Connector registry stores ONLY: label, platform, masked account label,
/// login route, allowed tasks, cost/credit notes, policy flags and an
/// attestation flag. Passwords/API keys are NEVER stored here, in
/// plaintext, or accepted over chat/commands — API keys go through secure
/// entry on the PC, browser logins stay in the user's own Chrome profile.
/// </summary>
public sealed class WorkspaceRecord
{
    [JsonPropertyName("workspaceId")] public string WorkspaceId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("contextSummary")] public string ContextSummary { get; set; } = "";
    /// <summary>Folder (relative to the agent data dir) holding this
    /// workspace's files + activity log. Created on demand.</summary>
    [JsonPropertyName("folderName")] public string FolderName { get; set; } = "";
    [JsonPropertyName("allowedConnectorIds")] public List<string> AllowedConnectorIds { get; set; } = new();
    [JsonPropertyName("archived")] public bool Archived { get; set; }
    [JsonPropertyName("createdAtUtc")] public string CreatedAtUtc { get; set; } = "";
    [JsonPropertyName("updatedAtUtc")] public string UpdatedAtUtc { get; set; } = "";
}

public sealed class WorkspaceStoreDocument
{
    [JsonPropertyName("workspaces")] public List<WorkspaceRecord> Workspaces { get; set; } = new();
    [JsonPropertyName("activeWorkspaceId")] public string ActiveWorkspaceId { get; set; } = "";
}

public sealed class WorkspaceManager
{
    public const int MaxWorkspaces = 50;
    private readonly ProtectedJsonStore<WorkspaceStoreDocument> _store;
    private readonly string _dataDir;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string, string>? _logEvent;

    public WorkspaceManager(ProtectedJsonStore<WorkspaceStoreDocument> store,
        string dataDir, Func<DateTimeOffset>? clock = null,
        Action<string, string>? logEvent = null)
    {
        _store = store;
        _dataDir = dataDir;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _logEvent = logEvent;
    }

    private void Log(string evt, string detail)
    {
        try { _logEvent?.Invoke(evt, detail); } catch { /* never crash on log */ }
    }

    public string FolderPath(WorkspaceRecord workspace)
    {
        // Kharab FolderName root se bahir na jaye (audit traversal).
        var name = Path.GetFileName(
            (workspace.FolderName ?? "").Trim());
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
            name = "workspace-" + workspace.WorkspaceId;
        return Path.Combine(_dataDir, "workspaces", name);
    }

    public WorkspaceRecord Create(string name, string contextSummary)
    {
        var cleanName = CheckpointRedactor.Clean(name, 120);
        if (cleanName.Length == 0)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Workspace ka naam lazmi hai.");
        var now = _clock();
        var workspace = new WorkspaceRecord
        {
            WorkspaceId = Guid.NewGuid().ToString(),
            Name = cleanName,
            ContextSummary = CheckpointRedactor.Clean(contextSummary, 2000),
            FolderName = Slugify(cleanName) + "-" +
                         Guid.NewGuid().ToString("N")[..8],
            CreatedAtUtc = now.ToString("o"),
            UpdatedAtUtc = now.ToString("o"),
        };
        _store.Update(doc =>
        {
            if (doc.Workspaces.Count(w => !w.Archived) >= MaxWorkspaces)
                throw new AgentException(ErrorCodes.InvalidCommand,
                    "Workspace ki had poori ho gayi; purana archive karein.");
            doc.Workspaces.Add(workspace);
            if (string.IsNullOrEmpty(doc.ActiveWorkspaceId))
                doc.ActiveWorkspaceId = workspace.WorkspaceId;
        });
        Directory.CreateDirectory(FolderPath(workspace));
        Log("workspace_created", "Naya workspace ban gaya: " + workspace.Name);
        return workspace;
    }

    private static string Slugify(string name)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-")
            .Trim('-');
        if (slug.Length == 0) slug = "workspace";
        return slug.Length <= 40 ? slug : slug[..40].TrimEnd('-');
    }

    public List<WorkspaceRecord> List(bool includeArchived = false) =>
        _store.Load().Workspaces
            .Where(w => includeArchived || !w.Archived)
            .OrderBy(w => w.Name, DictionaryOrder.Comparer)
            .ToList();

    public WorkspaceRecord? Get(string workspaceId) =>
        _store.Load().Workspaces.FirstOrDefault(w =>
            string.Equals(w.WorkspaceId, workspaceId, StringComparison.OrdinalIgnoreCase));

    public string ActiveWorkspaceId => _store.Load().ActiveWorkspaceId;

    public WorkspaceRecord Switch(string workspaceId)
    {
        WorkspaceRecord? result = null;
        _store.Update(doc =>
        {
            var workspace = doc.Workspaces.FirstOrDefault(w =>
                string.Equals(w.WorkspaceId, workspaceId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Workspace nahi mila: " + workspaceId);
            if (workspace.Archived)
                throw new AgentException(ErrorCodes.InvalidCommand,
                    "Yeh workspace archive hai; pehle unarchive karein.");
            doc.ActiveWorkspaceId = workspace.WorkspaceId;
            workspace.UpdatedAtUtc = _clock().ToString("o");
            result = workspace;
        });
        Log("workspace_switched", "Active workspace: " + result!.Name);
        return result;
    }

    public WorkspaceRecord Archive(string workspaceId, bool archived = true)
    {
        WorkspaceRecord? result = null;
        _store.Update(doc =>
        {
            var workspace = doc.Workspaces.FirstOrDefault(w =>
                string.Equals(w.WorkspaceId, workspaceId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Workspace nahi mila: " + workspaceId);
            workspace.Archived = archived;
            workspace.UpdatedAtUtc = _clock().ToString("o");
            if (archived && doc.ActiveWorkspaceId == workspace.WorkspaceId)
                doc.ActiveWorkspaceId = doc.Workspaces
                    .FirstOrDefault(w => !w.Archived)?.WorkspaceId ?? "";
            result = workspace;
        });
        Log(archived ? "workspace_archived" : "workspace_unarchived",
            "Workspace: " + result!.Name);
        return result;
    }

    /// <summary>Allow/disallow a connector inside one workspace.</summary>
    public WorkspaceRecord SetConnectorAllowed(string workspaceId,
        string connectorId, bool allowed)
    {
        WorkspaceRecord? result = null;
        _store.Update(doc =>
        {
            var workspace = doc.Workspaces.FirstOrDefault(w =>
                string.Equals(w.WorkspaceId, workspaceId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Workspace nahi mila: " + workspaceId);
            if (allowed && !workspace.AllowedConnectorIds.Contains(connectorId))
                workspace.AllowedConnectorIds.Add(connectorId);
            if (!allowed)
                workspace.AllowedConnectorIds.RemoveAll(id =>
                    string.Equals(id, connectorId, StringComparison.OrdinalIgnoreCase));
            workspace.UpdatedAtUtc = _clock().ToString("o");
            result = workspace;
        });
        return result!;
    }

    /// <summary>True when an output path stays inside the workspace folder
    /// (isolation: one workspace's outputs never land in another's).</summary>
    public bool IsPathInsideWorkspace(WorkspaceRecord workspace, string path)
    {
        try
        {
            var root = Path.GetFullPath(FolderPath(workspace));
            var full = Path.GetFullPath(path);
            return full.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                   full.StartsWith(root + Path.DirectorySeparatorChar,
                       StringComparison.OrdinalIgnoreCase) ||
                   full.StartsWith(root + Path.AltDirectorySeparatorChar,
                       StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Per-workspace activity log (redacted shape, own file).</summary>
    public void AppendActivity(WorkspaceRecord workspace, string taskId,
        string commandType, bool ok, string? errorCode, string origin)
    {
        try
        {
            Directory.CreateDirectory(FolderPath(workspace));
            var log = new ActivityLog(
                Path.Combine(FolderPath(workspace), "activity.jsonl"));
            log.Append(taskId, commandType, ok, errorCode, 0, null, origin);
        }
        catch { /* logging must never crash a command */ }
    }
}

// ---------------------------------------------------------------------
// Connector registry
// ---------------------------------------------------------------------

public static class ConnectorPlatforms
{
    public const string Claude = "claude";
    public const string ChatGpt = "chatgpt";
    public const string ElevenLabs = "elevenlabs";
    public const string CapCut = "capcut";
    public const string YouTube = "youtube";
    public const string Facebook = "facebook";
    // v0.6.7 catalog (video poori karne wali platforms)
    public const string Canva = "canva";
    public const string Gemini = "gemini";
    public const string GoogleDrive = "google-drive";
    public const string Ideogram = "ideogram";
    public const string Leonardo = "leonardo";
    public const string Pexels = "pexels";
    public const string Pixabay = "pixabay";
    public const string Suno = "suno";
    public const string Udio = "udio";
    public const string ClipGenerator = "clip-generator";
    public const string Website = "website";
    public const string Api = "api";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Claude, ChatGpt, ElevenLabs, CapCut, YouTube, Facebook,
        Canva, Gemini, GoogleDrive, Ideogram, Leonardo, Pexels,
        Pixabay, Suno, Udio, ClipGenerator, Website, Api,
    };
}

public static class ConnectorLoginRoutes
{
    public const string BrowserProfile = "browser-profile";
    public const string ApiKeySecureEntry = "api-key-secure-entry";
    public const string OAuth = "oauth";
    public const string DesktopApp = "desktop-app";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        BrowserProfile, ApiKeySecureEntry, OAuth, DesktopApp,
    };
}

public sealed class ConnectorRecord
{
    [JsonPropertyName("connectorId")] public string ConnectorId { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("platform")] public string Platform { get; set; } = "";
    /// <summary>Masked account label only (e.g. aa***@example.com).</summary>
    [JsonPropertyName("accountLabelMasked")] public string AccountLabelMasked { get; set; } = "";
    [JsonPropertyName("loginRoute")] public string LoginRoute { get; set; } = "";
    [JsonPropertyName("allowedTasks")] public List<string> AllowedTasks { get; set; } = new();
    [JsonPropertyName("creditCostNotes")] public string CreditCostNotes { get; set; } = "";
    /// <summary>Zero-cost label: free | local | credits | paid.
    /// Paid/credits are OPTIONAL and approval-gated; free/local first.</summary>
    [JsonPropertyName("costTier")] public string CostTier { get; set; } = "free";
    [JsonPropertyName("freeAlternative")] public string FreeAlternative { get; set; } = "";
    [JsonPropertyName("policyFlags")] public List<string> PolicyFlags { get; set; } = new();
    /// <summary>User attests this is a legitimately-owned account used
    /// within the platform's terms (required for multiple accounts on
    /// one platform, e.g. paid ElevenLabs work accounts).</summary>
    [JsonPropertyName("policyAttestation")] public bool PolicyAttestation { get; set; }
    /// <summary>v0.6.7: user ne browser/app mein khud login karke
    /// connect tasdeeq ki hai. Login agent kabhi nahi karti; yahan
    /// sirf halat hai, koi password/key nahi.</summary>
    [JsonPropertyName("connected")] public bool Connected { get; set; }
    [JsonPropertyName("connectedAtUtc")] public string ConnectedAtUtc { get; set; } = "";
    [JsonPropertyName("lastTestedAtUtc")] public string LastTestedAtUtc { get; set; } = "";
    [JsonPropertyName("lastTestResult")] public string LastTestResult { get; set; } = "";
    [JsonPropertyName("createdAtUtc")] public string CreatedAtUtc { get; set; } = "";
    [JsonPropertyName("updatedAtUtc")] public string UpdatedAtUtc { get; set; } = "";
}

public sealed class ConnectorStoreDocument
{
    [JsonPropertyName("connectors")] public List<ConnectorRecord> Connectors { get; set; } = new();
}

/// <summary>
/// ElevenLabs (and general) account-policy guard. Checked 2026-12-24:
/// ElevenLabs prohibits multiple accounts to abuse free plans / evade
/// limits (one free account per user/IP; free plan is non-commercial).
/// Account rotation on quota exhaustion is refused; the lawful route is
/// one legitimate paid plan for commercial use. Multiple legitimately
/// owned paid/work accounts may be registered only with a policy
/// attestation, and are never auto-rotated.
/// </summary>
public static class ConnectorPolicyGuard
{
    private static readonly Regex[] RotationPatterns =
    {
        new(@"\b(rotate|rotation|switch|change|badal\w*|ghuma\w*)\b[^\n]{0,50}\b(account|gmail|email|login)\b[^\n]{0,60}\b(quota|limit|credit|free|khatam|exhaust|full)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(quota|limit|credit|free)\b[^\n]{0,40}\b(khatam|exhaust|full|over)\b[^\n]{0,60}\b(account|gmail|email|doosra|dusra|next)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(4|5|chaar|paanch|multiple|many|kai)\b[^\n]{0,30}\b(gmail|email|account)s?\b[^\n]{0,60}\b(free|voice|limit|quota|elevenlabs)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(evade|bypass|avoid)\b[^\n]{0,40}\b(limit|quota|free plan|restriction)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(auto[- ]?rotate|account rotation|limit evasion|quota evasion)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
    };

    public const string ElevenLabsRefusalMessage =
        "Yeh workflow mana hai: ElevenLabs par free plan/limit se bachne ke liye " +
        "kai Gmail/account banana ya quota khatam hone par account badalna un ki " +
        "policy ke khilaf hai (ek user ke liye ek free account, free plan " +
        "commercial kaam ke liye nahi). Qanooni tareeqa: ek jaiz paid plan lein " +
        "commercial kaam ke liye, ya plan ke andar voice library/design use " +
        "karein. (Account rotation / limit evasion is refused; use one " +
        "legitimate paid plan for commercial work.)";

    /// <summary>Returns a refusal message, or null when allowed.</summary>
    public static string? RotationRefusal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var rx in RotationPatterns)
            if (rx.IsMatch(text)) return ElevenLabsRefusalMessage;
        return null;
    }
}

public sealed class ConnectorRegistry
{
    public const int MaxConnectors = 50;
    private readonly ProtectedJsonStore<ConnectorStoreDocument> _store;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string, string>? _logEvent;

    public ConnectorRegistry(ProtectedJsonStore<ConnectorStoreDocument> store,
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

    public List<ConnectorRecord> List(string? platform = null) =>
        _store.Load().Connectors
            .Where(c => platform is null ||
                        string.Equals(c.Platform, platform,
                            StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Platform, DictionaryOrder.Comparer)
            .ThenBy(c => c.Label, DictionaryOrder.Comparer)
            .ToList();

    public ConnectorRecord? Get(string connectorId) =>
        _store.Load().Connectors.FirstOrDefault(c =>
            string.Equals(c.ConnectorId, connectorId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Mask an account label: emails keep first 2 chars + domain,
    /// anything else keeps first 2 chars. Full labels are never stored.</summary>
    public static string MaskAccountLabel(string? label)
    {
        var clean = CheckpointRedactor.Clean(label, 200);
        if (clean.Length == 0) return "";
        if (EmailUtil.IsValid(clean)) return EmailUtil.Mask(clean);
        if (clean.Contains("***")) return clean; // already masked
        return clean.Length <= 2 ? clean[..1] + "***" : clean[..2] + "***";
    }

    public ConnectorRecord Register(string label, string platform,
        string accountLabel, string loginRoute,
        IReadOnlyList<string>? allowedTasks, string creditCostNotes,
        IReadOnlyList<string>? policyFlags, bool policyAttestation,
        string? costTier = null)
    {
        platform = (platform ?? "").Trim().ToLowerInvariant();
        if (!ConnectorPlatforms.All.Contains(platform))
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Platform in mein se ho: " + string.Join(", ", ConnectorPlatforms.All));
        var catalog = ConnectorCatalog.Find(platform);
        loginRoute = (loginRoute ?? "").Trim().ToLowerInvariant();
        if (loginRoute.Length == 0 && catalog is not null)
            loginRoute = catalog.ConnectMethod;
        if (!ConnectorLoginRoutes.All.Contains(loginRoute))
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Login route in mein se ho: " +
                string.Join(", ", ConnectorLoginRoutes.All) +
                ". Password/API key chat ya command mein kabhi nahi; " +
                "key sirf PC par secure entry se dalegi.");
        var cleanLabel = CheckpointRedactor.Clean(label, 120);
        if (cleanLabel.Length == 0)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Connector ka label lazmi hai.");
        var rotation = ConnectorPolicyGuard.RotationRefusal(
            cleanLabel + " " + creditCostNotes + " " +
            string.Join(" ", policyFlags ?? Array.Empty<string>()));
        if (rotation is not null)
            throw new AgentException(ErrorCodes.PolicyRefused, rotation);

        var now = _clock();
        var record = new ConnectorRecord
        {
            ConnectorId = Guid.NewGuid().ToString(),
            Label = cleanLabel,
            Platform = platform,
            AccountLabelMasked = MaskAccountLabel(accountLabel),
            LoginRoute = loginRoute,
            AllowedTasks = (allowedTasks is { Count: > 0 }
                ? CheckpointRedactor.CleanList(allowedTasks, 30)
                : catalog?.Purposes.ToList() ?? new List<string>()),
            CreditCostNotes = CheckpointRedactor.Clean(creditCostNotes, 500),
            PolicyFlags = CheckpointRedactor.CleanList(policyFlags, 20),
            PolicyAttestation = policyAttestation,
            CostTier = ZeroCostPolicy.NormalizeTier(costTier, platform),
            FreeAlternative = ZeroCostPolicy.FreeAlternative(platform),
            CreatedAtUtc = now.ToString("o"),
            UpdatedAtUtc = now.ToString("o"),
        };
        _store.Update(doc =>
        {
            // Multiple accounts on one platform need a policy attestation
            // (legitimately-owned paid/work accounts only, never rotation).
            var samePlatform = doc.Connectors.Count(c => c.Platform == platform);
            if (samePlatform >= 1 && !policyAttestation)
                throw new AgentException(ErrorCodes.PolicyRefused,
                    "Is platform par pehle hi ek account registered hai. Doosra " +
                    "account sirf tab register hoga jab aap tasdeeq karein ke yeh " +
                    "aap ka jaiz paid/work account hai aur platform ki policy ke " +
                    "mutabiq hai (policyAttestation). Free limit se bachne ke liye " +
                    "kai account banana mana hai.");
            if (doc.Connectors.Count >= MaxConnectors)
                throw new AgentException(ErrorCodes.InvalidCommand,
                    "Connector ki had poori ho gayi.");
            doc.Connectors.Add(record);
        });
        Log("connector_registered",
            $"Connector register hua: {record.Platform} ({record.Label}, " +
            $"{record.AccountLabelMasked}, {record.LoginRoute})");
        return record;
    }

    /// <summary>Catalog ki har platform ki halat: connect hai ya
    /// nahi (app Connectors page + connector.catalog command).</summary>
    public List<ConnectorStatus> CatalogStatus()
    {
        var records = List();
        return ConnectorCatalog.All.Select(entry =>
        {
            var record = records.FirstOrDefault(r => string.Equals(
                r.Platform, entry.Platform,
                StringComparison.OrdinalIgnoreCase));
            return new ConnectorStatus(
                entry.Platform, entry.Name, entry.Purposes,
                entry.Purposes.Select(ConnectorPurposes.Label).ToArray(),
                entry.ConnectMethod,
                record?.CostTier ?? entry.CostTier,
                entry.CostNote, entry.ConnectUrl, entry.PurposeNote,
                record?.Connected ?? false, record?.ConnectorId,
                record?.AccountLabelMasked ?? "",
                record?.LastTestedAtUtc ?? "",
                record?.LastTestResult ?? "");
        }).ToList();
    }

    /// <summary>
    /// User ne browser/app mein khud login kar liya — halat yahan
    /// likho (local app se; login agent ne nahi kiya, password/OTP
    /// kabhi nahi manga gaya). Record na ho to catalog se banao.
    /// </summary>
    public ConnectorRecord MarkConnected(string platform,
        string accountLabel = "")
    {
        platform = (platform ?? "").Trim().ToLowerInvariant();
        var entry = ConnectorCatalog.Find(platform)
            ?? throw new AgentException(ErrorCodes.InvalidCommand,
                "Yeh platform catalog mein nahi hai: " + platform);
        ConnectorRecord? result = null;
        _store.Update(doc =>
        {
            result = doc.Connectors.FirstOrDefault(c => string.Equals(
                c.Platform, platform, StringComparison.OrdinalIgnoreCase));
            var now = _clock().ToString("o");
            if (result is null)
            {
                if (doc.Connectors.Count >= MaxConnectors)
                    throw new AgentException(ErrorCodes.InvalidCommand,
                        "Connector ki had poori ho gayi.");
                result = new ConnectorRecord
                {
                    ConnectorId = Guid.NewGuid().ToString(),
                    Label = entry.Name,
                    Platform = platform,
                    LoginRoute = entry.ConnectMethod,
                    AllowedTasks = entry.Purposes.ToList(),
                    CostTier = entry.CostTier,
                    FreeAlternative =
                        ZeroCostPolicy.FreeAlternative(platform),
                    CreatedAtUtc = now,
                };
                doc.Connectors.Add(result);
            }
            result.Connected = true;
            result.ConnectedAtUtc = now;
            result.UpdatedAtUtc = now;
            if (!string.IsNullOrWhiteSpace(accountLabel))
                result.AccountLabelMasked =
                    MaskAccountLabel(accountLabel);
        });
        Log("connector_connected",
            $"Connector connect tasdeeq: {entry.Name} (login user ne khud kiya)");
        return result!;
    }

    /// <summary>Connect halat hatao (account logout user khud karega;
    /// yahan sirf agent ki halat saaf hoti hai).</summary>
    public bool MarkDisconnected(string platform)
    {
        platform = (platform ?? "").Trim().ToLowerInvariant();
        var changed = false;
        _store.Update(doc =>
        {
            foreach (var record in doc.Connectors.Where(c =>
                         string.Equals(c.Platform, platform,
                             StringComparison.OrdinalIgnoreCase)))
            {
                if (!record.Connected) continue;
                record.Connected = false;
                record.ConnectedAtUtc = "";
                record.UpdatedAtUtc = _clock().ToString("o");
                changed = true;
            }
        });
        if (changed)
            Log("connector_disconnected",
                "Connector halat saaf: " + platform);
        return changed;
    }

    /// <summary>Test button ka natija likho (halat check; koi secret
    /// nahi, sirf waqt + saade alfaaz).</summary>
    public ConnectorRecord MarkTested(string platform, bool ok,
        string note)
    {
        platform = (platform ?? "").Trim().ToLowerInvariant();
        ConnectorRecord? result = null;
        _store.Update(doc =>
        {
            result = doc.Connectors.FirstOrDefault(c => string.Equals(
                c.Platform, platform, StringComparison.OrdinalIgnoreCase));
            if (result is null) return;
            result.LastTestedAtUtc = _clock().ToString("o");
            result.LastTestResult = CheckpointRedactor.Clean(
                (ok ? "Theek hai — " : "Masla hai — ") + note, 300);
            result.UpdatedAtUtc = result.LastTestedAtUtc;
        });
        return result ?? throw new AgentException(ErrorCodes.NotFound,
            "Pehle is connector ko connect karein, phir test hoga.");
    }

    public bool Remove(string connectorId)
    {
        bool removed = false;
        _store.Update(doc => removed = doc.Connectors.RemoveAll(c =>
            string.Equals(c.ConnectorId, connectorId,
                StringComparison.OrdinalIgnoreCase)) > 0);
        if (removed) Log("connector_removed", "Connector hata diya gaya.");
        return removed;
    }
}

// ---------------------------------------------------------------------
// Video pipeline template
// ---------------------------------------------------------------------

/// <summary>
/// Checkpointed video pipeline — v0.6.8 mukammal workflow (user
/// tartib, 2026-12-26). Steps isi tartib mein, har step ka
/// connector + halat + approval gate, checkpoint resume wahin se:
///
///  1. Title search pehle, title analyze tools se check, phir
///     cloud AI (Claude) — cloud OK kare to script ki taraf.
///  2. Script bhi isi tarha: analyze tools, final cloud AI
///     title/script.
///  3. Sab galtiyan set hon to cloud se har cheez ke prompts:
///     video clips ke, thumbnail ke.
///  4. Har prompt wahan bhejo jahan banna hai: clips prompts
///     tartib se clip generator ko, thumbnail prompt ChatGPT ko.
///  5. Clips/thumbnail ban jayen to agent clips folder bana kar
///     save kare, CapCut on karke script ke mutabiq editing
///     (animation/effect sab).
///  6. Video ban jaye to Muse ko bheje / Aamir jis jagah save
///     select kare wahan (Drive/PC folder/YouTube/Facebook).
///
/// Gates: title-ok, script-ok, paid-approval (clips/music/voice),
/// destination-choice. Original content only; thumbnail SIRF
/// ChatGPT; final title/script/prompts SIRF cloud AI (Claude).
/// </summary>
public static class VideoPipelineTemplate
{
    public static readonly string[] PolicyChecklistItems =
    {
        "reused-content: original script/visuals, competitor se copy nahi",
        "repetitious-content: har video mein asal farq/value hai",
        "ai-disclosure: AI-generated/altered content label jahan lazmi ho",
        "copyright: music/clips/images ke rights theek hain",
        "advertiser-friendly: advertiser-friendly guidelines pass",
    };

    /// <summary>Workflow tartib (command types) — tests pin karte hain.</summary>
    public static readonly string[] WorkflowOrder =
    {
        "pipeline.material",
        "pipeline.titleSearch",
        "pipeline.titleAnalyze",
        "pipeline.titleCloud",
        "pipeline.scriptAnalyze",
        "pipeline.script",
        "pipeline.prompts",
        "pipeline.clips",
        "pipeline.thumbnail",
        "pipeline.stock",
        "pipeline.music",
        "pipeline.voice",
        "pipeline.clipsSave",
        "pipeline.assembly",
        "pipeline.destination",
        "pipeline.deliver",
    };

    public static List<TaskStep> Steps(string materialSource,
        string competitorOrNiche, string clipSource,
        string saveDestination = "")
    {
        var clip = string.IsNullOrWhiteSpace(clipSource)
            ? "clip-generator"
            : CheckpointRedactor.Clean(clipSource, 64).ToLowerInvariant();
        var destination = SaveDestinations.Normalize(saveDestination);
        var niche = CheckpointRedactor.Clean(competitorOrNiche, 500);
        return new List<TaskStep>
        {
            new()
            {
                Title = "Topic/niche + material source confirm karo",
                Detail = "User ka topic/niche ya competitor: " + niche +
                         ". Material kahan se aayega: " +
                         CheckpointRedactor.Clean(materialSource, 500) +
                         ". Original content, copy kabhi nahi.",
                CommandType = "pipeline.material",
                Source = "user",
                ConnectorPurpose = ConnectorPurposes.Research,
            },
            // 1) Title: search -> analyze tools -> cloud AI OK
            new()
            {
                Title = "Title search karo",
                Detail = "Pehle title search: competitor/niche ke " +
                         "chalne wale titles, hooks aur demand dekho. " +
                         "Title candidates workspace mein likho.",
                CommandType = "pipeline.titleSearch",
                Source = "youtube",
                ConnectorPurpose = ConnectorPurposes.Research,
            },
            new()
            {
                Title = "Title analyze tools se check karo",
                Detail = "Title candidates analyze tools se check: " +
                         "search demand, competition, CTR/length, " +
                         "galtiyan set karo. Natija note mein likho, " +
                         "phir cloud AI ki taraf bhejo.",
                CommandType = "pipeline.titleAnalyze",
                Source = "analyze-tools",
                ConnectorPurpose = ConnectorPurposes.Research,
            },
            new()
            {
                Title = "Cloud AI (Claude) final title — OK ho to script",
                Detail = "Analyze natija cloud AI (Claude) ko do; " +
                         "cloud best final title de. Cloud OK kare " +
                         "tab hi script ki taraf barho (title-ok gate).",
                CommandType = "pipeline.titleCloud",
                Source = "claude",
                ConnectorPurpose = ConnectorPurposes.Title,
                ApprovalGate = ApprovalGates.TitleOk,
            },
            // 2) Script: analyze tools -> final cloud AI
            new()
            {
                Title = "Script analyze tools se check karo",
                Detail = "Script ka khaka/hook/structure analyze " +
                         "tools se check: retention, length, policy " +
                         "galtiyan set karo. Natija note mein likho.",
                CommandType = "pipeline.scriptAnalyze",
                Source = "analyze-tools",
                ConnectorPurpose = ConnectorPurposes.Research,
            },
            new()
            {
                Title = "Cloud AI (Claude) final script + description",
                Detail = "Cloud AI (Claude) final title ke mutabiq " +
                         "script + description de. Script ko YouTube " +
                         "content + monetization policies par " +
                         "self-check karke checklist likho. Script " +
                         "OK ho tab aage (script-ok gate).",
                CommandType = "pipeline.script",
                Source = "claude",
                ConnectorPurpose = ConnectorPurposes.Script,
                ApprovalGate = ApprovalGates.ScriptOk,
            },
            // 3) Cloud se har cheez ke prompts
            new()
            {
                Title = "Cloud AI se har cheez ke prompts lo",
                Detail = "Sab galtiyan set hon to cloud AI (Claude) " +
                         "se prompts: har scene ke video clip " +
                         "prompts tartib se, thumbnail prompt, aur " +
                         "voice/music ke notes. Prompts workspace " +
                         "mein scene number ke saath save karo.",
                CommandType = "pipeline.prompts",
                Source = "claude",
                ConnectorPurpose = ConnectorPurposes.Script,
            },
            // 4) Har prompt wahan jahan banna hai
            new()
            {
                Title = "Clips prompts tartib se clip generator ko bhejo",
                Detail = "Har scene ka clip prompt tartib se clip " +
                         "generator ko bhejo, clips banwao. Paid/" +
                         "credits ho to kharcha pehle dikha kar " +
                         "approval (paid-approval gate); free ho to " +
                         "note mein free likho.",
                CommandType = "pipeline.clips",
                Source = clip,
                ConnectorPurpose = ConnectorPurposes.Clips,
                ApprovalGate = ApprovalGates.PaidApproval,
            },
            new()
            {
                Title = "Thumbnail prompt ChatGPT ko — thumbnail banao",
                Detail = "Thumbnail prompt SIRF ChatGPT ko bhejo, " +
                         "thumbnail wahi se bane. Doosra source " +
                         "mana hai.",
                CommandType = "pipeline.thumbnail",
                Source = "chatgpt",
                ConnectorPurpose = ConnectorPurposes.Thumbnail,
            },
            new()
            {
                Title = "Stock video/photo lo (Pexels/Pixabay)",
                Detail = "Jahan asal stock chahiye wahan Pexels/" +
                         "Pixabay se free stock, license check " +
                         "karke. Na chahiye ho to note mein skip " +
                         "likh kar aage barho.",
                CommandType = "pipeline.stock",
                Source = "pexels",
                ConnectorPurpose = ConnectorPurposes.Stock,
            },
            new()
            {
                Title = "Music banao/chuno (Suno/Udio ya free)",
                Detail = "Background music Suno/Udio se ya free " +
                         "music. Credits par kharcha pehle dikha " +
                         "kar approval (paid-approval gate). " +
                         "Copyright rights check lazmi.",
                CommandType = "pipeline.music",
                Source = "suno",
                ConnectorPurpose = ConnectorPurposes.Music,
                ApprovalGate = ApprovalGates.PaidApproval,
            },
            new()
            {
                Title = "ElevenLabs voice generate karo",
                Detail = "Script ke mutabiq voice. Credits kharch " +
                         "se pehle approval (paid-approval gate). " +
                         "Account rotation/limit evasion mana hai.",
                CommandType = "pipeline.voice",
                Source = "elevenlabs",
                ConnectorPurpose = ConnectorPurposes.Voice,
                ApprovalGate = ApprovalGates.PaidApproval,
            },
            // 5) Clips folder save + CapCut editing
            new()
            {
                Title = "Clips folder bana kar sab save karo",
                Detail = "Agent workspace mein clips folder banaye; " +
                         "clips tartib se (scene number naam mein), " +
                         "thumbnail, voice, music wahan save kare. " +
                         "Count + size verify karke outputPath likho.",
                CommandType = "pipeline.clipsSave",
                Source = "agent",
                ConnectorPurpose = ConnectorPurposes.Storage,
            },
            new()
            {
                Title = "CapCut on karke script ke mutabiq editing + export",
                Detail = "CapCut kholo, clips script ki tartib se " +
                         "lagao, voice sync, captions, music, " +
                         "animation/effect jo kuch lagna ho sab " +
                         "lagao (zoom/pan, transitions). Export ke " +
                         "baad verify: duration, resolution, audio.",
                CommandType = "pipeline.assembly",
                Source = "capcut",
                ConnectorPurpose = ConnectorPurposes.Edit,
            },
            // 6) Save destination Aamir select kare
            new()
            {
                Title = "Save ki jagah select karo",
                Detail = "Video ban gayi — Aamir select kare kahan " +
                         "jaye: muse (Muse ko bhejo), google-drive, " +
                         "pc-folder, youtube ya facebook. Chuni " +
                         "jagah source mein likho " +
                         "(destination-choice gate).",
                CommandType = "pipeline.destination",
                Source = destination.Length > 0 ? destination : "user",
                ConnectorPurpose = ConnectorPurposes.Storage,
                ApprovalGate = ApprovalGates.DestinationChoice,
                GateApproved = destination.Length > 0,
            },
            new()
            {
                Title = "Chuni jagah par save/upload + verify",
                Detail = "Video + title/thumbnail/description chuni " +
                         "jagah par bhejo/save karo aur verify karo. " +
                         "YouTube/Facebook ho to AI label jahan " +
                         "lazmi ho ON (user app mein tasdeeq). " +
                         "Asal destination source mein likho.",
                CommandType = "pipeline.deliver",
                Source = destination.Length > 0 ? destination : "user",
                ConnectorPurpose = ConnectorPurposes.Upload,
            },
        };
    }
}
