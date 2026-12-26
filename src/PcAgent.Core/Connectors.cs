namespace PcAgent.Core;

/// <summary>
/// Connector catalog (v0.6.7, user order: "Muse ki tarha connectors
/// add karo — cloud AI (Claude), ChatGPT, Canva, jo jo video poori
/// karne mein madad de sab").
///
/// Har connector ka ek saaf maqsad hai aur jo cheez jis maqsad ke
/// liye connect ho, woh kaam wahi se hota hai:
///   script/title/description prompts = Claude (cloud AI),
///   thumbnail = ChatGPT (Canva design ke liye doosra rasta),
///   voice = AnyVoiceLab (free) / ElevenLabs (paid option),
///   music = Suno/Udio,
///   stock = Pexels/Pixabay, edit = CapCut,
///   upload = YouTube/Facebook, save = Google Drive.
///
/// Hifazat: login hamesha user khud browser/app mein karta hai —
/// agent password/OTP kabhi nahi dalti. API key sirf PC par secure
/// entry se; koi secret plain store nahi hota (registry mein sirf
/// label, masked account, halat). Zero-budget default: free pehle,
/// paid/credits par pehle kharcha dikha kar approval lazmi.
/// </summary>
public static class ConnectorPurposes
{
    public const string Script = "script";
    public const string Title = "title";
    public const string Description = "description";
    public const string Thumbnail = "thumbnail";
    public const string Image = "image";
    public const string Design = "design";
    public const string Voice = "voice";
    public const string Music = "music";
    public const string Stock = "stock";
    public const string Clips = "clips";
    public const string Edit = "edit";
    public const string Upload = "upload";
    public const string Storage = "storage";
    public const string Research = "research";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Script, Title, Description, Thumbnail, Image, Design, Voice,
        Music, Stock, Clips, Edit, Upload, Storage, Research,
    };

    /// <summary>Roman Urdu label har maqsad ka (app card par).</summary>
    public static string Label(string purpose) => purpose switch
    {
        Script => "Script",
        Title => "Title",
        Description => "Description",
        Thumbnail => "Thumbnail",
        Image => "Images",
        Design => "Design",
        Voice => "Voice",
        Music => "Music",
        Stock => "Stock video/photo",
        Clips => "Clips",
        Edit => "Video edit",
        Upload => "Upload",
        Storage => "Save / backup",
        Research => "Research",
        _ => purpose,
    };
}

/// <summary>Ek catalog connector: maqsad, connect tareeqa, kharcha.</summary>
public sealed record ConnectorCatalogEntry(
    string Platform,
    string Name,
    string[] Purposes,
    string ConnectMethod,   // ConnectorLoginRoutes.*
    string CostTier,        // ZeroCostPolicy.*
    string CostNote,        // Roman Urdu, saaf free/paid
    string ConnectUrl,      // browser login page (https)
    string PurposeNote);    // Roman Urdu: yeh kis kaam aayega

public static class ConnectorCatalog
{
    private static ConnectorCatalogEntry E(string platform, string name,
        string[] purposes, string method, string tier, string costNote,
        string url, string purposeNote) =>
        new(platform, name, purposes, method, tier, costNote, url,
            purposeNote);

