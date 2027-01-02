namespace PcAgent.Core;

/// <summary>
/// v0.2.0 design system constants shared by the WinForms UI and tests.
/// Pure data/logic (no WinForms) so layout rules are unit-testable on any OS:
/// sidebar navigation sections, palette, and the guarantee that content
/// width stays usable (nothing cut off) at 100%/125%/150% display scaling.
/// </summary>
public static class UiLayout
{
    public const int SidebarWidth = 260;
    // v0.3.2 responsive auto-fit (user: "koi bi screen ho auto screen
    // ky mutabik set ho jay"): chhoti window par icon-only sidebar,
    // darmiyani/bari par poora labels wala, ultrawide par content cap
    // centered. Breakpoint physical width par hai taake 1920x1080 har
    // scaling (100/125/150%) par full rahe, 1366/1280/aadhi-snap
    // icon-only ho jaye; logical guard bohat zyada scaling par bhi
    // content ko usable rakhta hai.
    public const int CompactSidebarWidth = 76;
    public const int FullSidebarMinPhysicalWidth = 1500;
    public const int FullSidebarMinLogicalWidth = 1000;
    public const int ContentPadding = 28;
    public const int CompactContentPadding = 16;
    public const int NarrowContentPadding = 12;
    public const int CardPadding = 18;
    public const int CompactCardPadding = 16;
    // Aadhi screen snap (1366/2=683, 1920/2=960) bhi chalni chahiye,
    // is liye minimum chhota hai; content scroll hota hai, kata nahi.
    public const int MinWindowWidth = 640;
    public const int MinWindowHeight = 520;
    public const int DefaultWindowWidth = 1280;
    public const int DefaultWindowHeight = 820;
    public const int HeaderHeight = 64; // v0.7.0 Muse halka header
    public const int NavItemHeight = 40;
    public const int NavIconSize = 20;
    public const int ButtonRadius = 14;
    public const int CardRadius = 18;
    public const int SpacingUnit = 8; // 8px spacing grid
    // Typography scale (pt): page 21 / card 14 / body 10.5 / muted 10
    public const double PageTitlePt = 21;
    public const double CardTitlePt = 14;
    public const double BodyPt = 10.5;
    public const double CompactPageTitlePt = 17;
    public const double MinBodyPt = 10; // parhna asaan, is se chhota nahi
    public const int PrimaryButtonHeight = 42;
    public const int StopButtonHeight = 48;
    // World-reference patterns (2026-12-24, patterns only — no copied
    // art/branding): TeamViewer/RustDesk-style device identity hero card
    // first on Home, one clear primary action, uncrowded; ChatGPT/Claude
    // desktop-agent style clean chat thread + live step list in plain
    // words with stop at every checkpoint; Windows 11 Settings/Linear
    // left nav + cards + 8px grid (already above).
    public const int HeroCardHeight = 172;
    public const int QuickActionCardHeight = 76;
    public const int QuickActionColumns = 2;
    public const int StepRowHeight = 46;
    public const int MaxLiveSteps = 8;
    public const int ComposerHeight = 84; // v0.7.0 gol composer box
    public const int ComposerRadius = 24;
    public const int NewChatHeight = 40;
    public const int ProfileRowHeight = 48;
    // v0.8.0 same-to-same Muse: sidebar mein search + chats list,
    // chat message par copy/edit action, settings Muse-jaisi rows.
    public const int SidebarSearchHeight = 40;
    public const int SidebarChatRowHeight = 36;
    public const int SidebarChatsHeadingHeight = 28;
    public const int MessageActionHeight = 32;
    public const int SettingsRowHeight = 56;
    public const int SettingsRowRadius = 12;
    public const int ChatColumnMaxWidth = 820;
    public const int BubbleMaxWidthPercent = 72;
    public const int BubbleRadius = 18;
    // Content-side best design (2026-12-24, sidebar unchanged): content
    // column capped + centered so cards never stretch absurdly wide,
    // icon-tile card headers, status tiles, button hierarchy, switches.
    public const int ContentMaxWidth = 1280;
    public const int InputHeight = 40;
    public const int CardHeaderIconTile = 40;
    public const int StatusTileHeight = 76;
    // v0.7.6 live health best design: har cheez (CPU/RAM/Disk/GPU/
    // Temperature) ka apna gol card — bara number, chhota graph,
    // naram rang sirf halat par. Ek laal line + uljha graph khatam.
    public const int LiveMetricCardHeight = 140;
    public const int LiveMetricCardRadius = 16;
    public const int LiveMetricGap = 10;
    public const int LiveMetricValuePt = 21;
    public const int ClosedAppRowHeight = 56;

    // v0.9.0 Muse web layout same-to-same (user screenshots):
    // bayein patli icon rail, upar back + chat naam wala gol pill,
    // darmiyan bari chat, dayein avatar/status/Today panel, aur
    // Settings darmiyan modal mein (bayein list, dayein content).
    // area E (v0.13.2 saboot, 1920x1080 150% = 1280 logical):
    // rail par icon ke neeche chhota label bhi hai, is liye rail
    // 72 chauri; right panel 312 taake Kaam/Health/Log tab aur
    // Today/Kharcha scrollbar ke saath bhi kata na ho; Settings
    // modal 980x600, list 228 — content ko 752 milte hain, Relay
    // URL/Pair/Login/Update poora dikhta hai aur modal ka neeche
    // wala hissa status patti ke peeche nahi chhupta.
    public const int RailWidth = 72;
    public const int RailButtonSize = 64;
    public const int RailButtonHeight = 50;
    public const int RailIconSize = 20;
    public const double RailLabelPt = 7.5;
    public const int RailBrandHeight = 52;
    public const int RailBottomHeight = 112;
    public const int RightPanelWidth = 312;
    public const int RightPanelMinLogicalWidth = 1150;
    public const int RightPanelPadding = 16;
    public const int RightAvatarSize = 72;
    public const int HeaderPillHeight = 38;
    public const int SettingsModalWidth = 980;
    public const int SettingsModalHeight = 600;
    public const int SettingsListWidth = 228;
    public const int SettingsMenuRowHeight = 38;
    /// <summary>Ek wheel notch par page kitna logical px chale:
    /// beech walay card (GPU) par rukna asaan, top-se-bottom jump
    /// nahi (area E Settings scroll saboot).</summary>
    public const int ScrollStepLogical = 72;

