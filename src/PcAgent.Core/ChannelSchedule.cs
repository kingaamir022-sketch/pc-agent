namespace PcAgent.Core;

/// <summary>
/// Folder tartib + upload schedule (v0.7.3, user order
/// 2026-12-26): Channel Naam folder, us ke andar har tarikh
/// (upload date) ka folder, us mein video + us video ka
/// related material (script/title/caption/thumbnail/clips).
/// Drive ho ya PC, yahi tartib, koi mix nahi.
///
/// Schedule: uploading aaj se 15 din baad start, videos upload
/// date se 10 din pehle banana start. Yani pehli upload
/// aaj+15, us ki production aaj+5 se. Multiple channels (4 ya
/// zyada): ek production din mein sab channels ki us din
/// wali videos banti hain, har channel apni tarikh folder
/// mein. Calendar view: kis channel ki kis tarikh ko konsi
/// video upload, kitni tayyar/baqi.
/// </summary>
public static class ChannelSchedule
{
    /// <summary>Pehli upload aaj se itne din baad.</summary>
    public const int FirstUploadAfterDays = 15;
    /// <summary>Video upload date se itne din pehle banna start.</summary>
    public const int ProductionBeforeUploadDays = 10;

    /// <summary>Aaj (PKT tarikh) — schedule Pakistan tarikh par.</summary>
    public static DateOnly TodayPkt(DateTimeOffset utcNow) =>
        DateOnly.FromDateTime(PktTime.ToPkt(utcNow).DateTime);

    /// <summary>Pehli upload tarikh: aaj + 15 din.</summary>
    public static DateOnly FirstUploadDate(DateOnly today) =>
        today.AddDays(FirstUploadAfterDays);

    /// <summary>Is upload ki video kab banna start: upload − 10.</summary>
    public static DateOnly ProductionDate(DateOnly uploadDate) =>
        uploadDate.AddDays(-ProductionBeforeUploadDays);

    /// <summary>Tarikh folder ka naam: 2027-01-10 (tartib wali).</summary>
    public static string DateFolderName(DateOnly uploadDate) =>
        uploadDate.ToString("yyyy-MM-dd");

    public static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact((text ?? "").Trim(), "yyyy-MM-dd",
            out date);

    /// <summary>
    /// Is channel ki agli khali upload tarikh: pehli upload
    /// (aaj+15) se pehle kabhi nahi, aur jis tarikh par is
    /// channel ki video pehle hi schedule hai woh tarikh
    /// dobara nahi (ek din, ek channel, ek video — mix nahi).
    /// Doosre channels ki tarikhein is par asar nahi kartin.
    /// </summary>
    public static DateOnly NextUploadDate(DateOnly today,
        IEnumerable<DateOnly> channelScheduledUploads)
    {
        var taken = channelScheduledUploads.ToHashSet();
        var date = FirstUploadDate(today);
        while (taken.Contains(date)) date = date.AddDays(1);
        return date;
    }

