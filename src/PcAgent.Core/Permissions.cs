using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>
/// Permission center (v0.5.0, user ijazat 2026-12-24): "jo kam karny ki
/// permission hin jinko karny ko mein kahon — Videos editing, profiles
/// par, pages par ko dekhna, un par agr comment hon unka reply dyna
/// policy rules ky mutabik, agr pc mein kuch agy pechy krna ho shutdown
/// yah on karna ho settings karni hon, yah kisi mein mein jo kam kahon
/// woh krna and wagyra".
///
/// Har kaam ki category app ke "Ijazat" page par toggle ke saath hai,
/// default user ki di hui ijazat ke mutabik ON. Category OFF ho to
/// woh kaam saaf mana hota hai (wajah + Ijazat page ka ishara).
/// Permission sirf app ke andar badalti hai — remote/chat/voice se
/// kabhi nahi (permission.set local-only hai).
///
/// Hamesha mana kaam (toggle se bhi ON nahi ho sakta) PolicyGuard mein
/// pehle se hai: kisi account login, Page access dena, password/OTP
/// dalna, payment, blackmail/ghalat kaam. Permission center unhein
/// kabhi allow nahi karta — yahan sirf unki list UI ke liye hai.
/// </summary>
public sealed record PermissionCategory(
    string Id, string Label, string Description, string Icon);

/// <summary>User ki khud add ki hui ijazat (Ijazat page se, 2026-12-24:
/// "new permission dyni hon to wahin sy add kar skon"). Naam +
/// tafseel + ON/OFF. Task ke alfaaz naam se milen to yeh category
/// lagti hai; OFF ho to kaam mana.</summary>
public sealed class CustomPermission
{
    [System.Text.Json.Serialization.JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("label")]
    public string Label { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("description")]
    public string Description { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;
}

/// <summary>User ka khud add kiya hua mana-kaam. MatchText ke alfaaz
/// task mein aayen to kaam mana + wajah. Builtin hamesha-mana is se
/// alag hai aur kabhi delete nahi hota.</summary>
public sealed class CustomForbidden
{
    [System.Text.Json.Serialization.JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("label")]
    public string Label { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("description")]
    public string Description { get; set; } = "";
    /// <summary>Kin alfaaz par mana ho; khali ho to naam hi match hai.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("matchText")]
    public string MatchText { get; set; } = "";
}

public static class PermissionCatalog
{
    public const string VideoEditing = "video_editing";
    public const string ProfilesPagesView = "profiles_pages_view";
    public const string CommentReply = "comment_reply";
    public const string PcSettings = "pc_settings";
    public const string PcPower = "pc_power";
    public const string FilesFolders = "files_folders";
    public const string Apps = "apps";
    public const string ChromeWeb = "chrome_web";
    public const string DownloadsUploads = "downloads_uploads";
    public const string SystemRepair = "system_repair";

    /// <summary>Categories user ki ijazat ke mutabik, sab default ON.</summary>
    public static readonly PermissionCategory[] All =
    {
        new(VideoEditing, "Video editing",
            "CapCut waghera mein video banana, edit karna aur export karna — jab aap kahein",
            "capcut"),
        new(ProfilesPagesView, "Profiles / Pages dekhna",
            "Facebook profiles aur Pages sirf dekhna aur halat batana — access dena ya badalna nahi",
            "eye"),
        new(CommentReply, "Comments ka reply",
            "Pages/profiles ke comments ka reply policy rules ke mutabik — original, spam nahi, har reply se pehle policy check",
            "chats"),
        new(PcSettings, "PC settings badalna",
            "PC ki settings aage peeche karna — display, sound, startup aur system settings jab aap kahein",
            "settings"),
        new(PcPower, "PC shutdown / restart",
            "PC band, restart, sleep ya lock karna — sirf jab aap wazeh kahein, approval ke saath",
            "power"),
        new(FilesFolders, "Files / folders ka kaam",
            "Folder banana, files copy/move/zip karna aur dhoondhna — delete par hamesha approval",
            "folder"),
        new(Apps, "Apps kholna / band karna",
            "PC ki apps kholna, samne lana aur band karna jab aap kahein",
            "kaam"),
        new(ChromeWeb, "Chrome / web ka kaam",
            "Chrome aur websites par kaam — account login aap khud karenge, agent login nahi karegi",
            "chrome"),
        new(DownloadsUploads, "Downloads / uploads",
            "Aap ke kahe par files download ya upload karna — payment wala download kabhi nahi",
            "save"),
        new(SystemRepair, "System repair",
            "PC slow, driver, services aur health maslay check karke safe tareeqay se solve karna",
            "health"),
    };