    /// <summary>Rail ke icon Muse web wali tartib mein:
    /// (id, icon, label, section). Har icon asal page kholta hai;
    /// search/add/download/menu ke apne asal kaam hain (section
    /// khali = khaas action).</summary>
    public static readonly (string Id, string Icon, string Label,
        string Section, string Short)[] RailItems =
    {
        ("chat", "chats", "Chats", "chats", "Chats"),
        ("search", "search", "Chats search karo", "chats", "Search"),
        ("spaces", "book", "Home / Spaces", "home", "Home"),
        ("ideas", "bulb", "Khyal / Ideas", "khyal", "Khyal"),
        ("tasks", "tasks", "Kaam / Tasks", "kaam", "Kaam"),
        ("connectors", "grid", "Connectors", "connectors", "Connect"),
        ("goals", "target", "Goals", "chats", "Goals"),
        ("library", "log", "Activity Log / Library", "log", "Log"),
        ("add", "plus", "New chat", "", "New"),
        ("download", "download", "Update check karo", "", "Update"),
        ("menu", "menu", "Settings", "", "Settings"),
    };

    /// <summary>Settings modal ki bayein list Muse web wali
    /// tartib/naamon mein; PC Agent ka asal kaam inhi jagahon par
    /// map hai. Section khali = modal ke andar khaas panel.</summary>
    public static readonly (string Id, string Label, string Icon,
        string Section)[] SettingsMenuItems =
    {
        ("general", "General", "settings", "settings"),
        ("browser", "Browser", "browser", ""),
        ("connectors", "Connectors", "plug", "connectors"),
        ("wallet", "Wallet", "wallet", ""),
        ("secure", "Secure store", "security", "login"),
        ("permissions", "Permissions", "ijazat", "ijazat"),
        ("messaging", "Messaging channels", "chats", "chats"),
        ("devices", "Devices", "pairing", "pairing"),
        ("data", "Data controls", "data", "khyal"),
        ("help", "Help & support", "help", ""),
        ("legal", "Legal info", "legal", ""),
    };

    /// <summary>Ek window size par Muse shell ka hisaab (logical
    /// px): rail hamesha, right panel sirf chauri window par,
    /// darmiyan chat ko baaki saari jagah — kata kabhi nahi.</summary>
    public readonly record struct ShellLayout(
        int RailLogical, bool RightPanelVisible,
        int RightPanelLogical, int CenterLogical);

    public static ShellLayout ShellLayoutFor(int clientWidthPx,
        double dpiScale)
    {
        var scale = Math.Clamp(dpiScale, 0.75, 3.0);
        var logicalW = (int)Math.Round(clientWidthPx / scale);
        var right = logicalW >= RightPanelMinLogicalWidth;
        var rightW = right ? RightPanelWidth : 0;
        return new ShellLayout(RailWidth, right, rightW,
            Math.Max(0, logicalW - RailWidth - rightW));
    }

    /// <summary>Settings modal ka size: bari window par 920x640,
    /// chhoti par kinaron se 24px saans ke saath andar fit —
    /// 150% scaling par bhi kata nahi.</summary>
    public static (int Width, int Height) SettingsModalSizeFor(
        int clientWidthPx, int clientHeightPx, double dpiScale)
    {
        var scale = Math.Clamp(dpiScale, 0.75, 3.0);
        var logicalW = clientWidthPx / scale;
        var logicalH = clientHeightPx / scale;
        return ((int)Math.Max(320,
                    Math.Min(SettingsModalWidth, logicalW - 48)),
            (int)Math.Max(320,
                Math.Min(SettingsModalHeight, logicalH - 48)));
    }

    /// <summary>Rail fit (logical): brand + nav buttons (icon +
    /// label) + neeche STOP/Settings sab window height ke andar,
    /// 150% par bhi Settings icon kata nahi. Tang height par
    /// button chhota hota hai, 40 se kam nahi.</summary>
    public readonly record struct RailFitLayout(
        int BrandHeight, int ButtonHeight, int ButtonMargin,
        int BottomHeight, bool AllFit);

    public static RailFitLayout RailFit(int clientHeightPx,
        double dpiScale, int navCount = 10)
    {
        var scale = Math.Clamp(dpiScale, 0.75, 3.0);
        var budget = clientHeightPx / scale;
        var avail = budget - RailBrandHeight - RailBottomHeight;
        var per = navCount > 0 ? avail / navCount : RailButtonHeight;
        var button = (int)Math.Clamp(Math.Floor(per) - 4, 40,
            RailButtonHeight);
        var allFit = navCount * (button + 4) <= avail + 0.5;
        return new RailFitLayout(RailBrandHeight, button, 2,
            RailBottomHeight, allFit);
    }

    /// <summary>Center column ka asal stack (logical): shell
    /// center minus page padding. Purana hisaab 260 sidebar farz
    /// karta tha, is liye grids asal jagah se zyada chaure bante
    /// thay (Health 2x2 khali, live cards 3+2 kata).</summary>
    public static int CenterStackLogical(int clientWidthPx,
        double dpiScale)
    {
        var shell = ShellLayoutFor(clientWidthPx, dpiScale);
        var pad = shell.CenterLogical >= 860 ? 24
            : shell.CenterLogical >= 640 ? 16 : 12;
        return Math.Max(0, shell.CenterLogical - pad * 2);
    }

    /// <summary>Settings modal ke andar page stack (logical):
    /// modal minus list minus page padding — grids isi chauraai
    /// par bichhte hain, center wali chauraai par nahi.</summary>
    public static int SettingsStackLogical(int clientWidthPx,
        int clientHeightPx, double dpiScale)
    {
        var (mw, _) = SettingsModalSizeFor(clientWidthPx,
            clientHeightPx, dpiScale);
        var content = Math.Max(0, mw - SettingsListWidth);
        var pad = content >= 860 ? 24 : content >= 640 ? 16 : 12;
        return Math.Max(0, content - pad * 2);
    }

    /// <summary>Settings bayein list ki kul height (logical):
    /// heading + saari rows + Log out + padding modal height ke
    /// andar — Help &amp; support / Log out kata nahi.</summary>
    public static int SettingsMenuTotalHeight(int itemCount) =>
        42 + itemCount * (SettingsMenuRowHeight + 4) +
        SettingsMenuRowHeight + 28;

    /// <summary>Right panel content chauraai (logical):
    /// padding aur scrollbar dono gina hua — Today row aur
    /// Kharcha wali line dayein se kati nahi.</summary>
    public static int RightPanelContentLogical(
        int scrollbarLogical = 17) =>
        RightPanelWidth - RightPanelPadding * 2 -
        Math.Max(0, scrollbarLogical);

    /// <summary>Status tiles kitne column mein (asal stack par):
    /// Health ke chaaron ek row mein jab jagah ho, khali aadhe
    /// card nahi; tang par 2/1, kata kabhi nahi.</summary>
    public static int TileColumnsFor(int stackLogical,
        int tileCount) =>
        Math.Clamp(stackLogical / 190, 1,
            Math.Max(1, Math.Min(4, tileCount)));