    /// <summary>Upload tarikh pakki karo: di gayi tarikh sahi
    /// format mein aur pehli upload se pehle na ho.</summary>
    public static DateOnly RequireUploadDate(string? text,
        DateOnly today)
    {
        if (!TryParseDate(text, out var date))
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Upload tarikh is tarah likhein: 2027-01-10 " +
                "(saal-mahina-din).");
        var first = FirstUploadDate(today);
        if (date < first)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Uploading aaj se " + FirstUploadAfterDays +
                " din baad start hai — pehli upload tarikh " +
                DateFolderName(first) + " hai, us se pehle " +
                "upload schedule nahi hoga. Video upload se " +
                ProductionBeforeUploadDays +
                " din pehle banna start hogi (" +
                DateFolderName(ProductionDate(date)) + ").");
        return date;
    }

    // ---------- folder tartib: Channel / tarikh / material ----

    /// <summary>Channel folder: &lt;root&gt;/Channel Naam</summary>
    public static string ChannelFolderPath(string root,
        string channelName) =>
        Path.Combine(root, ChannelRules.FolderName(channelName));

    /// <summary>Tarikh folder: Channel Naam/2027-01-10</summary>
    public static string DateFolderPath(string root,
        string channelName, DateOnly uploadDate) =>
        Path.Combine(ChannelFolderPath(root, channelName),
            DateFolderName(uploadDate));

    /// <summary>Drive par bhi yahi rasta (naam wala): 
    /// "Channel Naam/2027-01-10".</summary>
    public static string DriveDateFolderPath(string channelName,
        DateOnly uploadDate) =>
        ChannelRules.FolderName(channelName) + "/" +
        DateFolderName(uploadDate);

    /// <summary>Tarikh folder ke andar material ki jagahen:
    /// video, script, title, caption, thumbnail, clips folder.
    /// Sab isi video ka material, ek hi tarikh folder mein.</summary>
    public static IReadOnlyDictionary<string, string> MaterialPaths(
        string dateFolderPath) => new Dictionary<string, string>
    {
        ["videoFolder"] = dateFolderPath,
        ["script"] = Path.Combine(dateFolderPath, "script.txt"),
        ["title"] = Path.Combine(dateFolderPath, "title.txt"),
        ["caption"] = Path.Combine(dateFolderPath, "caption.txt"),
        ["thumbnail"] = Path.Combine(dateFolderPath, "thumbnail.jpg"),
        ["clipsFolder"] = Path.Combine(dateFolderPath, "clips"),
    };

    /// <summary>
    /// Save path isi channel ki isi tarikh folder mein hai ya
    /// nahi: rastay mein "Channel Naam" ke foran baad tarikh
    /// folder aana chahiye (PC path ho ya Drive rasta). Galat
    /// channel ya galat tarikh = mix, rok.
    /// </summary>
    public static bool IsPathInChannelDateFolder(string? path,
        string channelName, DateOnly uploadDate)
    {
        var folder = ChannelRules.FolderName(channelName);
        var dateFolder = DateFolderName(uploadDate);
        var segments = (path ?? "")
            .Split(new[] { '/', '\\' },
                StringSplitOptions.RemoveEmptyEntries)
            .Select(seg => seg.Trim()).ToArray();
        for (var i = 0; i + 1 < segments.Length; i++)
            if (string.Equals(segments[i], folder,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[i + 1], dateFolder,
                    StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static AgentException WrongDateFolder(
        string channelName, DateOnly uploadDate, string? path) =>
        new(ErrorCodes.ChannelMismatch,
            "Rok diya: save folder channel \"" + channelName +
            "\" ki tarikh " + DateFolderName(uploadDate) +
            " wala nahi lagta (" + (path ?? "") + "). Tartib " +
            "yahi hai: \"" + ChannelRules.FolderName(channelName) +
            "/" + DateFolderName(uploadDate) +
            "\" — video aur us ka material (script/title/" +
            "caption/thumbnail/clips) isi tarikh folder mein " +
            "save hoga, Drive ho ya PC. Galat channel/tarikh " +
            "folder mein save mana hai (mix nahi hoga).");
}

/// <summary>Calendar ki ek video: kis channel, kis tarikh
/// upload, kab banna start, halat tayyar/ban rahi/baqi.</summary>
public sealed record ChannelCalendarEntry(
    string ChannelId, string ChannelName,
    string AvatarInitial, string AvatarColorHex,
    string UploadDate, string ProductionDate,
    string VideoTitle, string Status, string StatusLabel,
    string DateFolderName, string DriveDateFolderPath,
    string TaskId)
{
    public const string Ready = "tayyar";
    public const string InProgress = "ban-rahi";
    public const string Remaining = "baqi";
}

/// <summary>Calendar ka ek din: us tarikh sab channels ki
/// uploads (dictionary tartib), kitni tayyar/baqi.</summary>
public sealed record ChannelCalendarDay(
    string UploadDate, string ProductionDate,
    List<ChannelCalendarEntry> Entries,
    int ReadyCount, int RemainingCount);

public static class ChannelCalendar
{
    /// <summary>Task ki halat calendar alfaaz mein.</summary>
    public static string StatusFor(TaskRecord task)
    {
        if (task.Status == TaskStatuses.Completed ||
            task.Steps.Any(s =>
                s.CommandType == "pipeline.deliver" &&
                s.Status == StepStatuses.Done))
            return ChannelCalendarEntry.Ready;
        if (task.Status == TaskStatuses.Active)
            return ChannelCalendarEntry.InProgress;
        return ChannelCalendarEntry.Remaining;
    }

    public static string StatusLabel(string status) => status switch
    {
        ChannelCalendarEntry.Ready => "Tayyar hai",
        ChannelCalendarEntry.InProgress => "Ban rahi hai",
        _ => "Baqi hai",
    };

    /// <summary>
    /// Calendar banao: schedule shuda pipeline videos tarikh
    /// ke hisaab se, har din ke andar channels dictionary
    /// tartib mein. Bina upload tarikh walay purane kaam
    /// calendar mein nahi aate (un ki tarikh maloom nahi).
    /// </summary>
    public static List<ChannelCalendarDay> Build(
        IEnumerable<TaskRecord> tasks,
        DateOnly? fromUploadDate = null,
        DateOnly? toUploadDate = null)
    {
        var entries = new List<ChannelCalendarEntry>();
        foreach (var task in tasks)
        {
            if (task.ChannelId.Length == 0 ||
                !ChannelSchedule.TryParseDate(task.UploadDate,
                    out var upload))
                continue;
            if (fromUploadDate is not null &&
                upload < fromUploadDate.Value) continue;
            if (toUploadDate is not null &&
                upload > toUploadDate.Value) continue;
            var status = StatusFor(task);
            entries.Add(new ChannelCalendarEntry(
                task.ChannelId, task.ChannelName,
                ChannelRules.AvatarInitial(task.ChannelName),
                ChannelRules.AvatarColorHex(task.ChannelName),
                ChannelSchedule.DateFolderName(upload),
                ChannelSchedule.DateFolderName(
                    ChannelSchedule.ProductionDate(upload)),
                task.Title, status, StatusLabel(status),
                ChannelSchedule.DateFolderName(upload),
                ChannelSchedule.DriveDateFolderPath(
                    task.ChannelName, upload),
                task.TaskId));
        }
        return entries
            .GroupBy(e => e.UploadDate)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var day = g
                    .OrderBy(e => e.ChannelName,
                        DictionaryOrder.Comparer)
                    .ThenBy(e => e.VideoTitle,
                        DictionaryOrder.Comparer)
                    .ToList();
                var ready = day.Count(e =>
                    e.Status == ChannelCalendarEntry.Ready);
                return new ChannelCalendarDay(
                    g.Key,
                    day[0].ProductionDate,
                    day, ready, day.Count - ready);
            })
            .ToList();
    }

    /// <summary>
    /// Ek production din ka kaam: is tarikh jin videos ka
    /// banna start hai (upload = production + 10), sab
    /// channels ki — dictionary tartib mein, har ek apni
    /// channel/tarikh folder mein, koi mix nahi.
    /// </summary>
    public static List<ChannelCalendarEntry> ProductionPlan(
        IEnumerable<TaskRecord> tasks, DateOnly productionDate)
    {
        var upload = productionDate.AddDays(
            ChannelSchedule.ProductionBeforeUploadDays);
        return Build(tasks, upload, upload)
            .SelectMany(d => d.Entries)
            .ToList();
    }
}
