using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>
/// v0.12.0 advance operator (Aamir: "apni hi trha bno advance").
/// Muse jaisa tareeqa PC ke andar: hukum samjho, chhota plan
/// banao, pehla step foran, screen yaad rakho, badli cheez
/// pehchano, ghalat window par action kabhi nahi, element na
/// mile to hadd ke andar khud sambhalo (wait/alternate naam/
/// scroll), har step verify, aur aakhir mein Muse jaisi
/// report: kya samjha, plan, ho gaya, baqi, wajah.
/// Andaza bilkul nahi: jo saboot se na mile woh step plan mein
/// "pehle dekho" banta hai, andha action nahi.
/// Yeh file pure logic hai taake Linux par unit test ho.
/// </summary>

public sealed record PlanStep(
    int Index, string Action, string Label,
    string? Target, string? Text, string Verify, bool Safe);

public sealed record TaskPlan(
    string Understood, string Intent, bool Blocked,
    string? BlockReason, IReadOnlyList<PlanStep> Steps,
    long PlanMs);

public static class TaskPlanner
{
    private static readonly string[] SensitiveWords =
    {
        "password", "passcode", "passcodes", "otp",
        "pin code", "card number",
        "payment karo", "pay karo", "bank login",
        "gmail login", "facebook login",
        "facebook access do",
    };

    // Mana walay hukum ke verb: "mat/na" in se pehle aye to
    // hukum mana hai, action plan nahi banta.
    private static readonly string[] NegationVerbs =
    {
        "kholo", "khol", "kholna", "dabao", "dabana", "click",
        "press", "band", "save", "scroll", "likho", "likh",
        "type", "chalao", "start", "open", "close", "karo",
        "karna", "bhejo", "delete", "hatao", "dhoondo",
    };

    /// <summary>"Settings mat kholo" / "CapCut na kholo" /
    /// "yeh mat karo" / "Save dabao mat" — mana wala hukum.
    /// "kholo na" (aakhir wala na = zara/please) mana NAHI,
    /// aur "na mile to batao" bhi nahi (mile verb list mein
    /// nahi). Sirf mat/na + verb ya verb + mat.</summary>
    private static bool IsNegated(string low)
    {
        foreach (var v in NegationVerbs)
        {
            if (Regex.IsMatch(low,
                    @"(?<![\p{L}\p{N}])(?:mat|na)\s+" +
                    @"(?:kabhi\s+|bilkul\s+)?" +
                    Regex.Escape(v) + @"(?![\p{L}\p{N}])"))
                return true;
            if (Regex.IsMatch(low,
                    @"(?<![\p{L}\p{N}])" + Regex.Escape(v) +
                    @"\s+mat(?![\p{L}\p{N}])"))
                return true;
        }
        return false;
    }

    private static string? Quoted(string s)
    {
        var m = Regex.Match(s, "[\"'“]([^\"'”]{1,200})[\"'”]");
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static bool Has(string s, params string[] words) =>
        words.Any(w => VerbIndex(s, w.Trim()) >= 0);

    /// <summary>Roman Urdu/English hukum se chhota plan.
    /// Pehla step hamesha saboot wala (digest/search) hota hai
    /// taake action se pehle screen ki asal halat maloom ho.
    /// Multi hukum ("CapCut kholo aur video check karo") ke
    /// har hisse ka apna plan banta hai tartib se — pehle
    /// hisse ka target doosre hisse ke alfaaz kabhi nahi
    /// banta (purana bug: target "aur video check").</summary>
    public static TaskPlan Plan(string instruction)
    {
        var whole = (instruction ?? "").Trim();
        var clauses = SplitClauses(whole);
        if (clauses.Count > 1)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var merged = new List<PlanStep>();
            foreach (var clause in clauses)
            {
                var sub = PlanSingle(clause);
                if (sub.Blocked)
                    return new TaskPlan(whole, sub.Intent,
                        true, sub.BlockReason,
                        Array.Empty<PlanStep>(),
                        sw.ElapsedMilliseconds);
                foreach (var step in sub.Steps)
                    merged.Add(step with
                    {
                        Index = merged.Count + 1,
                    });
            }
            return new TaskPlan(whole, "multi", false, null,
                merged, sw.ElapsedMilliseconds);
        }
        return PlanSingle(instruction);
    }