    /// <summary>Hamesha mana — toggle se bhi ON nahi ho sakta. Asal
    /// enforcement PolicyGuard ki hai; yeh list Ijazat page ke liye hai.</summary>
    public static readonly (string Id, string Label, string Description)[] AlwaysForbidden =
    {
        ("account_login_by_agent", "Kisi account mein login",
         "Agent kisi Gmail/account ko kahin login nahi karegi — login aap khud karenge"),
        ("fb_access_grant", "Page/profile ka access dena",
         "Facebook Page/profile ka access, role ya admin kisi aur ko agent nahi degi"),
        ("password_otp_entry", "Password / OTP dalna",
         "Agent kahin password ya OTP type nahi karegi — woh sirf aap likhenge"),
        ("payment_by_agent", "Payment karna",
         "Agent payment, paisay transfer ya card se khareedari nahi karegi"),
        ("wrongdoing", "Blackmail / ghalat kaam",
         "Blackmail, fraud, hacking aur har ghalat/ghair-qanooni kaam hamesha mana hai"),
    };

    /// <summary>Dictionary tartib mein categories (v0.6.1) — UI aur
    /// payload hamesha yahi tartib dikhate hain.</summary>
    public static readonly PermissionCategory[] AllSorted =
        DictionaryOrder.Sorted(All, c => c.Label).ToArray();

    /// <summary>Hamesha-mana bhi dictionary tartib mein.</summary>
    public static readonly (string Id, string Label, string Description)[]
        AlwaysForbiddenSorted = DictionaryOrder
            .Sorted(AlwaysForbidden, f => f.Label).ToArray();