    public static int QuickColumnsFor(int stackLogical) =>
        stackLogical >= 460 ? 2 : 1;

    public static int ButtonColumnsFor(int stackLogical) =>
        stackLogical >= 700 ? 3
        : stackLogical >= 460 ? 2 : 1;

    /// <summary>Live metric cards kitne column mein (card inner
    /// chauraai par): 150% center mein paanchon ek row — GPU/
    /// TEMP bhi saamne, detail wrap hoti hai kata nahi; tang
    /// par 3+2 / 2 / 1.</summary>
    public static int LiveMetricColumns(int cardInnerLogical) =>
        cardInnerLogical >= 740 ? 5
        : cardInnerLogical >= 440 ? 3
        : cardInnerLogical >= 290 ? 2 : 1;
    public const int StatusTileColumns = 4;
    public const int NumberInputWidth = 140;
    public const int SaveButtonWidth = 220;
    public const int SecondaryButtonHeight = 38;
    public const int DangerButtonHeight = 38;
    public const int ToggleSwitchWidth = 44;
    public const int ToggleSwitchHeight = 26;
    public const int TaskCardHeight = 76;
    public const int ProgressBarHeight = 8;
    // Har page ka rang-daar hero banner (2026-12-24, user: "koi degine
    // nhi dya hy un mein" — har page par design nazar aana chahiye, sirf
    // Home par nahi). Sidebar unchanged.
    public const int PageHeroHeight = 88;
    public const int PageHeroIconTile = 48;
    public const int CardAccentWidth = 5;

    // v0.4.1 paint/clipping fix (user video, 150% scaling): font pt
    // mein hota hai is liye DPI ke saath khud barta hai, lekin control
    // ki height/width logical reh jati thi — har title/label neeche
    // se kata. Ab har text control ki logical height font ki asal
    // line-height + padding se banti hai, aur MainForm poora control
    // tree DeviceDpi se manually scale karta hai (AutoScaleMode.Dpi
    // bounds scale nahi kar raha tha, sirf font barh raha tha).
    /// <summary>Segoe UI line height / em size (conservative).</summary>
    public const double LineHeightFactor = 1.42;

    /// <summary>Ek line ki asal pixel height: pt -> px (96dpi par
    /// pt*96/72) x line factor x DPI scale, hamesha upar round.</summary>
    public static int TextLineHeightPx(double pt, double dpiScale) =>
        (int)Math.Ceiling(pt * 96.0 / 72.0 * LineHeightFactor *
            Math.Clamp(dpiScale, 0.75, 3.0));

    /// <summary>Text control ki kam-az-kam height (physical px):
    /// lines x font line-height + padding (logical, scale ke saath).</summary>
    public static int MinTextHeightPx(double pt, double dpiScale,
        int lines = 1, int padLogical = 6) =>
        (int)Math.Ceiling((Math.Max(1, lines) * pt * 96.0 / 72.0 *
            LineHeightFactor + padLogical) *
            Math.Clamp(dpiScale, 0.75, 3.0));

    // Har text-bearing control ki logical height (96dpi design px).
    // Har ek apne font ki line-height + padding se barhi hai —
    // tests har scaling (100/125/150/175%) par yahi assert karte hain.
    public const int HeaderTitleHeight = 36;      // 15pt Muse header
    public const int HeaderSubtitleHeight = 24;   // 9.5pt
    public const int BrandHeight = 64; // v0.7.0 Muse logo+naam row
    public const int BrandTitleHeight = 32;       // 15pt Muse brand
    public const int BrandSubHeight = 24;         // 9.5pt
    public const int SidebarHintHeight = 24;      // 9pt x 1 line
    public const int SidebarBottomHeight = 222;
    // v0.8.1: floating gol button (56) + kinara margin (18) +
    // saans (18) — page ke neeche itni khali jagah taake aakhri
    // card/button orb ke neeche na dhake.
    public const int ContentBottomSafePadding = 92;
    public const int SidebarBottomCompactHeight = 140;
    public const int CardHeaderHeight = 72;
    public const int CardHeaderNoSubHeight = 52;
    public const int CardHeadingHeight = 38;      // 14pt
    public const int CardSubHeight = 30;          // 9.5pt
    public const int HeroDeviceHeight = 44;       // 22pt
    public const int HeroOnlineHeight = 28;       // 11.5pt
    public const int HeroMetaHeight = 28;         // 10pt
    public const int ChipHeight = 32;             // 9.5pt
    public const int CareTileHeight = 236;
    public const int FilterChipHeight = 38;       // 10pt
    public const int ToggleHeight = 40;           // 11pt
    public const int ListItemHeight = 36;         // 10.5pt
    public const int StepHeaderHeight = 60;
    public const int StepTitleHeight = 30;        // 12.5pt
    public const int StepSubHeight = 26;          // 9.5pt
    public const int PageHeroTitleHeight = 40;    // 17pt
    public const int PageHeroSubHeight = 28;      // 10.5pt
    public const int TileLabelHeight = 24;        // 8.5pt
    public const int TileValueHeight = 34;        // 13pt
    public const int QuickTitleHeight = 30;       // 12pt
    public const int QuickSubHeight = 26;         // 10pt
    public const int CareScoreHeight = 58;        // 34pt
    public const int DirectCodeHeight = 56;       // 24pt Consolas

    /// <summary>(naam, font pt, logical height, lines) — height-math
    /// test in sab ko har scaling par check karta hai.</summary>
    public static readonly (string Name, double Pt, int Height, int Lines)[]
        TextHeights =
    {
        ("header title", 15, HeaderTitleHeight, 1),
        ("header subtitle", 9.5, HeaderSubtitleHeight, 1),
        ("brand title", 13, BrandTitleHeight, 1),
        ("brand sub", 9.5, BrandSubHeight, 1),
        ("sidebar hint", 9, SidebarHintHeight, 1),
        ("nav item", 10.5, NavItemHeight, 1),
        ("chip", 9.5, ChipHeight, 1),
        ("card heading", 14, CardHeadingHeight, 1),
        ("card sub", 9.5, CardSubHeight, 1),
        ("hero device", 20, HeroDeviceHeight, 1),
        ("hero online", 11, HeroOnlineHeight, 1),
        ("hero meta", 10, HeroMetaHeight, 1),
        ("page hero title", 17, PageHeroTitleHeight, 1),
        ("page hero sub", 10.5, PageHeroSubHeight, 1),
        ("tile label", 8.5, TileLabelHeight, 1),
        ("tile value", 13, TileValueHeight, 1),
        ("quick title", 12, QuickTitleHeight, 1),
        ("quick sub", 10, QuickSubHeight, 1),
        ("primary button", 11, PrimaryButtonHeight, 1),
        ("secondary button", 11, SecondaryButtonHeight, 1),
        ("stop button", 14, StopButtonHeight, 1),
        ("input", 11, InputHeight, 1),
        ("step row", 11, StepRowHeight, 1),
        ("task card title", 11.5, TaskCardHeight, 2),
        ("filter chip", 10, FilterChipHeight, 1),
        ("toggle", 11, ToggleHeight, 1),
        ("list item", 10.5, ListItemHeight, 1),
        ("step title", 12.5, StepTitleHeight, 1),
        ("step sub", 9.5, StepSubHeight, 1),
        ("care score", 27, CareScoreHeight, 1),
        ("direct code", 24, DirectCodeHeight, 1),
        ("composer", 11, ComposerHeight, 2),
        ("new chat", 10.5, NewChatHeight, 1),
        ("profile row", 10.5, ProfileRowHeight, 1),
        ("sidebar search", 10.5, SidebarSearchHeight, 1),
        ("sidebar chat row", 10.5, SidebarChatRowHeight, 1),
        ("message action", 10, MessageActionHeight, 1),
        ("settings row", 10.5, SettingsRowHeight, 2),
    };