    private static readonly string[] ClauseVerbs =
    {
        "kholo", "khol do", "open", "chalao", "start",
        "band karo", "close", "dabao", "dabana", "click",
        "press", "likho", "likh do", "type", "search",
        "dhoondo", "dhundo", "talash", "scroll", "save karo",
        "check", "dekho", "batao", "screenshot", "tasveer lo",
    };

    /// <summary>"aur/phir/and" par hisse sirf tab jab har
    /// hisse mein apna hukum verb ho aur quotes na hon —
    /// "hello aur world likho" ek hi hukum rahega, type
    /// wala text nahi tootega.</summary>
    private static List<string> SplitClauses(string s)
    {
        if (s.Length == 0 || Quoted(s) is not null)
            return new List<string> { s };
        var parts = Regex.Split(s,
                @"\s+(?:aur|phir|and)\s+",
                RegexOptions.IgnoreCase)
            .Select(x => x.Trim(' ', ',', ';'))
            .Where(x => x.Length > 0).ToList();
        if (parts.Count < 2) return new List<string> { s };
        bool HasVerb(string clause) => ClauseVerbs.Any(v =>
            VerbIndex(clause.ToLowerInvariant(), v) >= 0);
        return parts.All(HasVerb)
            ? parts : new List<string> { s };
    }

    private static TaskPlan PlanSingle(string? instruction)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var s = (instruction ?? "").Trim();
        var low = s.ToLowerInvariant();
        if (s.Length == 0)
            return new TaskPlan("Khali hukum", "unknown", true,
                "Hukum khali hai, kya karna hai wazeh likhein.",
                Array.Empty<PlanStep>(), sw.ElapsedMilliseconds);
        // Word-boundary par check: "footpath" ke andar "otp"
        // sensitive nahi hai; asal "otp likho" block hai.
        foreach (var w in SensitiveWords)
            if (VerbIndex(low, w) >= 0)
                return new TaskPlan(s, "sensitive", true,
                    "Yah sensitive kaam hai (" + w + ") — agent " +
                    "password/OTP/payment khud nahi karta, " +
                    "Aamir khud karein ge.",
                    Array.Empty<PlanStep>(),
                    sw.ElapsedMilliseconds);
        if (IsNegated(low))
            return new TaskPlan(s, "negated", true,
                "Aap ne mana kiya hai (mat/na) — koi action " +
                "plan nahi banaya, kuch nahi chalega.",
                Array.Empty<PlanStep>(),
                sw.ElapsedMilliseconds);

        var quoted = Quoted(s);
        var steps = new List<PlanStep>();
        void Add(string action, string label, string? target,
            string? text, string verify, bool safe = true) =>
            steps.Add(new PlanStep(steps.Count + 1, action,
                label, target, text, verify, safe));

