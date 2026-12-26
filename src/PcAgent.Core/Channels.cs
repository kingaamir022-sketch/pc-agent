using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>
/// Channel-wise connectors (v0.7.2, user order 2026-12-26: "har alg
/// channel ky liye alg cloud connect rkhna hy, wohn channel ka name
/// likhna hoga taky kabi kisi galt sy kuch na liya jay — yah sab
/// connectors mein hona chahiya").
///
/// Har channel ke apne connectors: Claude/ChatGPT/Canva/ElevenLabs/
/// YouTube waghera sab usi channel ke naam ke neeche connect hote
/// hain, har ek ki connect halat + account label alag. Kaam
/// (pipeline / connector.choose / connector.use) se pehle channel
/// chunna lazmi hai; doosre channel ka connector galti se kabhi
/// nahi liya jata — mismatch par saaf rok. Channel naam pipeline
/// aur clips folder mein dikhta hai taake hamesha pata ho yeh
/// video kis channel ki hai.
///
/// Login agent kabhi nahi dalti: connect tasdeeq sirf app se,
/// login user khud browser/app mein karta hai. Yahan sirf channel
/// naam + halat + masked account label hai, koi password/key nahi.
/// </summary>
public sealed class ChannelRecord
{
    [JsonPropertyName("channelId")] public string ChannelId { get; set; } = "";
    /// <summary>Channel ka asal naam — user khud likhta hai.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>v0.7.3 har channel ki apni voice: platform
    /// (anyvoicelab free default / elevenlabs paid option) +
    /// voice ka naam jo user select kare.</summary>
    [JsonPropertyName("voicePlatform")] public string VoicePlatform { get; set; } = "anyvoicelab";
    [JsonPropertyName("voiceName")] public string VoiceName { get; set; } = "";
    [JsonPropertyName("createdAtUtc")] public string CreatedAtUtc { get; set; } = "";
    [JsonPropertyName("updatedAtUtc")] public string UpdatedAtUtc { get; set; } = "";
}

public static class ChannelRules
{
    public const int MaxChannels = 50;
    public const int MaxNameLength = 80;

    /// <summary>Channel naam saaf karo (khali = galat).</summary>
    public static string CleanName(string? name) =>
        CheckpointRedactor.Clean(name, MaxNameLength);