    // v0.5.1 video fix: tile ke andar text ki jagah font line-height
    // se banti hai; value khali/"—" ho to saaf "Maloom nahi".
    public const int TileTextTop = 50;
    public const int TileDetailLines = 3;
    public static string TileValueOrUnknown(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim() == "—"
            ? "Maloom nahi" : value.Trim();

    /// <summary>Pages pehle se background mein tayyar honay ki
    /// tartib (jo user pehle kholta hai woh pehle): click par page
    /// banana hi ghost/blank ki jad tha (v0.5.0 video, 7 second).
    /// v0.9.3: fresh open par sirf Chats banta hai (Muse layout),
    /// Home bhi ab isi list mein sab se pehle hai — pehle Home +
    /// Chats dono window se pehle bante thay, loading dair ki ek
    /// wajah yahi thi.</summary>
    public static readonly string[] PrebuildOrder =
    {
        "home", "ijazat", "khyal", "connectors", "login", "health",
        "security", "kaam", "chats", "settings", "pairing", "log",
    };

    // v0.9.3 fast open: window khulne ke foran baad prebuild UI
    // thread ko masroof kar deta tha (40ms par ek page + refresh)
    // — app khul kar bhi "loading" lagti thi. Ab pehla prebuild
    // window nazar aane ke kuch second baad, phir har page ke
    // darmiyan saans ki jagah; click par page waisay hi foran
    // ban jata hai agar prebuild wahan tak na pohncha ho.
    // v0.9.6 speed: pehle 2500+350/page se saaray page
    // ~7s mein tayyar hotay thay, jaldi click par page UI
    // thread par banta tha aur dair lagti thi. Ab 900ms
    // baad, 150ms saans — sab page ~3s mein tayyar, window
    // khulna phir bhi pehle (prebuild window ke baad hai).
    public const int PrebuildStartDelayMs = 900;
    public const int PrebuildIntervalMs = 150;
    /// <summary>Window nazar aane ke baad pehla data refresh +
    /// floating assistant: pehli paint ke baad, pehle nahi.</summary>
    public const int DeferredRefreshDelayMs = 40;
    /// <summary>Update check network ka kaam hai: window khulne
    /// ke kuch second baad, startup ke raaste mein kabhi nahi.</summary>
    public const int UpdateCheckDelayMs = 6000;
    /// <summary>Security (Defender/firewall/process) check bhi
    /// deferred: pehle window, phir check.</summary>
    public const int SecurityRefreshDelayMs = 4000;

    /// <summary>Sidebar fit hisaab (logical px): 12 nav items bina
    /// scroll fit hon (1080p 150% par bhi), STOP/ON hamesha alag
    /// saaf jagah par. Window chhoti ho to nav item chhota hota hai,
    /// 30 se kam nahi (us se neeche scroll majboori hai).</summary>
    public readonly record struct SidebarFitLayout(
        int BrandHeight, int NavItemHeight, int NavMargin,
        int BottomHeight, int StopHeight, int ReenableHeight,
        int HintHeight, bool AllFit,
        int SearchHeight = 0, int NewChatHostHeight = 0,
        int ProfileHeight = 0, int NavTopPadding = 8);

    public static SidebarFitLayout SidebarFit(int clientHeightPx,
        double dpiScale, int itemCount = 12, bool compact = false)
    {
        var scale = Math.Clamp(dpiScale, 0.75, 3.0);
        var budget = clientHeightPx / scale;
        // v0.8.1 user screenshot fix (1920x1080 150%, maximized
        // client ~1040px = ~693 logical): purana hisaab navHost
        // ki top padding aur bottom buttons ke margins ginna
        // bhool gaya tha, is liye Activity Log aadha kata tha aur
        // scroll karna parta tha. Ab har hissa asal margin/
        // padding samet gina jata hai: brand, New chat, search,
        // nav top padding, 12 nav, phir STOP/ON/profile bottom.
        // Tang height par brand/search/bottom chhote ho jate hain
        // taake nav hamesha bina scroll poora dikhe; chats list
        // nav ke neeche scroll hoti hai (Muse sidebar jaisi).
        var brand = budget < 620 ? 48 : budget < 760 ? 52 : BrandHeight;
        var newChat = budget < 620 ? 40 : budget < 760 ? 44
            : NewChatHeight + 8;
        var search = compact || budget < 620
            ? 0 : budget < 760 ? 40 : SidebarSearchHeight + 4;
        var stop = budget < 620 ? 44 : budget < 760 ? 48
            : StopButtonHeight;
        var reenable = budget < 620 ? 40 : budget < 760 ? 44
            : PrimaryButtonHeight;
        var profile = compact || budget < 620 ? 0
            : budget < 760 ? 44 : ProfileRowHeight;
        var hint = compact || budget < 760 ? 0 : SidebarHintHeight;
        var bottom = (budget < 760 ? 2 : 8) + stop + 6 + reenable +
            (hint > 0 ? 6 + hint : 0) +
            (profile > 0 ? 6 + profile : 0) +
            (budget < 760 ? 6 : 16);
        const int navTopPadding = 8;
        var navAvail = budget - brand - newChat - search - bottom -
            navTopPadding;
        var perItem = itemCount > 0 ? navAvail / itemCount : 44;
        var nav = (int)Math.Clamp(Math.Floor(perItem) - 2, 28, 44);
        var allFit = itemCount * (nav + 2) <= navAvail + 0.5;
        return new SidebarFitLayout(brand, nav, 1, bottom, stop,
            reenable, hint, allFit, search, newChat, profile,
            navTopPadding);
    }

    /// <summary>Har page ka hero: (id, icon, gradient-from, gradient-to).
    /// Home ka hero device card hai, baaki pages par yah banner aata hai.</summary>
    public static readonly (string Id, string Icon, string From, string To)[]
        PageHeroes =
    {
        ("pairing", "pairing", "#6366F1", "#8B5CF6"),
        ("otp", "login", "#0EA5E9", "#2563EB"),
        ("health", "health", "#10B981", "#0D9488"),
        ("khyal", "khyal", "#F59E0B", "#F97316"),
        ("ijazat", "ijazat", "#EC4899", "#DB2777"),
        ("connectors", "plug", "#8B5CF6", "#6366F1"),
        ("security", "security", "#EF4444", "#DC2626"),
        ("kaam", "kaam", "#06B6D4", "#0891B2"),
        ("chats", "chats", "#3B82F6", "#6366F1"),
        ("settings", "settings", "#6366F1", "#A855F7"),
        ("log", "log", "#14B8A6", "#0F766E"),
        ("remotehelp", "pairing", "#F97316", "#DC2626"),
    };

    public static (string Icon, string From, string To) PageHero(string id)
    {
        var h = PageHeroes.FirstOrDefault(p => p.Id == id);
        return h.Id is null ? ("info", "#6366F1", "#8B5CF6")
            : (h.Icon, h.From, h.To);
    }

    /// <summary>Button hierarchy kinds used across content pages.</summary>
    public static readonly string[] ButtonVariants =
        { "primary", "secondary", "success", "danger", "ghost" };

    /// <summary>Chhoti subtitle har page ke title ke neeche.</summary>
    public static readonly (string Id, string Subtitle)[] PageSubtitles =
    {
        ("home", "PC ki halat, jaldi kaam aur abhi kya ho raha hai"),
        ("pairing", "Sirf aap ka Muse is PC se jurega"),
        ("otp", "Kaam app mein Gmail+password login ke baad shuru hoga"),
        ("health", "Masla solve hoga, PC sirf bohat bade khatray par band hoga"),
        ("khyal", "Har cheez ka khyal — halat, backup aur rozana report"),
        ("ijazat", "Kaun sa kaam agent kar sakti hai — aap ki marzi"),
        ("connectors", "Claude, ChatGPT, Canva aur video wali platforms"),
        ("security", "Firewall, Defender aur hamlay ke saboot"),
        ("kaam", "Ruka kaam, workspaces aur juri hui platforms"),
        ("chats", "Har kaam ki apni chat, goals aur approvals"),
        ("settings", "Connection, email, permission aur startup"),
        ("log", "Har kaam ka record, saade alfaaz mein"),
        ("remotehelp", "Ijazat se madad — code, consent screen, banner, kabhi bhi band"),
    };

    public static string PageSubtitle(string id) =>
        PageSubtitles.FirstOrDefault(p => p.Id == id).Subtitle ?? "";

    /// <summary>Health page status tiles: (id, label, icon).</summary>
    public static readonly (string Id, string Label, string Icon)[] HealthTiles =
    {
        // Dictionary tartib (v0.6.1).
        ("bsod", "Blue screen", "alert"),
        ("defender", "Defender", "security"),
        ("firewall", "Firewall", "firewall"),
        ("halat", "Halat", "health"),
    };

    /// <summary>Khyal dashboard tiles: (id, label, icon). Har cheez
    /// ek tile — temperature se backup tak.</summary>
    public static readonly (string Id, string Label, string Icon)[] CareTiles =
    {
        // Dictionary tartib (v0.6.1).
        ("backup", "Backup", "save"),
        ("battery", "Battery", "battery"),
        ("crashes", "Crashes", "alert"),
        ("protection", "Defender / Firewall", "security"),
        ("disk", "Disk", "disk"),
        ("cleanup", "Disk safai", "trash"),
        ("drivers", "Drivers", "wrench"),
        ("internet", "Internet", "wifi"),
        ("kaam", "Kaam ki hifazat", "kaam"),
        ("ram_cpu", "RAM / CPU", "gauge"),
        ("startup", "Startup bojh", "rocket"),
        ("temperature", "Temperature", "temp"),
        ("windows_update", "Windows Update", "refresh"),
    };

    /// <summary>Security page protection tiles: (id, label, icon).</summary>
    public static readonly (string Id, string Label, string Icon)[] SecurityTiles =
    {
        ("defender", "Defender", "security"),
        ("firewall", "Firewall", "firewall"),
        ("realtime", "Real-time protection", "eye"),
    };

    /// <summary>Pairing page status tiles: (id, label, icon).</summary>
    public static readonly (string Id, string Label, string Icon)[] PairingTiles =
    {
        ("code", "Code", "key"),
        ("hifazat", "Hifazat", "security"),
        ("pairing", "Pairing", "pairing"),
        ("relay", "Relay", "wifi"),
    };

    /// <summary>Login page status tiles: (id, label, icon). Section id
    /// stays "otp" for app compatibility; labels are login words.</summary>
    public static readonly (string Id, string Label, string Icon)[] LoginTiles =
    {
        ("baqi", "Baqi waqt", "clock"),
        ("email", "Gmail", "mail"),
        ("code", "Hifazat", "security"),
        ("session", "Login session", "key"),
    };

    /// <summary>Pre-login name of LoginTiles, kept for app callers.</summary>
    public static (string Id, string Label, string Icon)[] OtpTiles => LoginTiles;

    /// <summary>Activity Log filter chips: (id, label).</summary>
    public static readonly (string Id, string Label)[] LogFilters =
    {
        // Dictionary tartib (v0.6.1): Health, Kaam, Sab, Security.
        ("health", "Health"), ("kaam", "Kaam"), ("sab", "Sab"),
        ("security", "Security"),
    };

    /// <summary>Log line kis filter mein aati hai (command type se).</summary>
    public static bool LogMatches(string filter, string type) => filter switch
    {
        "sab" => true,
        "security" => type.StartsWith("security."),
        "health" => type.StartsWith("health."),
        "kaam" => !type.StartsWith("security.") &&
                  !type.StartsWith("health."),
        _ => true,
    };

    /// <summary>Task progress percent (done steps / total), 0..100.</summary>
    public static int ProgressPercent(int done, int total) =>
        total <= 0 ? 0 : Math.Clamp(done * 100 / total, 0, 100);

    /// <summary>Session baqi waqt saade alfaaz mein.</summary>
    public static string FormatRemaining(TimeSpan left)
    {
        if (left <= TimeSpan.Zero) return "khatam";
        if (left.TotalMinutes >= 1)
            return $"{(int)left.TotalMinutes} minute " +
                   $"{left.Seconds} second baqi";
        return $"{Math.Max(1, (int)left.TotalSeconds)} second baqi";
    }

    /// <summary>Content column width (physical px): available se kabhi
    /// zyada nahi (squeeze/cutoff nahi), bohat chauri screen par cap
    /// tak centered. v0.3.1: purana Math.Max(320,...) tang jagah par
    /// bhi 320 force karta tha aur stack AutoSize se ~200px sikud
    /// jata tha — dono khatam.</summary>
    public static int CenteredContentWidth(int available, double dpiScale = 1.0)
    {
        if (available <= 0) return 0;
        var cap = (int)Math.Round(ContentMaxWidth * Math.Max(1.0, dpiScale));
        return Math.Min(available, cap);
    }

    public enum SidebarMode { IconOnly, Full }

    /// <summary>Ek window size + DPI par poora responsive hisaab.
    /// Logical = 96-DPI design px (WinForms AutoScale inhein physical
    /// banata hai), Px = asal screen px. Har size/scaling par:
    /// sidebar mode, content width, tiles/quick/button columns,
    /// form stack, header chips — kuch kata/overlap nahi, scroll
    /// sirf content mein.</summary>
    public readonly record struct ResponsiveLayout(
        SidebarMode Mode, int LogicalWidth, int SidebarLogical,
        int ContentPaddingLogical, int CardPaddingLogical,
        int ContentAvailLogical, int StackLogical, int CardInnerLogical,
        int TileColumns, int QuickColumns, int ButtonColumns,
        bool FormStacked, bool HeaderChipsVisible,
        bool HeaderSubtitleVisible, bool HeroCompact,
        int SidebarPx, int StackPx, int StackXPx,
        int TileWidthLogical, int QuickCardLogical);

    public static ResponsiveLayout ResponsiveFor(int clientWidthPx,
        double dpiScale, int tileCount = 4)
    {
        var scale = Math.Clamp(dpiScale, 0.75, 3.0);
        var logicalW = (int)Math.Round(clientWidthPx / scale);
        var full = clientWidthPx >= FullSidebarMinPhysicalWidth &&
            logicalW >= FullSidebarMinLogicalWidth;
        var mode = full ? SidebarMode.Full : SidebarMode.IconOnly;
        var sidebar = full ? SidebarWidth : CompactSidebarWidth;
        var padding = full ? ContentPadding
            : logicalW < 760 ? NarrowContentPadding
            : CompactContentPadding;
        var avail = Math.Max(0, logicalW - sidebar - padding * 2);
        var stack = Math.Min(avail, ContentMaxWidth);
        var cardPad = stack < 560 ? CompactCardPadding : CardPadding;
        var cardInner = Math.Max(0, stack - cardPad * 2);
        // Chhoti screen par tiles 2x2, darmiyani/bari par ek row;
        // bohat tang par ek column (kata kabhi nahi).
        var tiles = tileCount <= 1 ? 1
            : !full ? (stack >= 560 ? Math.Min(2, tileCount) : 1)
            : stack >= 980 ? Math.Min(4, tileCount)
            : stack >= 520 ? Math.Min(2, tileCount) : 1;
        var quick = stack >= 520 ? QuickActionColumns : 1;
        var buttons = stack >= 760 ? 3 : stack >= 520 ? 2 : 1;
        int Px(int logical) => (int)Math.Round(logical * scale);
        var stackPx = CenteredContentWidth(Px(avail), scale);
        var stackX = Px(sidebar + padding) +
            Math.Max(0, (Px(avail) - stackPx) / 2);
        var tileW = tiles > 0
            ? Math.Max(0, (stack - 12 * (tiles - 1)) / tiles) : 0;
        var quickW = quick > 0
            ? Math.Max(0, (cardInner - 12 * (quick - 1)) / quick) : 0;
        return new ResponsiveLayout(mode, logicalW, sidebar, padding,
            cardPad, avail, stack, cardInner, tiles, quick, buttons,
            FormStacked: stack < 640,
            HeaderChipsVisible: full && logicalW >= 1180,
            HeaderSubtitleVisible: logicalW >= 820,
            HeroCompact: !full || stack < 760,
            Px(sidebar), stackPx, stackX, tileW, quickW);
    }

    /// <summary>Columns kisi grid ke liye: item count aur responsive
    /// max dono ka khayal (tiles/quick/buttons sab isi se).</summary>
    public static int ColumnsFor(int itemCount, int maxColumns) =>
        Math.Max(1, Math.Min(Math.Max(1, itemCount),
            Math.Max(1, maxColumns)));

    /// <summary>Ek window size + DPI par layout hisaab (physical px),
    /// v0.3.1 tests ke liye barqarar, ab responsive mode ke saath.</summary>
    public readonly record struct LayoutMath(
        int SidebarPx, int NavButtonPx, int NavLabelPx,
        int ContentAvailPx, int StackPx, int StackXPx,
        int CardInnerPx, int QuickCardPx, SidebarMode Mode);

    public static LayoutMath LayoutFor(int clientWidth, double dpiScale)
    {
        var scale = Math.Clamp(dpiScale, 0.75, 3.0);
        int S(int logical) => (int)Math.Round(logical * scale);
        var r = ResponsiveFor(clientWidth, scale);
        var sidebar = S(r.SidebarLogical);
        var navButton = sidebar - S(r.Mode == SidebarMode.Full ? 24 : 16);
        // Full nav paint: icon x16 w20, text x48, right margin 8.
        // Icon-only mein label hi nahi (tooltip hai), label width 0.
        var navLabel = r.Mode == SidebarMode.Full
            ? navButton - S(56) : 0;
        var avail = S(r.ContentAvailLogical);
        var cardInner = S(r.CardInnerLogical);
        var quick = S(r.QuickCardLogical);
        return new LayoutMath(sidebar, navButton, navLabel, avail,
            r.StackPx, r.StackXPx, cardInner, quick, r.Mode);
    }

    /// <summary>Nav label ka takhmeena text width (10.5pt bold Segoe UI,
    /// ~7.4 logical px/char) — full sidebar mein label jagah se
    /// chhota rehna chahiye.</summary>
    public static int NavLabelTextPx(string label, double dpiScale) =>
        (int)Math.Ceiling(label.Length * 7.4 * Math.Max(1.0, dpiScale));

    public static bool NavLabelFits(string label, double dpiScale)
    {
        var scale = Math.Clamp(dpiScale, 0.75, 3.0);
        var labelPx = (int)Math.Round((SidebarWidth - 24 - 56) * scale);
        return NavLabelTextPx(label, scale) <= labelPx;
    }

    /// <summary>Home quick actions: (id, label, subtitle, icon, command).
    /// Every one runs through the existing local dispatcher path — no
    /// decorative/fake buttons.</summary>
    public static readonly (string Id, string Label, string Subtitle,
        string Icon, string Command)[] QuickActions =
    {
        ("capcut", "CapCut kholo", "Video editor khul jayega", "capcut", "app.open"),
        ("chrome", "Chrome kholo", "Browser khul jayega", "chrome", "app.open"),
        ("health", "PC health check", "Masla ho to solve karega", "health", "health.status"),
        ("screenshot", "Screenshot lo", "Screen ki tasveer yahin dikhegi", "camera", "screen.screenshot"),
    };

    /// <summary>Chat bubble side: user right, assistant/system left.</summary>
    public static bool BubbleOnRight(string role) => role == "user";

    /// <summary>Sidebar sections in display order: (id, Roman Urdu label).</summary>
    public static readonly (string Id, string Label)[] Sections =
    {
        ("home", "Home"),
        ("pairing", "Pairing"),
        ("otp", "Gmail Login"),
        ("health", "PC Health"),
        ("khyal", "Khyal"),
        ("ijazat", "Ijazat"),
        ("connectors", "Connectors"),
        ("security", "Security"),
        ("kaam", "Kaam / Workspaces"),
        ("chats", "Chats / Goals"),
        ("settings", "Settings"),
        ("log", "Activity Log"),
    };

    // Palette (hex) v0.9.5 best colour (user: "icons thek lago
    // sab ky ur koi best colour bi do"): logo ke indigo/violet
    // orb se milta professional indigo + slate scheme — halki
    // thandi satah, safed card, gehra slate ink (contrast zyada,
    // text saaf), indigo primary. Cream/terracotta khatam.
    public const string SidebarTop = "#E0E7FF";
    public const string SidebarBottom = "#FCE7F3";
    public const string ContentBg = "#EEF2FF";
    public const string CardBg = "#FFFFFF";
    public const string CardBorder = "#C7D2FE";
    public const string Ink = "#16213A";
    public const string Muted = "#55637A";
    public const string Primary = "#4F46E5";
    public const string PrimaryDark = "#4338CA";
    public const string Success = "#15803D";
    public const string Danger = "#DC2626";
    public const string WarningBg = "#FEF3C7";
    public const string WarningInk = "#92400E";
    public const string Accent = "#4F46E5";
    public const string SidebarInk = "#16213A";
    public const string SidebarMuted = "#55637A";
    public const string InputBorder = "#C3CCDE";
    /// <summary>Selected nav / user chat bubble ki naram indigo satah.</summary>
    public const string SoftSurface = "#E0E7FF";
    /// <summary>Icon tile ki halki indigo satah.</summary>
    public const string AccentBg = "#E0E7FF";
    // v0.12.0 colourful design system: har section ka apna rang,
    // Light + Dark dono palette ek jagah. Dark Windows ki
    // AppsUseLightTheme setting se chalta hai (Theme.Dark).
    public const string GradientFrom = "#6366F1";
    public const string GradientTo = "#A855F7";
    public const string DarkSidebarTop = "#1E1B4B";
    public const string DarkSidebarBottom = "#111827";
    public const string DarkContentBg = "#0F172A";
    public const string DarkCardBg = "#1E293B";
    public const string DarkCardBorder = "#334155";
    public const string DarkInk = "#F1F5F9";
    public const string DarkMuted = "#94A3B8";
    public const string DarkSoftSurface = "#312E81";
    public const string DarkAccentBg = "#312E81";
    public const string DarkInputBorder = "#475569";
    public static readonly (string Id, string Accent)[] SectionAccents =
    {
        ("home", "#6366F1"), ("pairing", "#8B5CF6"),
        ("otp", "#0EA5E9"), ("health", "#10B981"),
        ("khyal", "#F59E0B"), ("ijazat", "#EC4899"),
        ("connectors", "#8B5CF6"), ("security", "#EF4444"),
        ("kaam", "#06B6D4"), ("chats", "#3B82F6"),
        ("settings", "#6366F1"), ("log", "#14B8A6"),
    };
    public static string SectionAccent(string id) =>
        SectionAccents.FirstOrDefault(s => s.Id == id).Accent
        ?? Primary;
    /// <summary>Vector icon kind per section id (drawn, never font glyphs).</summary>
    public static readonly string[] IconKinds =
        { "home", "pairing", "login", "health", "khyal", "ijazat", "plug", "security", "kaam", "chats",
          "settings", "log", "stop", "capcut", "chrome", "camera", "send",
          "check", "clock", "alert", "mail", "refresh", "trash", "save",
          "folder", "target", "calendar", "eye", "power", "info", "wifi",
          "pause", "archive", "swap", "file", "bell", "user", "mic",
          "cpu", "ram", "disk", "gpu", "temp", "edit", "search",
          "update", "bulb", "tasks", "grid", "book", "plus",
          "download", "menu", "browser", "wallet", "data", "help",
          "legal", "logout", "back", "close", "key", "battery",
          "firewall", "gauge", "wrench", "rocket", "copy", "video" };

    /// <summary>
    /// Usable card content width for a window client width at a DPI scale
    /// factor (1.0 / 1.25 / 1.5). Sidebar and paddings scale with DPI;
    /// the result must stay wide enough for the longest primary button
    /// label so nothing is ever cut off at the right edge.
    /// </summary>
    public static int ContentWidth(int clientWidth, double dpiScale)
    {
        var r = ResponsiveFor(clientWidth, dpiScale);
        return (int)Math.Round(r.CardInnerLogical *
            Math.Clamp(dpiScale, 0.75, 3.0));
    }

    /// <summary>Minimum content width that keeps labels/buttons uncut.</summary>
    public const int MinUsableContentWidth = 360;

    public static bool FitsWithoutCutoff(int clientWidth, double dpiScale) =>
        ContentWidth(clientWidth, dpiScale) >= MinUsableContentWidth;

    /// <summary>Relative luminance 0..1 of a #RRGGBB color (contrast checks).</summary>
    public static double Luminance(string hex)
    {
        var r = Convert.ToInt32(hex.Substring(1, 2), 16) / 255.0;
        var g = Convert.ToInt32(hex.Substring(3, 2), 16) / 255.0;
        var b = Convert.ToInt32(hex.Substring(5, 2), 16) / 255.0;
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }
}

/// <summary>
/// Plain Roman Urdu words for the Home "Abhi kya ho raha hai" live step
/// list (desktop-agent pattern: steps in simple words, never raw command
/// names). Pure logic, unit-tested; unknown types get a safe generic line.
/// </summary>
public static class PlainActivity
{
    public static string Describe(string type, bool ok)
    {
        var what = type switch
        {
            "status.ping" => "Halat check ki",
            "screen.screenshot" => "Screen ki tasveer li",
            "app.open" => "App kholi",
            "window.list" or "window.focus" => "Window dekhi / samne layi",
            "mouse.move" or "mouse.click" or "mouse.drag" or "mouse.scroll" =>
                "Mouse chalaya",
            "keyboard.type" or "keyboard.key" or "keyboard.hotkey" =>
                "Keyboard se likha",
            "clipboard.get" or "clipboard.set" => "Copy/paste wala kaam kiya",
            "process.list" => "Chal rahi apps dekhin",
            "process.kill" => "Ek app band ki",
            "shell.run" => "PC par command chalayi",
            "system.info" => "PC ki maloomat lin",
            "system.startup" => "Start par khulne wali apps dekhin",
            "system.services" => "PC services dekhin",
            "system.events" => "PC ke purane maslay dekhe",
            "security.status" => "Security check kiya",
            "security.events" => "Security alerts dekhe",
            "security.evidenceExport" => "Saboot export kiya",
            "health.status" => "PC health check ki",
            "care.status" => "PC ke khyal ki halat dekhi",
            "care.check" => "PC ka khyal-check kiya",
            "care.report" => "Rozana khyal report dekhi",
            "care.folderReport" => "Folders ka size dekha",
            "care.backupRun" => "Backup chalaya",
            "care.backupConfigure" => "Backup set kiya",
            "permission.status" => "Ijazat ki halat dekhi",
            "permission.set" => "Ijazat badli",
            "health.repairApprove" => "PC repair ki approval di",
            _ when type.StartsWith("login.") => "Gmail login ka kaam kiya",
            _ when type.StartsWith("security.") => "Security ka kaam kiya",
            "health.alertAck" => "Health alert ka jawab diya",
            "task.create" => "Naya kaam shuru kiya",
            "task.checkpoint" => "Kaam ki progress save ki",
            "task.resume" => "Ruka kaam wahin se shuru kiya",
            "task.complete" => "Kaam complete kiya",
            "task.pause" => "Kaam roka",
            _ when type.StartsWith("file.") => "Files ka kaam kiya",
            _ when type.StartsWith("power.") => "PC power ka kaam kiya",
            _ when type.StartsWith("shell.chat") => "Chat ka kaam kiya",
            _ when type.StartsWith("workspace.") => "Workspace ka kaam kiya",
            "connector.catalog" => "Connectors ki halat dekhi",
            "connector.connect" => "Connector connect tasdeeq ki",
            "connector.disconnect" => "Connector disconnect kiya",
            "connector.test" => "Connector test kiya",
            "connector.choose" => "Kaam ke liye connector chuna",
            _ when type.StartsWith("connector.") => "Connector ka kaam kiya",
            "channel.list" => "Channels ki halat dekhi",
            "channel.create" => "Naya channel banaya",
            "channel.rename" => "Channel ka naam badla",
            "channel.delete" => "Channel delete kiya",
            "channel.select" => "Channel chuna",
            "channel.calendar" => "Channel calendar dekha",
            "voice.directPlan" => "Direct voice ka plan banaya",
            "voice.save" => "Voice file save ki",
            _ when type.StartsWith("channel.") => "Channel ka kaam kiya",
            _ when type.StartsWith("pipeline.") => "Video pipeline ka kaam kiya",
            // v0.9.4: har asal command ka saaf naam — Today/Home
            // mein generic "Ek kaam kiya" repeat na ho.
            "gui.batch" => "Screen par kaam kiya",
            _ when type.StartsWith("gui.") => "Screen par kaam kiya",
            "task.list" => "Kaam ki list dekhi",
            "task.cancel" => "Kaam cancel kiya",
            _ when type.StartsWith("task.") => "Kaam ka record dekha",
            _ when type.StartsWith("shell.") => "Chat/goals ka kaam kiya",
            _ when type.StartsWith("window.") => "Window dekhi / samne layi",
            _ when type.StartsWith("mouse.") => "Mouse chalaya",
            _ when type.StartsWith("keyboard.") => "Keyboard se likha",
            _ when type.StartsWith("clipboard.") => "Copy/paste wala kaam kiya",
            _ when type.StartsWith("process.") => "Chal rahi apps dekhin",
            _ when type.StartsWith("system.") => "PC ki maloomat lin",
            _ when type.StartsWith("care.") => "PC ke khyal ka kaam kiya",
            _ when type.StartsWith("health.") => "PC health ka kaam kiya",
            _ when type.StartsWith("permission.") => "Ijazat ka kaam kiya",
            _ when type.StartsWith("editing.") => "Editing Mode ka kaam kiya",
            _ when type.StartsWith("update.") => "Update check kiya",
            _ when type.StartsWith("pairing.") => "Pairing ka kaam kiya",
            _ when type.StartsWith("voice.") => "Voice ka kaam kiya",
            _ => "Ek kaam kiya",
        };
        return ok ? what : what + " — nahi ho saka";
    }