        string intent;
        if (Has(low, "screenshot", "tasveer lo",
                "screen dikhao"))
        {
            intent = "screenshot";
            Add("digest", "Pehle screen ki halat (window/elements)",
                null, null, "Window naam saboot");
            Add("screenshot", "Screenshot lo", null, null,
                "Tasveer wapas ayi");
        }
        else if (Has(low, "save karo", "save kar do"))
        {
            intent = "save";
            var target = quoted ?? "Save";
            Add("digest", "Screen dekho, Save button saboot se mile",
                null, null, "Window + element gintee");
            Add("find", "Save button dhoondo: " + target,
                target, null, "Element mila, enabled hai");
            Add("click", "Save dabao", target, null,
                "Save ke baad screen badli/saved nishan");
        }
        else if (Has(low, "band karo", "band kar do", "close"))
        {
            intent = "close";
            var target = quoted ?? TargetAroundVerb(s,
                "band kar do", "band karo", "close");
            Add("digest", "Screen dekho, band karne wali " +
                "window saboot se mile", null, null,
                "Window naam saboot");
            Add("close", "Band karo: " + (target ?? "window"),
                target, null,
                "Window band ho gayi, save poochha to rukna");
        }
        else if (Has(low, "click", "dabao", "dabana",
                "daba do", "press"))
        {
            intent = "click";
            // v0.13.1: quotes na hon to bhi target nikalo —
            // "Settings button dabao" / "GPU wala button
            // click karo" mein target khali reh jata tha.
            var target = quoted ?? TargetAroundVerb(s,
                "daba do", "dabana", "dabao", "click", "press");
            Add("digest", "Screen dekho, element saboot se mile",
                null, null, "Window + element gintee");
            Add("find", "Element naam se dhoondo: " +
                (target ?? "hukum wala"), target, null,
                "Element mila, enabled hai");
            Add("click", "Element click karo", target, null,
                "Click ke baad screen badli/expected text");
        }
        else if (Has(low, "type", "likho", "likh do"))
        {
            intent = "type";
            // v0.13.1: "search box mein hello likho" — text
            // aur field dono nikalo, quotes lazmi nahi.
            var (field, text) = TypeParts(s, quoted);
            Add("digest", "Screen dekho, field saboot se mile",
                null, null, "Window + field gintee");
            Add("find", "Field naam se dhoondo: " +
                (field ?? "hukum wala"), field, null,
                "Field mila, password field nahi");
            Add("type", "Text likho: " + (text ?? "hukum wala"),
                field, text, "Readback exact match");
        }
        else if (Has(low, "search", "dhoondo", "dhundo", "talash",
                "find "))
        {
            intent = "search";
            var q = quoted ?? AfterVerb(s,
                "search", "dhoondo", "dhundo", "talash", "find");
            Add("search", "Foran search: " + (q ?? s), q, null,
                "Natija gintee + pehla natija waqt report");
        }
        else if (Has(low, "scroll"))
        {
            intent = "scroll";
            var dir = Has(low, "upar", "up")
                ? "up" : "down";
            Add("digest", "Screen dekho, scroll wali jagah " +
                "saboot se mile", null, null,
                "Window + element gintee");
            Add("scroll",
                dir == "up" ? "Upar scroll karo"
                    : "Neeche scroll karo",
                dir, null, "Scroll ke baad naya content dikha");
        }
        else if (Has(low, "kholo", "khol do", "khol dein",
                "open", "chalao", "start"))
        {
            intent = "open";
            var app = quoted ?? AfterVerb(s,
                "khol do", "khol dein", "kholo", "open",
                "chalao", "start");
            Add("search", "App pehle search se confirm: " +
                (app ?? s), app, null, "App mila saboot se");
            Add("open", "App kholo", app, null,
                "Window samne ayi, naam match");
        }
        else if (Has(low, "check", "dekho", "batao",
                "kya halat", "status"))
        {
            intent = "check";
            Add("digest", "Screen/window ki asal halat lo",
                null, null, "Window + element gintee");
            Add("assert", "Jo poochha woh saboot se batao",
                quoted, null, "Andaza nahi, gintee/naam");
        }
        else
        {
            // Samajh na aye to andha action nahi: pehle dekho,
            // phir wazeh hukum mango. Yahi Muse wala tareeqa hai.
            intent = "unknown";
            Add("digest", "Pehle screen ki halat dekho",
                null, null, "Window naam saboot");
            Add("search", "Hukum ke lafz search karo", s, null,
                "Natija mile to agla plan");
        }
        return new TaskPlan(s, intent, false, null, steps,
            sw.ElapsedMilliseconds);
    }

    private static readonly string[] FillerWords =
    {
        "button", "wala", "wali", "walay", "ko", "par", "pe",
        "mein", "main", "ka", "ki", "ke", "karo", "kar", "do",
        "please", "zara", "the", "a", "an", "on", "in", "hai",
        "aur", "phir", "and",
    };

    /// <summary>Filler lafz hata kar asal target rakho:
    /// "GPU wala button" -> "GPU", "Settings ko" -> "Settings".
    /// Sab filler hon to asal phrase wapas (khali kabhi nahi
    /// jab phrase maujood ho).</summary>
    private static string? CleanTarget(string? phrase)
    {
        if (string.IsNullOrWhiteSpace(phrase)) return null;
        var words = phrase.Trim(' ', ':', '-', '"', '\'', '.', ',')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kept = words.Where(w => !FillerWords.Contains(
            w.ToLowerInvariant())).ToArray();
        // Sab filler hon ("karo") to target nahi hai —
        // verb ke doosri taraf dekho.
        if (kept.Length == 0) return null;
        var result = string.Join(" ", kept).Trim();
        return result.Length is > 0 and <= 80 ? result : null;
    }

    /// <summary>Verb word-boundary par dhoondo — "openai"
    /// ke andar "open" verb nahi hai (v0.13.1).</summary>
    private static int VerbIndex(string s, string verb)
    {
        var m = Regex.Match(s,
            @"(?<![\p{L}\p{N}])" + Regex.Escape(verb) +
            @"(?![\p{L}\p{N}])",
            RegexOptions.IgnoreCase);
        return m.Success ? m.Index : -1;
    }

    /// <summary>Target verb ke aas paas: pehle baad wala hissa
    /// ("click Settings"), warna pehle wala ("Settings
    /// dabao") — Roman Urdu hukum aksar aakhir mein hota hai.</summary>
    private static string? TargetAroundVerb(string s,
        params string[] verbs)
    {
        foreach (var v in verbs)
        {
            int i = VerbIndex(s, v);
            if (i < 0) continue;
            var afterRaw = s[(i + v.Length)..];
            var after = CleanTarget(afterRaw);
            // Baad wala hissa khud doosra hukum hai ("kholo
            // aur video check karo") to woh target nahi —
            // verb se pehle wala asal target hai (CapCut).
            var afterIsClause = ClauseVerbs.Any(cv =>
                VerbIndex(afterRaw.ToLowerInvariant(), cv) >= 0);
            if (after is not null && !afterIsClause)
                return after;
            var before = CleanTarget(s[..i]);
            if (before is not null) return before;
            if (after is not null) return after;
        }
        return null;
    }

    /// <summary>Type wala asal text: filler lafz (the/wala/
    /// do/karo) hata kar kharab NAHI karna — jo likhna hai
    /// wahi exact text hai. Sirf verb aur us ke aas paas ke
    /// hukum walay lafz alag hote hain. Roman mein verb
    /// aakhir mein ("the cat likho" -> "the cat", "do likho"
    /// -> "do"), English "type" mein verb pehle
    /// ("type the cat" -> "the cat").</summary>
    private static string? RawTypeText(string phrase)
    {
        foreach (var v in new[] { "likh do", "likh dein",
                     "likho", "type" })
        {
            int i = VerbIndex(phrase, v);
            if (i < 0) continue;
            var before = CleanRaw(phrase[..i]);
            var after = CleanRaw(phrase[(i + v.Length)..]);
            // "likho ke ghar mein hoon" — ke hukum ka hissa hai.
            if (after is not null &&
                after.StartsWith("ke ",
                    StringComparison.OrdinalIgnoreCase))
                after = CleanRaw(after[3..]);
            bool beforeReal = before is not null &&
                !OnlyFiller(before);
            bool afterReal = after is not null &&
                !OnlyFiller(after);
            if (v == "type" && afterReal) return after;
            if (beforeReal) return before;
            if (afterReal) return after;
            // Text sirf filler lafz hi hai ("do likho" mein
            // before "do" asal text hai, upar beforeReal
            // false hua kyunke do filler list mein hai).
            return before ?? after;
        }
        return CleanRaw(phrase);
    }

    private static bool OnlyFiller(string phrase) =>
        phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(w => FillerWords.Contains(
                w.ToLowerInvariant().Trim('.', ',')));

    private static string? CleanRaw(string? phrase)
    {
        if (string.IsNullOrWhiteSpace(phrase)) return null;
        var t = phrase.Trim(' ', ':', '-', '"', '\'', '.', ',');
        return t.Length is > 0 and <= 500 ? t : null;
    }

    /// <summary>Type hukum ke hisse: "search box mein hello
    /// likho" -> field "search box", text "hello";
    /// "search box mein do likh do" -> field "search box",
    /// text "do"; "hello likho" -> text "hello";
    /// "type hello in search box" -> field "search box",
    /// text "hello"; quotes hon to text wahi, field aas
    /// paas se.</summary>
    private static (string? Field, string? Text) TypeParts(
        string s, string? quoted)
    {
        var mein = Regex.Match(s, @"^(.+?)\s+(?:mein|main|in)\s+(.+)$",
            RegexOptions.IgnoreCase);
        if (mein.Success)
        {
            var head = mein.Groups[1].Value;
            var rest = mein.Groups[2].Value;
            // English tartib: "type hello in search box" —
            // verb head mein hai, field rest hai.
            if (VerbIndex(head, "type") >= 0)
                return (CleanTarget(rest),
                    quoted ?? RawTypeText(head));
            var field = CleanTarget(head);
            var text = quoted ?? RawTypeText(rest);
            return (field, text);
        }
        var t = quoted ?? RawTypeText(s);
        return (null, t);
    }

    private static string? AfterVerb(string s,
        params string[] verbs) => TargetAroundVerb(s, verbs);
}