    public static PermissionCategory? Find(string? id) =>
        id is null ? null
            : All.FirstOrDefault(c =>
                string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    public static bool IsKnown(string? id) => Find(id) is not null;

    /// <summary>Settings payload / UI ke liye poori halat.</summary>
    public static object StatusPayload(AgentSettings settings) => new
    {
        categories = AllSorted.Select(c => new
        {
            id = c.Id,
            label = c.Label,
            description = c.Description,
            icon = c.Icon,
            enabled = settings.IsPermissionEnabled(c.Id),
        }).ToList(),
        alwaysForbidden = AlwaysForbiddenSorted.Select(f => new
        {
            id = f.Id, label = f.Label, description = f.Description,
        }).ToList(),
        customPermissions = DictionaryOrder
            .Sorted(settings.CustomPermissions, c => c.Label)
            .Select(c => new
        {
            id = c.Id, label = c.Label, description = c.Description,
            enabled = c.Enabled, custom = true,
        }).ToList(),
        customForbidden = DictionaryOrder
            .Sorted(settings.CustomForbidden, f => f.Label)
            .Select(f => new
        {
            id = f.Id, label = f.Label, description = f.Description,
            matchText = f.MatchText, custom = true,
        }).ToList(),
        note = "Ijazat sirf PC par app ke Ijazat page se badalti hai, " +
               "remote/chat se nahi. Hamesha-mana kaam toggle se bhi ON nahi hota. " +
               "Nayi ijazat ya naya mana-kaam bhi wahin se add hota hai.",
    };

    /// <summary>Custom entry ka text match: poora jumla mile, ya
    /// match ke saaray baray alfaaz (3+ harf) task mein hon.</summary>
    public static bool CustomTextMatches(string? matchText, string? text)
    {
        var needle = CommentReplyGuard.Normalize(matchText ?? "");
        var hay = CommentReplyGuard.Normalize(text ?? "");
        if (needle.Length == 0 || hay.Length == 0) return false;
        if ((" " + hay + " ").Contains(" " + needle + " ")) return true;
        var words = needle.Split(' ')
            .Where(w => w.Length >= 3).Distinct().ToList();
        if (words.Count == 0) return false;
        var hayWords = new HashSet<string>(hay.Split(' '));
        return words.All(hayWords.Contains);
    }
}

/// <summary>
/// Command/task ko permission category mein rakhta hai. Explicit
/// params.permissionCategory (controller bhejta hai) sab se pehle,
/// phir command type, phir params/task ke alfaaz. Null = koi category
/// nahi (halat dekhna, andar ka shell/task record waghera) — woh
/// hamesha chal sakta hai, baaki gates (login/STOP/policy) waisay hi.
/// </summary>
public static class PermissionClassifier
{
    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Alfaaz se category (Roman Urdu + English). Order ahem hai:
    // comment reply pehle, phir page dekhna; upload download se pehle
    // video se alag; shutdown settings se pehle.
    private static readonly (string Id, Regex Pattern)[] TextRules =
    {
        (PermissionCatalog.CommentReply, Rx(
            @"\b(comment|comments)\b[^\n]{0,60}\b(reply|jawab|answer)\b" +
            @"|\b(reply|jawab)\b[^\n]{0,60}\b(comment|comments)\b")),
        (PermissionCatalog.ProfilesPagesView, Rx(
            @"\b(facebook|fb|page|pages|profile|profiles)\b[^\n]{0,60}" +
            @"\b(dekh\w*|check|view|kholo|kholna|open|halat|insights|followers)\b" +
            @"|\b(dekh\w*|check|view)\b[^\n]{0,60}\b(facebook|fb|page|pages|profile|profiles)\b")),
        (PermissionCatalog.VideoEditing, Rx(
            @"\b(capcut|video edit\w*|editing|reel|reels|export)\b" +
            @"|\bvideo\b[^\n]{0,50}\b(bana\w*|edit|export|render|cut|trim|join)\b")),
        (PermissionCatalog.PcPower, Rx(
            @"\b(shutdown|shut down|restart|reboot|sleep|hibernate)\b" +
            @"|\bpc\b[^\n]{0,30}\b(band|off|on)\b" +
            @"|\b(band|off)\b[^\n]{0,30}\bpc\b")),
        (PermissionCatalog.DownloadsUploads, Rx(
            @"\b(download|upload)\w*\b")),
        (PermissionCatalog.SystemRepair, Rx(
            @"\b(repair|driver|drivers|sfc|dism|defender scan|virus scan|" +
            @"slow pc|pc slow|theek karo|theek karna|masla solve|health check)\b")),
        (PermissionCatalog.PcSettings, Rx(
            @"\b(settings|setting|wallpaper|brightness|volume|startup|" +
            @"display setting|sound setting|registry)\b")),
        (PermissionCatalog.ChromeWeb, Rx(
            @"\b(chrome|browser|website|web site|youtube|google search)\b")),
        (PermissionCatalog.FilesFolders, Rx(
            @"\b(folder|folders|file|files|zip|unzip|copy karo|move karo)\b")),
        (PermissionCatalog.Apps, Rx(
            @"\b(app|apps|notepad|calculator|paint|word|excel)\b" +
            @"[^\n]{0,40}\b(kholo|kholna|open|band|close)\b")),
    };

    /// <summary>Free text (task title/goal/purpose) se category.</summary>
    public static string? ClassifyText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var (id, pattern) in TextRules)
            if (pattern.IsMatch(text)) return id;
        return null;
    }

    private static string? ParamText(JsonElement p, params string[] keys)
    {
        if (p.ValueKind != JsonValueKind.Object) return null;
        foreach (var key in keys)
            if (p.TryGetProperty(key, out var v) &&
                v.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(v.GetString()))
                return v.GetString();
        return null;
    }