    /// <summary>Dictionary tartib mein (v0.6.1 rule: har list).</summary>
    public static readonly ConnectorCatalogEntry[] All =
    {
        E(ConnectorPlatforms.AnyVoiceLab, "AnyVoiceLab",
            new[] { ConnectorPurposes.Voice },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free long-form TTS: 50,000 characters, login nahi. " +
            "DHYAN terms (check 2026-12-26): Free plan par " +
            "commercial use mana hai — YouTube monetization/" +
            "ads/business ke liye site ka Premium lazmi hai.",
            "https://anyvoicelab.com/long-form-text-to-speech-converter/",
            "Lambi script ki voice banana (har channel ki apni " +
            "voice select)."),
        E(ConnectorPlatforms.Canva, "Canva",
            new[] { ConnectorPurposes.Thumbnail, ConnectorPurposes.Design,
                    ConnectorPurposes.Image },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free plan hai; Pro paid hai — paid pehle approval se.",
            "https://www.canva.com/login",
            "Thumbnail aur design banana (template se)."),
        E(ConnectorPlatforms.CapCut, "CapCut",
            new[] { ConnectorPurposes.Edit, ConnectorPurposes.Clips },
            ConnectorLoginRoutes.DesktopApp, ZeroCostPolicy.Free,
            "PC par free hai; kuch effects/credits paid ho sakte hain.",
            "https://www.capcut.com/",
            "Video edit, animation, effect aur export."),
        E(ConnectorPlatforms.ChatGpt, "ChatGPT",
            new[] { ConnectorPurposes.Thumbnail, ConnectorPurposes.Image,
                    ConnectorPurposes.Script },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free plan hai; Plus paid hai — paid pehle approval se.",
            "https://chatgpt.com/",
            "Thumbnail image banana (pipeline mein thumbnail yahin se)."),
        E(ConnectorPlatforms.Claude, "Claude (Cloud AI)",
            new[] { ConnectorPurposes.Script, ConnectorPurposes.Title,
                    ConnectorPurposes.Description,
                    ConnectorPurposes.Research },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free plan hai; Pro paid hai — paid pehle approval se.",
            "https://claude.ai/login",
            "Long video/channel ki script, title, description aur " +
            "thumbnail prompt — cloud AI se."),
        E(ConnectorPlatforms.ElevenLabs, "ElevenLabs",
            new[] { ConnectorPurposes.Voice },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Credits,
            "Credits wala hai; free plan commercial kaam ke liye nahi. " +
            "Kharch se pehle approval lazmi.",
            "https://elevenlabs.io/app/sign-in",
            "Script ki voice banana."),
        E(ConnectorPlatforms.Facebook, "Facebook",
            new[] { ConnectorPurposes.Upload },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free hai.",
            "https://www.facebook.com/login",
            "Page/profile par video upload (access dena mana hai)."),
        E(ConnectorPlatforms.Gemini, "Gemini",
            new[] { ConnectorPurposes.Script, ConnectorPurposes.Image,
                    ConnectorPurposes.Research },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free plan hai; Advanced paid hai — paid pehle approval se.",
            "https://gemini.google.com/",
            "Script/research aur images mein doosri madad."),
        E(ConnectorPlatforms.GoogleDrive, "Google Drive",
            new[] { ConnectorPurposes.Storage },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free jagah milti hai; zyada jagah paid hai.",
            "https://drive.google.com/",
            "Video/files save aur backup."),
        E(ConnectorPlatforms.Ideogram, "Ideogram",
            new[] { ConnectorPurposes.Thumbnail, ConnectorPurposes.Image },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Credits,
            "Free credits milte hain, phir paid — kharch se pehle approval.",
            "https://ideogram.ai/login",
            "Text wala thumbnail/image banana."),
        E(ConnectorPlatforms.Leonardo, "Leonardo",
            new[] { ConnectorPurposes.Thumbnail, ConnectorPurposes.Image },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Credits,
            "Free credits milte hain, phir paid — kharch se pehle approval.",
            "https://app.leonardo.ai/auth/login",
            "Thumbnail/scene images banana."),
        E(ConnectorPlatforms.Pexels, "Pexels",
            new[] { ConnectorPurposes.Stock },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free stock hai (license check karke use karein).",
            "https://www.pexels.com/login/",
            "Free stock video/photo lena."),
        E(ConnectorPlatforms.Pixabay, "Pixabay",
            new[] { ConnectorPurposes.Stock, ConnectorPurposes.Music },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free stock hai (license check karke use karein).",
            "https://pixabay.com/accounts/login/",
            "Free stock video/photo aur music lena."),
        E(ConnectorPlatforms.Suno, "Suno",
            new[] { ConnectorPurposes.Music },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Credits,
            "Free credits milte hain, phir paid — kharch se pehle approval.",
            "https://suno.com/",
            "Video ke liye music banana."),
        E(ConnectorPlatforms.Udio, "Udio",
            new[] { ConnectorPurposes.Music },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Credits,
            "Free credits milte hain, phir paid — kharch se pehle approval.",
            "https://www.udio.com/",
            "Video ke liye music banana (doosra rasta)."),
        E(ConnectorPlatforms.YouTube, "YouTube",
            new[] { ConnectorPurposes.Upload, ConnectorPurposes.Research },
            ConnectorLoginRoutes.BrowserProfile, ZeroCostPolicy.Free,
            "Free hai.",
            "https://www.youtube.com/",
            "Channel par video upload aur competitor research."),
    };

