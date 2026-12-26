using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>
/// Zero-cost rule (user, 2026-12-24): "kisi bi trha ka mujko pasa na
/// lgana pady bas yah mery pc ky liya hy koi token wagyra koi
/// subscription ki zarort na ho" — PC Agent itself costs the user
/// nothing: no tokens, no subscription, no paid APIs. Core agent,
/// chats/workspaces/memory/goals/schedules/proactive/health/alerts/
/// resume all run with zero paid dependency. External platforms'
/// own plans/credits are theirs and OPTIONAL; paid/credit use shows
/// cost first and needs explicit approval; the agent never auto-buys,
/// upgrades or subscribes. A free/local alternative is offered first.
/// </summary>
public static class ZeroCostPolicy
{
    public const string Free = "free";
    public const string Local = "local";
    public const string Credits = "credits";
    public const string Paid = "paid";

    /// <summary>Default cost tier per platform (user can relabel at
    /// registration; labels are honest, never "free" for credit tools).</summary>
    public static string DefaultTier(string platform) => platform switch
    {
        ConnectorPlatforms.ElevenLabs => Credits,
        ConnectorPlatforms.Leonardo => Credits,
        ConnectorPlatforms.Ideogram => Credits,
        ConnectorPlatforms.Suno => Credits,
        ConnectorPlatforms.Udio => Credits,
        ConnectorPlatforms.ClipGenerator => Credits,
        ConnectorPlatforms.Api => Paid,
        ConnectorPlatforms.CapCut => Free,
        ConnectorPlatforms.YouTube => Free,
        ConnectorPlatforms.Facebook => Free,
        ConnectorPlatforms.Claude => Free,
        ConnectorPlatforms.ChatGpt => Free,
        _ => Free,
    };

    public static string NormalizeTier(string? tier, string platform) =>
        tier?.Trim().ToLowerInvariant() switch
        {
            Free => Free,
            Local => Local,
            Credits => Credits,
            Paid => Paid,
            _ => DefaultTier(platform),
        };

    public static bool CostsMoney(string tier) =>
        tier is Credits or Paid;

    /// <summary>Free/local alternative offered FIRST for paid work.</summary>
    public static string FreeAlternative(string platform, string taskKind = "")
    {
        var kind = (taskKind ?? "").ToLowerInvariant();
        if (platform == ConnectorPlatforms.ElevenLabs ||
            kind.Contains("voice") || kind.Contains("tts"))
            return "Windows ki local TTS voice (bilkul free, PC par hi) " +
                   "ya CapCut ki free text-to-speech";
        if (platform == ConnectorPlatforms.ClipGenerator ||
            kind.Contains("clip") || kind.Contains("video"))
            return "CapCut ke free templates/effects aur local edit tools " +
                   "(paid generation ki zaroorat nahi)";
        if (kind.Contains("thumbnail") || kind.Contains("image"))
            return "CapCut/Canva free template ya PC par local image edit";
        if (platform is ConnectorPlatforms.Suno or ConnectorPlatforms.Udio ||
            kind.Contains("music"))
            return "Pixabay/CapCut ki free music (bilkul free)";
        if (kind.Contains("stock"))
            return "Pexels/Pixabay free stock (license check karke)";
        if (kind.Contains("script") || kind.Contains("title") ||
            kind.Contains("description"))
            return "Claude/Gemini/ChatGPT ka free plan pehle";
        return "PC par local/free tareeqa pehle try karein; paid platform " +
               "sirf aap ki marzi aur approval se";
    }