    public static string RequireName(string? name)
    {
        var clean = CleanName(name);
        if (clean.Length == 0)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Channel ka naam likhna lazmi hai — pehle channel " +
                "ka naam likhein, phir us ke connectors connect " +
                "honge, taake galti se kisi doosre channel se kuch " +
                "na liya jaye.");
        return clean;
    }

    /// <summary>Kaam se pehle channel na chuna ho to saaf rok.</summary>
    public static AgentException ChannelRequired(string kaam) =>
        new(ErrorCodes.ChannelRequired,
            "Pehle channel chunein — " + kaam + " kis channel ke " +
            "liye hai? Channel ka naam likhna lazmi hai taake " +
            "galti se kisi doosre channel ke connector se kuch na " +
            "liya jaye. Connectors page par channel bana/chun kar " +
            "phir kaam kahein.");

    /// <summary>Doosre channel ka connector lene ki koshish = rok.</summary>
    public static AgentException Mismatch(string expectedChannelName,
        string connectorChannelName, string platform)
    {
        var from = connectorChannelName.Length > 0
            ? "\"" + connectorChannelName + "\""
            : "(bina channel wala purana connector)";
        return new AgentException(ErrorCodes.ChannelMismatch,
            "Rok diya: yeh " + platform + " connector channel " +
            from + " ka hai, lekin kaam channel \"" +
            expectedChannelName + "\" ke liye hai. Doosre channel " +
            "se kuch nahi liya jayega. Isi channel \"" +
            expectedChannelName + "\" ke neeche " + platform +
            " connect karein (Connectors page, login aap khud), " +
            "phir dobara kahein.");
    }

    /// <summary>Connector isi channel ka hai ya nahi — nahi to rok.</summary>
    public static void EnsureSameChannel(ChannelRecord channel,
        ConnectorRecord connector)
    {
        if (!string.Equals(connector.ChannelId, channel.ChannelId,
                StringComparison.OrdinalIgnoreCase))
            throw Mismatch(channel.Name, connector.ChannelName,
                connector.Platform);
    }

    /// <summary>
    /// Channel folder ka naam: bilkul channel ke naam se (Drive
    /// ho ya PC, har channel ka apna folder auto banta hai aur
    /// us channel ki videos usi mein save hoti hain). Windows ke
    /// mana haroof hata kar, naam parhne layak rehta hai.
    /// </summary>
    public static string FolderName(string channelName)
    {
        var clean = CleanName(channelName);
        var chars = clean.Select(c =>
            c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or
                '?' or '*' || char.IsControl(c) ? '-' : c).ToArray();
        var folder = new string(chars).Trim().TrimEnd('.').Trim();
        while (folder.Contains("  "))
            folder = folder.Replace("  ", " ");
        if (folder.Length == 0) folder = "Channel";
        if (folder.Length > 60) folder = folder[..60].TrimEnd();
        return folder;
    }

    /// <summary>Clips usi channel folder ke andar: "Channel/clips".</summary>
    public static string ClipsFolderName(string channelName) =>
        FolderName(channelName) + "/clips";

    /// <summary>
    /// Save path isi channel ke folder ke andar hai ya nahi
    /// (PC path ho ya Drive ka folder rasta — koi hissa channel
    /// folder naam ke barabar ho). Galat channel folder = rok.
    /// </summary>
    public static bool IsPathInChannelFolder(string? path,
        string channelName)
    {
        var folder = FolderName(channelName);
        var segments = (path ?? "")
            .Split(new[] { '/', '\\' },
                StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(seg => string.Equals(seg.Trim(), folder,
            StringComparison.OrdinalIgnoreCase));
    }

    public static AgentException WrongFolder(string channelName,
        string? path) =>
        new(ErrorCodes.ChannelMismatch,
            "Rok diya: save folder channel \"" + channelName +
            "\" ka nahi lagta (" + (path ?? "") + "). Is channel " +
            "ki videos sirf \"" + FolderName(channelName) +
            "\" naam ke folder mein save hongi — Drive ho ya PC, " +
            "woh folder auto bana kar verify karein, phir usi " +
            "folder ka rasta outputPath mein likhein. Galat " +
            "channel folder mein save mana hai.");

    // ---------- v0.7.3: avatar, search, warning, folder verify ----

    /// <summary>Avatar rang: Muse jaisay naram rang, har channel
    /// ka apna — naam se pakka (wahi naam, wahi rang hamesha).</summary>
    public static readonly string[] AvatarPalette =
    {
        "#C15F3C", "#2F6F5E", "#3E5C9A", "#7A4E8C",
        "#9A6B2F", "#2E7D8C", "#8C3E5A", "#4E7A2F",
    };

    /// <summary>Avatar par naam ka pehla harf (bara). Urdu naam
    /// par Urdu harf hi; khali naam par "?" kabhi nahi — "C".</summary>
    public static string AvatarInitial(string? channelName)
    {
        var clean = CleanName(channelName);
        foreach (var c in clean)
            if (char.IsLetterOrDigit(c))
                return char.ToUpperInvariant(c).ToString();
        return "C";
    }

    /// <summary>Naam se pakka avatar rang (FNV hash, case se
    /// farq nahi — "History" aur "history" ek hi rang).</summary>
    public static string AvatarColorHex(string? channelName)
    {
        var key = CleanName(channelName).ToLowerInvariant();
        uint hash = 2166136261u;
        foreach (var c in key)
        {
            hash ^= c;
            hash *= 16777619u;
        }
        return AvatarPalette[(int)(hash %
            (uint)AvatarPalette.Length)];
    }

    /// <summary>Channel search: naam mein likha hissa mile to
    /// dikhao (case se farq nahi). Khali search = sab channels.</summary>
    public static bool MatchesSearch(string? channelName,
        string? query)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0) return true;
        return CleanName(channelName).Contains(q,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Kaam shuru honay se pehle saaf warning (v0.7.3): app mein
    /// chuna channel aur kaam wala channel alag hon to pehle
    /// ruk kar batao — galat channel par kaam khamoshi se shuru
    /// nahi hoga. Tasdeeq ke baad hi aage (confirmChannel).
    /// </summary>
    public static string WorkWarning(string activeChannelName,
        string workChannelName) =>
        "Dhyan dein: app mein chuna hua channel \"" +
        activeChannelName + "\" hai, lekin yeh kaam channel \"" +
        workChannelName + "\" ke liye kaha gaya hai. Agar yahi " +
        "sahi channel hai to tasdeeq karke dobara kahein " +
        "(confirmChannel: true), warna pehle app/Home/floating " +
        "assistant se sahi channel chunein. Galat channel par " +
        "kaam shuru nahi kiya gaya.";

    public static AgentException ConfirmRequired(
        string activeChannelName, string workChannelName) =>
        new(ErrorCodes.ChannelConfirmRequired,
            WorkWarning(activeChannelName, workChannelName));

    /// <summary>Video file ginna hai ya nahi (folder count).</summary>
    public static bool IsVideoFileName(string? fileName)
    {
        var ext = Path.GetExtension(fileName ?? "")
            .ToLowerInvariant();
        return ext is ".mp4" or ".mov" or ".mkv" or ".webm" or
            ".avi" or ".m4v";
    }

    /// <summary>
    /// PC channel folder verify: folder hai, naam bilkul channel
    /// folder naam jaisa, andar kitni videos/files hain — gin
    /// kar. Naam galat ho to verified false (galat folder).
    /// </summary>
    public static ChannelFolderCheck VerifyLocalFolder(
        string? folderPath, string channelName)
    {
        var expected = FolderName(channelName);
        var path = (folderPath ?? "").Trim();
        var actual = path.Length == 0 ? ""
            : Path.GetFileName(path.TrimEnd('/', '\\'));
        var exists = path.Length > 0 && Directory.Exists(path);
        var videos = 0;
        var files = 0;
        if (exists)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(path))
                {
                    files++;
                    if (IsVideoFileName(f)) videos++;
                }
            }
            catch { /* ginna na ho to count 0, naam phir bhi check */ }
        }
        var nameOk = string.Equals(actual, expected,
            StringComparison.OrdinalIgnoreCase);
        return new ChannelFolderCheck(
            Place: "pc", FolderName: actual, ExpectedFolderName:
                expected, Exists: exists, NameOk: nameOk,
            VideoCount: videos, FileCount: files,
            Verified: exists && nameOk,
            Note: !exists
                ? "PC par \"" + expected + "\" folder abhi nahi " +
                  "hai — save se pehle auto bana kar verify karein."
                : !nameOk
                    ? "Folder ka naam \"" + actual + "\" hai, " +
                      "channel folder \"" + expected + "\" hona " +
                      "chahiye — galat folder mein save mana hai."
                    : "PC folder \"" + expected + "\" verify ho " +
                      "gaya: " + videos + " videos, " + files +
                      " files.");
    }

    /// <summary>
    /// Google Drive channel folder verify (naam + count): Drive
    /// par folder ka naam bilkul channel folder naam jaisa ho
    /// aur wahan ki video count likhi jaye. Agent Drive login
    /// nahi karti — naam/count jo save karne wala bataye, wahi
    /// yahan pakka check hota hai, galat naam par rok wali halat.
    /// </summary>
    public static ChannelFolderCheck VerifyDriveFolder(
        string? driveFolderName, string channelName,
        int? videoCount = null)
    {
        var expected = FolderName(channelName);
        var actual = (driveFolderName ?? "").Trim().Trim('/');
        var nameOk = string.Equals(actual, expected,
            StringComparison.OrdinalIgnoreCase);
        var count = videoCount is null ? -1
            : Math.Max(0, videoCount.Value);
        return new ChannelFolderCheck(
            Place: "google-drive", FolderName: actual,
            ExpectedFolderName: expected, Exists: nameOk,
            NameOk: nameOk, VideoCount: count,
            FileCount: count, Verified: nameOk,
            Note: nameOk
                ? "Drive folder \"" + expected + "\" naam verify " +
                  "ho gaya" + (count >= 0
                      ? ": " + count + " videos."
                      : " (video count save ke baad likhein).")
                : "Drive folder ka naam \"" + actual + "\" hai, " +
                  "channel folder \"" + expected + "\" hona " +
                  "chahiye — galat channel folder mein save mana hai.");
    }
}