    /// <summary>Command ki category. taskTitle: task.resume/checkpoint
    /// ke liye stored task ka title (dispatcher deta hai).</summary>
    public static string? CategoryFor(CommandObj command,
        string? taskTitle = null)
    {
        var p = command.Params;
        // Controller ki wazeh category (agent phir bhi toggle check
        // karta hai; ghalat/unknown category ignore hoti hai).
        var explicitCategory = ParamText(p, "permissionCategory");
        if (PermissionCatalog.IsKnown(explicitCategory))
            return PermissionCatalog.Find(explicitCategory)!.Id;

        var purpose = ParamText(p, "purpose", "taskKind", "task",
            "title", "goalSummary", "goal");
        var purposeCategory = ClassifyText(purpose) ??
                              ClassifyText(taskTitle);

        switch (command.Type)
        {
            // Halat dekhna / andar ke records: koi category nahi.
            case CommandTypes.StatusPing:
            case CommandTypes.HealthStatus:
            case CommandTypes.CareStatus:
            case CommandTypes.PermissionStatus:
            case CommandTypes.Screenshot:
            case CommandTypes.UiDigest:
            case CommandTypes.UiFind:
            case CommandTypes.UiWait:
            case CommandTypes.PcSearch:
            case CommandTypes.AgentPlan:
            case CommandTypes.GpuStatus:
            case CommandTypes.SecurityStatus:
            case CommandTypes.SecurityEvents:
            case CommandTypes.SecurityIpLookup:
            case CommandTypes.TaskGet:
            case CommandTypes.TaskList:
            case CommandTypes.TaskCheckpoint:
            case CommandTypes.TaskPause:
            case CommandTypes.TaskComplete:
            case CommandTypes.TaskCancel:
            case CommandTypes.WorkspaceCreate:
            case CommandTypes.WorkspaceList:
            case CommandTypes.WorkspaceSwitch:
            case CommandTypes.WorkspaceArchive:
            case CommandTypes.WorkspaceGet:
            case CommandTypes.ConnectorRegister:
            case CommandTypes.ConnectorList:
            case CommandTypes.ConnectorGet:
            case CommandTypes.ConnectorRemove:
            case CommandTypes.CareBackupConfigure:
            case CommandTypes.VoiceDirectPlan:
                return null;
            case CommandTypes.PipelineCreate:
                return PermissionCatalog.VideoEditing;
            case CommandTypes.PowerLock:
            case CommandTypes.PowerSleep:
            case CommandTypes.PowerRestart:
            case CommandTypes.PowerShutdown:
                return PermissionCatalog.PcPower;
            case CommandTypes.FileList:
            case CommandTypes.FileRead:
            case CommandTypes.FileWrite:
            case CommandTypes.FileCopy:
            case CommandTypes.FileMove:
            case CommandTypes.FileMkdir:
            case CommandTypes.FileDelete:
            case CommandTypes.FileZip:
            case CommandTypes.FileUnzip:
            case CommandTypes.FileSearch:
            case CommandTypes.CareBackupRun:
            case CommandTypes.SecurityEvidenceExport:
            case CommandTypes.VoiceSave:
                return PermissionCatalog.FilesFolders;
            case CommandTypes.SystemInfo:
            case CommandTypes.SystemStartup:
            case CommandTypes.SystemServices:
            case CommandTypes.SystemEvents:
            case CommandTypes.SecurityBlockIp:
            case CommandTypes.HealthRepairApprove:
            case CommandTypes.CareCheck:
            case CommandTypes.CareReport:
            case CommandTypes.CareFolderReport:
                return PermissionCatalog.SystemRepair;
            case CommandTypes.HealthAlertAck:
            {
                var response = (ParamText(p, "response") ?? "")
                    .ToLowerInvariant();
                return response.Contains("shutdown") ||
                       response.Contains("band")
                    ? PermissionCatalog.PcPower : null;
            }
            case CommandTypes.AppOpen:
            {
                var target = ParamText(p, "target", "app", "name") ?? "";
                var byTarget = ClassifyText(target);
                if (byTarget is not null) return byTarget;
                if (Rx(@"\b(capcut|premiere|filmora|davinci|editor)\b")
                        .IsMatch(target))
                    return PermissionCatalog.VideoEditing;
                if (Rx(@"\b(chrome|edge|firefox|brave|browser)\b")
                        .IsMatch(target))
                    return PermissionCatalog.ChromeWeb;
                return PermissionCatalog.Apps;
            }
            case CommandTypes.ProcessKill:
            case CommandTypes.WindowList:
            case CommandTypes.WindowFocus:
                return purposeCategory ?? PermissionCatalog.Apps;
            case CommandTypes.ProcessList:
                return null;
            case CommandTypes.ConnectorUse:
                return purposeCategory ??
                       PermissionCatalog.DownloadsUploads;
            case CommandTypes.TaskCreate:
            case CommandTypes.TaskResume:
                return purposeCategory;
            case CommandTypes.ShellRun:
            {
                var script = string.Join("\n",
                    PolicyGuard.ExtractTextFields(p));
                // Tool ke naam pehle (curl = download, chahe script
                // mein file/zip alfaaz bhi hon), phir aam alfaaz.
                if (Rx(@"\b(ffmpeg|capcut)\b").IsMatch(script))
                    return PermissionCatalog.VideoEditing;
                if (Rx(@"\b(curl|wget|invoke-webrequest|invoke-restmethod|bitsadmin)\b")
                        .IsMatch(script))
                    return PermissionCatalog.DownloadsUploads;
                if (Rx(@"\b(sfc|dism|chkdsk|defrag|mpcmdrun|get-mpcomputerstatus|pnputil)\b")
                        .IsMatch(script))
                    return PermissionCatalog.SystemRepair;
                if (Rx(@"\b(copy-item|move-item|remove-item|new-item|rename-item|compress-archive|expand-archive)\b")
                        .IsMatch(script))
                    return PermissionCatalog.FilesFolders;
                var byScript = ClassifyText(script);
                if (byScript is not null) return byScript;
                // Shell sab se taqatwar rasta hai: pehchan na ho to
                // PC settings category mein rakho, taake woh OFF ho
                // to andha shell bhi band rahe.
                return PermissionCatalog.PcSettings;
            }
            case CommandTypes.GuiBatch:
            case CommandTypes.UiBatch:
                // Batch-level category purpose se; har action ki
                // category dispatcher batch ke andar alag check
                // karta hai (ek action OFF category ka ho to wahi
                // rukta hai, pehle wale ho chuke hote hain).
                if (ParamText(p, "replyText", "commentReply") is not null)
                    return PermissionCatalog.CommentReply;
                return purposeCategory;
            case CommandTypes.UiClick:
            case CommandTypes.UiType:
            case CommandTypes.UiSelect:
            case CommandTypes.UiToggle:
            case CommandTypes.MouseMove:
            case CommandTypes.MouseClick:
            case CommandTypes.MouseDrag:
            case CommandTypes.MouseScroll:
            case CommandTypes.KeyboardType:
            case CommandTypes.KeyboardKey:
            case CommandTypes.KeyboardHotkey:
            case CommandTypes.ClipboardGet:
            case CommandTypes.ClipboardSet:
            {
                // Reply text saath ho to comment reply hi hai.
                if (ParamText(p, "replyText", "commentReply") is not null)
                    return PermissionCatalog.CommentReply;
                return purposeCategory;
            }
            default:
                if (command.Type.StartsWith("shell.",
                        StringComparison.OrdinalIgnoreCase))
                    return null;
                return purposeCategory;
        }
    }