    private static readonly Regex[] PurchasePatterns =
    {
        new(@"\b(buy|purchase|subscribe|upgrade|kharid\w*|kharido)\b[^.\n]{0,60}\b(plan|subscription|credits?|premium|pro|ultra|package)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(plan|subscription|credits?|premium|package)\b[^.\n]{0,40}\b(buy|purchase|kharid\w*|le lo|activate)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(auto[- ]?(buy|upgrade|subscribe|renew)|khud\s+(kharid|upgrade|subscribe))\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(payment|card)\b[^.\n]{0,40}\b(karo|kar do|laga do|charge)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
    };

    public const string PurchaseRefusalMessage =
        "PC Agent kabhi khud kuch nahi kharidta, upgrade ya subscribe nahi " +
        "karta — kharcha hamesha 0 hai. Koi paid cheez chahiye ho to pehle " +
        "free/local tareeqa try hoga, aur paid step sirf aap ki wazeh " +
        "approval ke baad, woh bhi aap khud platform par karenge. " +
        "(The agent never purchases/upgrades/subscribes.)";

    public static string? PurchaseRefusal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var rx in PurchasePatterns)
            if (rx.IsMatch(text)) return PurchaseRefusalMessage;
        return null;
    }

    /// <summary>Default connector choice: free/local first, always.</summary>
    public static ConnectorRecord? SelectDefault(
        IEnumerable<ConnectorRecord> connectors, string taskKind)
    {
        var candidates = connectors
            .Where(c => c.AllowedTasks.Count == 0 ||
                        c.AllowedTasks.Any(t => string.Equals(
                            t, taskKind, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return candidates.FirstOrDefault(c => c.CostTier == Local)
            ?? candidates.FirstOrDefault(c => c.CostTier == Free)
            ?? candidates.FirstOrDefault();
    }

    public static string CostWarning(ConnectorRecord connector,
        double estimatedCredits, string taskKind) =>
        CostsMoney(connector.CostTier)
            ? $"⚠️ Yeh step paisay/credits wala hai ({connector.Platform}, " +
              $"tier: {connector.CostTier}" +
              (estimatedCredits > 0
                  ? $", takreeban {estimatedCredits} credits" : "") +
              "). Free/local tareeqa pehle: " +
              FreeAlternative(connector.Platform, taskKind) +
              ". Paid step sirf aap ki approval se hoga, agent khud " +
              "kabhi nahi kharidega."
            : "Kharcha: 0 (free/local).";

    /// <summary>Relay free-tier guardrails (Cloudflare Workers free
    /// tier, one user): keep well inside free limits; direct loopback
    /// mode needs no relay at all and is always free.</summary>
    public static object RelayFreeTierGuardrails() => new
    {
        mode = "free-tier-only",
        note = "Relay sirf Cloudflare free tier ke liye design hai (ek " +
               "user). Direct loopback mode mein relay ki zaroorat hi " +
               "nahi aur kharcha 0 hai.",
        guardrails = new[]
        {
            "commands rate-limited per device (relay + agent dono)",
            "screenshot size capped; bare payloads refused",
            "pairing/claim/auth attempts rate-limited",
            "pending command queue capped",
            "login attempts lockout-limited; health-alert email free route " +
            "(owner Gmail SMTP app-password secure entry, ya free-tier " +
            "provider) — provider ki apni free limit lagu hogi, agent kabhi " +
            "paid email nahi lega",
        },
    };

    public static object StatusPayload(
        IEnumerable<ConnectorRecord> connectors)
    {
        var list = connectors.ToList();
        return new
        {
            kharcha = "Kharcha: 0",
            zeroCost = true,
            note = "PC Agent ka koi token/subscription/paid API nahi hai. " +
                   "Core kaam (chats, memory, goals, schedules, health, " +
                   "alerts, resume) bilkul free chalta hai. Bahir ki " +
                   "platforms ke apne plan/credits un ke hain aur " +
                   "optional hain; paid step se pehle kharcha dikhaya " +
                   "jayega aur approval lazmi hogi. Muse AI chat aap ki " +
                   "mojooda Muse access se chalta hai.",
            connectors = list.Select(c => new
            {
                connectorId = c.ConnectorId,
                platform = c.Platform,
                label = c.Label,
                costTier = c.CostTier,
                freeAlternative = c.FreeAlternative,
            }).ToList(),
            relay = RelayFreeTierGuardrails(),
        };
    }
}