/// <summary>Channel folder verify natija (PC ya Drive): naam
/// sahi hai ya nahi + kitni videos — har save par yahi check.</summary>
public sealed record ChannelFolderCheck(
    string Place, string FolderName, string ExpectedFolderName,
    bool Exists, bool NameOk, int VideoCount, int FileCount,
    bool Verified, string Note);

/// <summary>
/// Ek channel card ka khulasa (v0.7.3): avatar, kitne connectors
/// connect, kitni videos, aakhri kaam — Connectors/Home/floating
/// sab jagah yahi asal gintee dikhti hai, andaza nahi.
/// </summary>
public sealed record ChannelSummary(
    string ChannelId, string Name, bool Active,
    string AvatarInitial, string AvatarColorHex,
    int ConnectorsConnected, int ConnectorsTotal,
    int VideoCount, int CompletedVideoCount,
    string LastWorkAtUtc, string LastWorkLabel,
    string FolderName, string DriveFolderName)
{
    /// <summary>Card par ek line: counts saade alfaaz mein.</summary>
    public string CountsLine =>
        ConnectorsConnected + "/" + ConnectorsTotal +
        " connectors connect · " + VideoCount + " videos" +
        (CompletedVideoCount > 0
            ? " (" + CompletedVideoCount + " mukammal)" : "") +
        " · Aakhri kaam: " + (LastWorkLabel.Length > 0
            ? LastWorkLabel : "abhi koi kaam nahi");
}