/// <summary>Screen yaad: pehle dekhi halat ka fingerprint,
/// badli cheez pehchanna, ghalat window guard.</summary>
public static class ScreenMemory
{
    public static string Fingerprint(UiDigest d)
    {
        var sb = new StringBuilder();
        sb.Append(d.WindowTitle).Append('|')
          .Append(d.ProcessName);
        foreach (var e in d.Elements)
            sb.Append('|').Append(e.Name).Append(':')
              .Append(e.ControlType).Append(':')
              .Append(e.Enabled ? '1' : '0');
        return Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    public sealed record Diff(
        bool WindowChanged, IReadOnlyList<string> Added,
        IReadOnlyList<string> Removed, string Summary);

    public static Diff Compare(UiDigest before, UiDigest after)
    {
        static HashSet<string> Names(UiDigest d) =>
            d.Elements.Select(e => e.Name)
             .Where(n => n.Length > 0)
             .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var b = Names(before);
        var a = Names(after);
        var added = a.Except(b,
            StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        var removed = b.Except(a,
            StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        bool winChanged = !string.Equals(before.WindowTitle,
            after.WindowTitle,
            StringComparison.OrdinalIgnoreCase);
        var summary = winChanged
            ? $"Window badli: \"{before.WindowTitle}\" -> " +
              $"\"{after.WindowTitle}\""
            : added.Count + removed.Count == 0
                ? "Screen waisi hi hai, kuch nahi badla"
                : $"+{added.Count} naye, -{removed.Count} gaye";
        return new Diff(winChanged, added, removed, summary);
    }

    /// <summary>Ghalat window par action kabhi nahi: expected
    /// window/process match na ho to saaf wajah ke saath rukna.</summary>
    public static string? WindowGuard(UiDigest d,
        string? expectWindow, string? expectProcess)
    {
        if (!string.IsNullOrWhiteSpace(expectWindow) &&
            !d.WindowTitle.Contains(expectWindow,
                StringComparison.OrdinalIgnoreCase))
            return $"Ghalat window samne hai: \"{d.WindowTitle}\" " +
                $"({d.ProcessName}), chahiye thi \"{expectWindow}\" " +
                "— action nahi kiya.";
        if (!string.IsNullOrWhiteSpace(expectProcess) &&
            !d.ProcessName.Contains(expectProcess,
                StringComparison.OrdinalIgnoreCase))
            return $"Ghalat app samne hai: {d.ProcessName}, " +
                $"chahiye thi {expectProcess} — action nahi kiya.";
        return null;
    }
}

/// <summary>Khud sambhalna: element na mile to hadd ke andar
/// alternate naam (Urdu/English joray) try, duplicate action
/// nahi — sirf tab jab pehla action chala hi na ho.</summary>
public static class Recovery
{
    private static readonly (string A, string B)[] Pairs =
    {
        ("Settings", "Tazimaat"), ("Search", "Talash"),
        ("Save", "Mehfooz"), ("Close", "Band"),
        ("Open", "Kholo"), ("Back", "Wapas"),
        ("Next", "Agla"), ("Delete", "Hatayein"),
        ("Send", "Bhejein"), ("Reply", "Jawab"),
        ("Comments", "Tabsaray"), ("Inbox", "Paigham"),
        ("Update", "Taza"), ("Login", "Dakhil"),
        ("Home", "Ghar"), ("Profile", "Shakhsiyat"),
    };

    public static IReadOnlyList<string> AlternateNames(
        string name)
    {
        var list = new List<string>();
        foreach (var (a, b) in Pairs)
        {
            if (name.Contains(a,
                    StringComparison.OrdinalIgnoreCase))
                list.Add(name.Replace(a, b,
                    StringComparison.OrdinalIgnoreCase));
            if (name.Contains(b,
                    StringComparison.OrdinalIgnoreCase))
                list.Add(name.Replace(b, a,
                    StringComparison.OrdinalIgnoreCase));
        }
        // Contains wala naram match bhi ek alternate hai.
        var first = name.Split(' ')[0];
        if (first.Length >= 3 &&
            !string.Equals(first, name,
                StringComparison.OrdinalIgnoreCase))
            list.Add(first);
        return list.Distinct(
            StringComparer.OrdinalIgnoreCase).Take(3).ToList();
    }

    /// <summary>Recovery ladder tartib: wait, alternate naam,
    /// scroll, phir wajah+resume. Click/type duplicate kabhi
    /// nahi: action chal chuka ho to dobara nahi.</summary>
    public static IReadOnlyList<string> Ladder(
        bool actionAlreadyRan) => actionAlreadyRan
        ? new[] { "verify", "report" }
        : new[] { "wait", "alternate", "scroll", "report" };
}

/// <summary>Digest cache: tez screen samajh. Thori dair purana
/// digest dobara istemal, action ke baad cache saaf taake
/// purani halat par action na ho.</summary>
public sealed class DigestCache
{
    private readonly object _lock = new();
    private UiDigest? _cached;
    private DateTimeOffset _at;
    public int Hits { get; private set; }
    public int Misses { get; private set; }
    public static readonly TimeSpan Ttl =
        TimeSpan.FromMilliseconds(800);

    public bool TryGet(DateTimeOffset now, out UiDigest digest)
    {
        lock (_lock)
        {
            if (_cached is not null && now - _at <= Ttl)
            {
                Hits++;
                digest = _cached;
                return true;
            }
            Misses++;
            digest = null!;
            return false;
        }
    }

    /// <summary>max ke hisaab se hit: cache wala digest is
    /// max ko poora kare tab hi hit — truncated digest sirf
    /// tab jab us ke elements >= max hon; truncated na ho to
    /// woh poori screen hai, har max ke liye hit (chhoti
    /// screen par bhi). Zyada elements hon to max tak trim
    /// karke do, manga gaya max kabhi paar nahi. Hit gintee
    /// sirf asal hit par barhti hai.</summary>
    public bool TryGetFor(int max, DateTimeOffset now,
        out UiDigest digest)
    {
        lock (_lock)
        {
            if (_cached is not null && now - _at <= Ttl &&
                (!_cached.Truncated ||
                 _cached.Elements.Count >= max))
            {
                Hits++;
                digest = _cached.Elements.Count <= max
                    ? _cached
                    : _cached with
                    {
                        Elements = _cached.Elements
                            .Take(max).ToList(),
                        Truncated = true,
                    };
                return true;
            }
            Misses++;
            digest = null!;
            return false;
        }
    }

    public void Put(UiDigest digest, DateTimeOffset now)
    {
        lock (_lock) { _cached = digest; _at = now; }
    }

    public void Invalidate()
    {
        lock (_lock) { _cached = null; }
    }
}

/// <summary>Muse jaisi report: kya samjha, plan, ho gaya,
/// baqi, wajah — Roman Urdu, gintee ke saath.</summary>
public static class AdvanceReport
{
    public static string Build(string understood,
        IReadOnlyList<string> plan,
        IReadOnlyList<string> done,
        IReadOnlyList<string> remaining,
        string? reason, long durationMs, int roundtrips)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Kya samjha: " + understood);
        if (plan.Count > 0)
            sb.AppendLine("Plan: " + string.Join(" -> ", plan));
        sb.AppendLine($"Ho gaya ({done.Count}): " +
            (done.Count == 0 ? "kuch nahi"
                : string.Join("; ", done)));
        sb.AppendLine($"Baqi ({remaining.Count}): " +
            (remaining.Count == 0 ? "kuch nahi"
                : string.Join("; ", remaining)));
        if (!string.IsNullOrWhiteSpace(reason))
            sb.AppendLine("Wajah: " + reason);
        sb.Append($"Waqt {durationMs}ms, roundtrip {roundtrips}.");
        return sb.ToString();
    }
}