    public static ConnectorCatalogEntry? Find(string? platform) =>
        All.FirstOrDefault(e => string.Equals(e.Platform,
            (platform ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsCatalogPlatform(string? platform) =>
        Find(platform) is not null;

    /// <summary>
    /// Pipeline mein har maqsad ka pehla connector (user rule: jo
    /// cheez jis maqsad ke liye connect ho woh kaam wahi se).
    /// Thumbnail pipeline mein sirf ChatGPT (purana locked rule);
    /// Canva/Ideogram/Leonardo alag design kaam ke liye hain.
    /// </summary>
    public static readonly (string Purpose, string[] Platforms)[] PipelinePlan =
    {
        (ConnectorPurposes.Research,
            new[] { ConnectorPlatforms.Claude, ConnectorPlatforms.YouTube }),
        (ConnectorPurposes.Script,
            new[] { ConnectorPlatforms.Claude, ConnectorPlatforms.Gemini,
                    ConnectorPlatforms.ChatGpt }),
        (ConnectorPurposes.Title,
            new[] { ConnectorPlatforms.Claude }),
        (ConnectorPurposes.Description,
            new[] { ConnectorPlatforms.Claude }),
        (ConnectorPurposes.Thumbnail,
            new[] { ConnectorPlatforms.ChatGpt }),
        (ConnectorPurposes.Design,
            new[] { ConnectorPlatforms.Canva, ConnectorPlatforms.Ideogram,
                    ConnectorPlatforms.Leonardo }),
        (ConnectorPurposes.Clips,
            new[] { ConnectorPlatforms.ClipGenerator,
                    ConnectorPlatforms.CapCut }),
        (ConnectorPurposes.Stock,
            new[] { ConnectorPlatforms.Pexels, ConnectorPlatforms.Pixabay }),
        (ConnectorPurposes.Voice,
            new[] { ConnectorPlatforms.AnyVoiceLab,
                    ConnectorPlatforms.ElevenLabs }),
        (ConnectorPurposes.Music,
            new[] { ConnectorPlatforms.Suno, ConnectorPlatforms.Udio,
                    ConnectorPlatforms.Pixabay }),
        (ConnectorPurposes.Edit,
            new[] { ConnectorPlatforms.CapCut }),
        (ConnectorPurposes.Upload,
            new[] { ConnectorPlatforms.YouTube,
                    ConnectorPlatforms.Facebook }),
        (ConnectorPurposes.Storage,
            new[] { ConnectorPlatforms.GoogleDrive }),
    };

    public static string[] PlatformsForPurpose(string purpose) =>
        PipelinePlan.FirstOrDefault(p => string.Equals(p.Purpose,
            (purpose ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            .Platforms ?? Array.Empty<string>();

    /// <summary>
    /// Maqsad ke liye connector chunna — SIRF is channel ke
    /// connectors mein se (v0.7.2: doosre channel ka connector
    /// galti se kabhi nahi). Pehle connect shuda free, phir
    /// connect shuda paid (approval gate alag), warna catalog
    /// ka pehla naam + needsConnect (user pehle isi channel mein
    /// connect karega).
    /// </summary>
    public static ConnectorChoice ChooseForPurpose(string purpose,
        IEnumerable<ConnectorRecord> registered, ChannelRecord channel)
    {
        var platforms = PlatformsForPurpose(purpose);
        var records = registered.Where(r => string.Equals(
            r.ChannelId, channel.ChannelId,
            StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var pass in new[] { 0, 1 })
        {
            foreach (var platform in platforms)
            {
                var record = records.FirstOrDefault(r =>
                    string.Equals(r.Platform, platform,
                        StringComparison.OrdinalIgnoreCase) && r.Connected);
                if (record is null) continue;
                var paid = ZeroCostPolicy.CostsMoney(record.CostTier);
                if (pass == 0 && paid) continue;
                return new ConnectorChoice(purpose, platform,
                    record.ConnectorId, Connected: true,
                    NeedsApproval: paid,
                    Note: "Channel \"" + channel.Name + "\" ka " +
                          "connector hai. " + (paid
                        ? "Yeh paid/credits wala hai — kharch se pehle " +
                          "approval lazmi hai."
                        : "Kharcha: 0 (free)."),
                    ChannelId: channel.ChannelId,
                    ChannelName: channel.Name);
            }
        }
        var first = platforms.FirstOrDefault() ?? "";
        var entry = Find(first);
        return new ConnectorChoice(purpose, first, null,
            Connected: false,
            NeedsApproval: entry is not null &&
                           ZeroCostPolicy.CostsMoney(entry.CostTier),
            Note: first.Length == 0
                ? "Is maqsad ka koi connector catalog mein nahi hai."
                : "Channel \"" + channel.Name + "\" mein pehle " +
                  (entry?.Name ?? first) + " connect karein " +
                  "(Connectors page par yahi channel chun kar, " +
                  "login aap khud). Doosre channel ka connector " +
                  "nahi liya jayega.",
            ChannelId: channel.ChannelId,
            ChannelName: channel.Name);
    }
}

public sealed record ConnectorChoice(
    string Purpose, string Platform, string? ConnectorId,
    bool Connected, bool NeedsApproval, string Note,
    string ChannelId = "", string ChannelName = "");

/// <summary>Catalog + registry mili hui halat (app card / command).</summary>
public sealed record ConnectorStatus(
    string Platform, string Name, string[] Purposes,
    string[] PurposeLabels, string ConnectMethod, string CostTier,
    string CostNote, string ConnectUrl, string PurposeNote,
    bool Connected, string? ConnectorId, string AccountLabelMasked,
    string LastTestedAtUtc, string LastTestResult,
    string ChannelId = "", string ChannelName = "");