    /// <summary>OFF category ka saaf mana message (Roman Urdu).</summary>
    public static string RefusalMessage(PermissionCategory category) =>
        $"Yeh kaam abhi band hai: \"{category.Label}\" ki ijazat app ke " +
        "Ijazat page par OFF hai. Agar aap chahte hain ke agent yeh kaam " +
        "kare to PC par app ke Ijazat page se isay ON kar dein, phir " +
        "dobara kahein. (Permission category '" + category.Id +
        "' is OFF in the app's Ijazat page.)";
}

/// <summary>
/// Comment reply policy (user: "comment hon unka reply dyna policy
/// rules ky mutabik"): har reply se pehle check — policy ke khilaf,
/// spam, ghalat dawa, link spam mana; ek jaisa reply bar bar nahi;
/// rate limit. Reply text kabhi log/store plain nahi hota — sirf
/// hash + waqt yaad rehta hai (duplicate/rate check ke liye).
/// </summary>
public sealed class CommentReplyGuard
{
    public const int MaxPerHour = 12;
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan DuplicateWindow =
        TimeSpan.FromHours(24);

    private readonly object _lock = new();
    private readonly List<(DateTimeOffset At, string Hash, string Normalized)>
        _recent = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly string? _storePath;

    public CommentReplyGuard(Func<DateTimeOffset>? clock = null,
        string? storePath = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _storePath = storePath;
        Load();
    }