    /// <summary>Asal kaam ke naam ke saath (v0.5.1: Home par sirf
    /// "PC par command chalayi" generic nahi, asal kaam nazar aaye).
    /// Label sirf mehfooz jagah se aata hai (task title / app naam),
    /// script/password/file content kabhi nahi.</summary>
    public static string Describe(string type, bool ok, string? label)
    {
        var clean = (label ?? "").Trim();
        if (clean.Length == 0) return Describe(type, ok);
        if (clean.Length > 80) clean = clean[..80].TrimEnd() + "…";
        var what = type switch
        {
            "app.open" => char.ToUpperInvariant(clean[0]) + clean[1..] + " khola",
            "shell.run" => clean,
            "task.create" => "Naya kaam shuru kiya: " + clean,
            "task.resume" => "Ruka kaam wahin se shuru kiya: " + clean,
            "task.complete" => "Kaam complete kiya: " + clean,
            "task.pause" => "Kaam roka: " + clean,
            "task.checkpoint" => "Kaam ki progress save ki: " + clean,
            _ => Describe(type, true) + ": " + clean,
        };
        return ok ? what : what + " — nahi ho saka";
    }

    /// <summary>Ek jaisi lagataar entries jama karo (list mein
    /// dohra overlap/spam nahi): (text, time, ok, count).</summary>
    public static List<(string Text, string Time, bool Ok, int Count)>
        GroupConsecutive(
            IEnumerable<(string Text, string Time, bool Ok)> entries)
    {
        var grouped = new List<(string, string, bool, int)>();
        foreach (var e in entries)
        {
            if (grouped.Count > 0 &&
                grouped[^1].Item1 == e.Text &&
                grouped[^1].Item3 == e.Ok)
                grouped[^1] = (e.Text, grouped[^1].Item2, e.Ok,
                    grouped[^1].Item4 + 1);
            else
                grouped.Add((e.Text, e.Time, e.Ok, 1));
        }
        return grouped;
    }

    public static string WithCount(string text, int count) =>
        count > 1 ? $"{text}  (×{count})" : text;
}