public static class ChannelSummaries
{
    /// <summary>
    /// Sab channels ke khulasay dictionary tartib mein; search
    /// diya ho to sirf milte naam. Videos = is channel ke
    /// pipeline kaam; mukammal = deliver step done ya kaam
    /// complete. Aakhri kaam sab se taza task/connector/channel
    /// tabdeeli se.
    /// </summary>
    public static List<ChannelSummary> Build(
        IEnumerable<ChannelRecord> channels,
        IEnumerable<ConnectorRecord> connectors,
        IEnumerable<TaskRecord> tasks,
        string activeChannelId, string? search = null)
    {
        var connectorList = connectors.ToList();
        var taskList = tasks.ToList();
        return channels
            .Where(c => ChannelRules.MatchesSearch(c.Name, search))
            .OrderBy(c => c.Name, DictionaryOrder.Comparer)
            .Select(c =>
            {
                var mine = connectorList.Where(r =>
                    string.Equals(r.ChannelId, c.ChannelId,
                        StringComparison.OrdinalIgnoreCase)).ToList();
                var myTasks = taskList.Where(t =>
                    string.Equals(t.ChannelId, c.ChannelId,
                        StringComparison.OrdinalIgnoreCase)).ToList();
                var completed = myTasks.Count(t =>
                    t.Status == TaskStatuses.Completed ||
                    t.Steps.Any(s =>
                        s.CommandType == "pipeline.deliver" &&
                        s.Status == StepStatuses.Done));
                var lastTask = myTasks
                    .OrderByDescending(t => t.UpdatedAtUtc,
                        StringComparer.Ordinal)
                    .FirstOrDefault();
                var lastAt = new[]
                    {
                        c.UpdatedAtUtc,
                        mine.Select(r => r.UpdatedAtUtc)
                            .DefaultIfEmpty("")
                            .Max(StringComparer.Ordinal) ?? "",
                        lastTask?.UpdatedAtUtc ?? "",
                    }
                    .Max(StringComparer.Ordinal) ?? "";
                return new ChannelSummary(
                    c.ChannelId, c.Name,
                    string.Equals(activeChannelId, c.ChannelId,
                        StringComparison.OrdinalIgnoreCase),
                    ChannelRules.AvatarInitial(c.Name),
                    ChannelRules.AvatarColorHex(c.Name),
                    mine.Count(r => r.Connected),
                    ConnectorCatalog.All.Length,
                    myTasks.Count, completed,
                    lastAt,
                    lastTask?.Title ?? "",
                    ChannelRules.FolderName(c.Name),
                    ChannelRules.FolderName(c.Name));
            })
            .ToList();
    }
}