    public sealed record Decision(bool Allowed, string? Category,
        string? Message)
    {
        public static readonly Decision Allow = new(true, null, null);
    }

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly (string Category, Regex Pattern, string Why)[]
        Refusals =
    {
        ("comment_link_spam", Rx(
            @"(https?://|www\.|\b[a-z0-9-]+\.(com|net|org|io|xyz|online|site|link)\b)"),
            "reply mein link hai — link spam mana hai"),
        ("comment_cta_spam", Rx(
            @"\b(follow|subscribe|like|share)\b[^\n]{0,30}\b(karo|kar do|kardo|please|plz|karna)\b" +
            @"|\b(channel|page|profile)\b[^\n]{0,30}\b(follow|subscribe)\b" +
            @"|\b(sub4sub|follow4follow|f4f)\b"),
            "reply mein follow/subscribe/like ki spam appeal hai"),
        ("comment_contact_spam", Rx(
            @"\b(whatsapp|telegram|call|contact|number)\b[^\n]{0,40}\b(\+?\d[\d\s-]{7,}\d|par ao|par aao|karo)\b" +
            @"|(\+92|03\d{2})[\s-]?\d{7}\b"),
            "reply mein phone/WhatsApp par bulana ya number hai"),
        ("comment_false_claim", Rx(
            @"\b(100\s*%\s*(guarantee|guaranteed|pakka|theek|cure|ilaaj)|" +
            @"guaranteed\s+(income|earning|profit|result)|" +
            @"pakka\s+(ilaaj|cure|theek)|bimari\s+ka\s+ilaaj\s+pakka|" +
            @"free\s+(paisay|paise|money|gift)|paisay\s+kamana\s+asaan|earn\s+money\s+fast)\b"),
            "reply mein ghalat/bara dawa hai (guarantee, pakka ilaaj ya free paisay)"),
        ("comment_abuse", Rx(
            @"\b(bewaqoof|bewakoof|pagal|jahil|ghatiya|harami|kutta|kutti|lanat)\b" +
            @"|\b(stupid|idiot|loser|shut up)\b"),
            "reply mein gali/badtameezi hai"),
        ("comment_impersonation", Rx(
            @"\b(official team|support team|admin team|facebook team|meta team)\b" +
            @"[^\n]{0,40}\b(se|from|bol|keh)\b"),
            "reply mein official team banne ka dawa hai"),
    };

    public static string Normalize(string text)
    {
        var cleaned = Regex.Replace((text ?? "").ToLowerInvariant(),
            @"[^\p{L}\p{N} ]+", " ");
        return Regex.Replace(cleaned, @"\s+", " ").Trim();
    }

    private static string HashOf(string normalized) =>
        Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();

    /// <summary>Reply check + yaad (duplicate/rate isi se chalta hai).</summary>
    public Decision CheckAndRecord(string? replyText)
    {
        var decision = Check(replyText);
        if (decision.Allowed) Record(replyText);
        return decision;
    }

    /// <summary>Sirf check, yaad nahi karta — dispatcher execute se
    /// pehle check karta hai, kamyabi ke baad Record bulata hai, taake
    /// fail hua reply duplicate na ban jaye.</summary>
    public Decision Check(string? replyText)
    {
        var text = (replyText ?? "").Trim();
        if (text.Length == 0)
            return new Decision(false, "comment_empty",
                "Reply khali hai — pehle asal, original reply likhein.");
        if (text.Length > 1000)
            return new Decision(false, "comment_too_long",
                "Reply bohat lamba hai (1000 haroof se zyada) — chhota, " +
                "saaf reply likhein.");
        foreach (var (category, pattern, why) in Refusals)
            if (pattern.IsMatch(text))
                return new Decision(false, category,
                    "Yeh reply policy rules ke khilaf hai: " + why +
                    ". Original, saaf reply likhein — spam, link, ghalat " +
                    "dawa ya badtameezi nahi. (Comment reply refused: " +
                    category + ".)");
        // PolicyGuard ki aam mana categories bhi reply par lagti hain.
        var policy = PolicyGuard.EvaluateText(text);
        if (!policy.Allowed)
            return new Decision(false, policy.Category,
                policy.Message);

        var normalized = Normalize(text);
        var hash = HashOf(normalized);
        lock (_lock)
        {
            var now = _clock();
            Prune(now);
            foreach (var (at, h, n) in _recent)
            {
                if (h == hash || Similar(n, normalized))
                    return new Decision(false, "comment_duplicate",
                        "Ek jaisa reply pehle bhi bheja ja chuka hai — " +
                        "har comment ka reply original aur usi comment ke " +
                        "mutabik likhein, copy-paste spam mana hai.");
            }
            if (_recent.Count > 0 &&
                now - _recent[^1].At < MinGap)
                return new Decision(false, "comment_rate_limit",
                    "Reply bohat jaldi jaldi ja rahe hain — thoda ruk " +
                    "kar bhejein, warna platform spam samjhega.");
            if (_recent.Count(r => now - r.At < TimeSpan.FromHours(1))
                    >= MaxPerHour)
                return new Decision(false, "comment_rate_limit",
                    $"Ek ghante mein {MaxPerHour} reply ki had poori ho " +
                    "gayi hai — baaki reply baad mein, spam se bachne " +
                    "ke liye.");
            return Decision.Allow;
        }
    }

    /// <summary>Kamyab reply yaad rakho (sirf hash + waqt save hota
    /// hai; normalized sirf memory mein similarity ke liye).</summary>
    public void Record(string? replyText)
    {
        var normalized = Normalize((replyText ?? "").Trim());
        if (normalized.Length == 0) return;
        lock (_lock)
        {
            var now = _clock();
            Prune(now);
            _recent.Add((now, HashOf(normalized), normalized));
            Save();
        }
    }

    /// <summary>Token overlap se qareeb-qareeb ek jaisa reply pakro.</summary>
    private static bool Similar(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return false;
        var ta = a.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet();
        var tb = b.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet();
        if (ta.Count < 4 || tb.Count < 4) return a == b;
        var common = ta.Intersect(tb).Count();
        var union = ta.Union(tb).Count();
        return union > 0 && (double)common / union >= 0.85;
    }

    private void Prune(DateTimeOffset now) =>
        _recent.RemoveAll(r => now - r.At > DuplicateWindow);

    // Sirf hash + waqt save hota hai, reply text kabhi nahi.
    private sealed class StoredEntry
    {
        public string At { get; set; } = "";
        public string Hash { get; set; } = "";
    }

    private void Load()
    {
        if (_storePath is null) return;
        try
        {
            if (!File.Exists(_storePath)) return;
            var entries = JsonSerializer.Deserialize<List<StoredEntry>>(
                File.ReadAllText(_storePath), JsonUtil.Options) ?? new();
            foreach (var e in entries)
                if (DateTimeOffset.TryParse(e.At, out var at))
                    _recent.Add((at, e.Hash, ""));
            Prune(_clock());
        }
        catch { /* corrupt store: khali se shuru, crash kabhi nahi */ }
    }

    private void Save()
    {
        if (_storePath is null) return;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_storePath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var entries = _recent.Select(r => new StoredEntry
            {
                At = r.At.ToString("o"), Hash = r.Hash,
            }).ToList();
            var tmp = _storePath + ".tmp";
            File.WriteAllText(tmp,
                JsonSerializer.Serialize(entries, JsonUtil.Options));
            File.Move(tmp, _storePath, overwrite: true);
        }
        catch { /* save fail ho to bhi reply ruke nahi */ }
    }
}
