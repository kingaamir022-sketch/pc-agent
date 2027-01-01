namespace PcAgent.Core;

/// <summary>
/// v0.11.0 element-first operator (Aamir: "isko apni trha advance
/// bno, yh kam asy krta hy ky jasy kisi anzan bchy ko chlany ko
/// dydiya ho").
///
/// Jad masla: agent andhay coordinate click karta tha — 150%
/// scaling par screenshot ka naapa hua point asal button se hat
/// jata tha (topbar y176 bookmarks par gaya, asal y250), har step
/// screenshot + roundtrip, typing ka pehla harf gir jata tha.
///
/// Naya tareeqa: Windows UI Automation se foreground window ke
/// elements (naam, automationId, controlType, bounds, patterns)
/// parho, element NAAM/role/id se dhoondo, Invoke/Value/Selection/
/// Toggle pattern se chalao; physical click sirf element ke asal
/// center par DPI-correct fallback hai, aur click se pehle
/// element-under-point confirm hota hai. Coordinate sirf tab jab
/// element mile hi na — aur tab bhi scale metadata + cursor
/// readback ke saath.
///
/// Yeh file pure logic hai (matching, mapping, digest chhota
/// karna) taake Linux par unit test ho; asal UIA Windows layer
/// mein hai (PcAgent.App/UiAutomationLayer.cs).
/// </summary>

/// <summary>Ek UI element ki pehchan + halat (digest entry).</summary>
public sealed record UiElementInfo(
    string Name,
    string AutomationId,
    string ControlType,
    string ClassName,
    int X, int Y, int Width, int Height,
    bool Enabled,
    bool Offscreen,
    bool Focused,
    bool IsPassword,
    IReadOnlyList<string> Patterns,
    string? Value,
    int Depth,
    int Index,
    // Digest payload chhota rakhne ke liye Value 200 char par
    // kata hota hai. Kata hua Value kabhi asal field value
    // samajh kar overwrite/readback nahi karna — yahi flag
    // batata hai ke Value adhoora hai (overwrite ki jad).
    bool ValueTruncated = false)
{
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;
    public bool HasPattern(string pattern) =>
        Patterns.Any(p => string.Equals(p, pattern,
            StringComparison.OrdinalIgnoreCase));
}

/// <summary>Display ki asal halat: physical pixels + scale.
/// Screenshot logical size mein ata hai; coordinate mapping isi
/// scale se hoti hai, andazay se kabhi nahi.</summary>
public sealed record UiDisplayInfo(
    int PhysicalWidth, int PhysicalHeight,
    double Scale,
    int CursorX, int CursorY)
{
    public int LogicalWidth => (int)Math.Round(PhysicalWidth / Scale);
    public int LogicalHeight => (int)Math.Round(PhysicalHeight / Scale);
}

/// <summary>Foreground window ka chhota element digest.</summary>
public sealed record UiDigest(
    string WindowTitle,
    string ProcessName,
    UiDisplayInfo Display,
    IReadOnlyList<UiElementInfo> Elements,
    bool Truncated,
    UiElementInfo? Focused);

/// <summary>Element dhoondne ki query: naam (exact ya contains),
/// automationId, controlType, className — jo dein wahi match.
/// Index: ek jaisay kai hon to konsa (0-based).</summary>
public sealed record UiQuery(
    string? Name = null,
    string? NameContains = null,
    string? AutomationId = null,
    string? ControlType = null,
    string? ClassName = null,
    int Index = 0)
{
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Name) &&
        string.IsNullOrWhiteSpace(NameContains) &&
        string.IsNullOrWhiteSpace(AutomationId) &&
        string.IsNullOrWhiteSpace(ControlType) &&
        string.IsNullOrWhiteSpace(ClassName);

    public string Describe() =>
        string.Join(", ", new[]
        {
            Name is null ? null : $"naam \"{Name}\"",
            NameContains is null ? null
                : $"naam mein \"{NameContains}\"",
            AutomationId is null ? null : $"id \"{AutomationId}\"",
            ControlType is null ? null : $"type {ControlType}",
            ClassName is null ? null : $"class {ClassName}",
        }.Where(s => s is not null));
}

/// <summary>Element par action ki darkhwast.</summary>
public sealed record UiActionRequest(
    string Action,               // click|type|select|toggle|focus|scroll
    UiQuery Query,
    string? Text = null,
    bool ClearFirst = false,
    string Button = "left",
    int Count = 1,
    int ScrollDeltaY = 0);

/// <summary>Action ka saboot: konsa element, konsi strategy
/// chali (invoke/value/selection/toggle/center-click/keyboard),
/// kitni koshish, typing readback exact mila ya nahi.</summary>
public sealed record UiActionResult(
    bool Ok,
    string Strategy,
    int Attempts,
    UiElementInfo? Element,
    string? Readback,
    bool? ReadbackExact,
    string Detail);

public static class UiMatching
{
    /// <summary>Query se match karne walay elements, behtareen
    /// pehle: exact naam > naam-shuru > contains; enabled aur
    /// onscreen pehle; chhota (specific) element baray container
    /// se pehle. Password field type ke liye kabhi match nahi.</summary>
    public static List<UiElementInfo> Find(
        IEnumerable<UiElementInfo> elements, UiQuery query)
    {
        var scored = new List<(int Score, UiElementInfo El)>();
        foreach (var el in elements)
        {
            int score = Score(el, query);
            if (score >= 0) scored.Add((score, el));
        }
        return scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => (long)s.El.Width * s.El.Height)
            .ThenBy(s => s.El.Index)
            .Select(s => s.El)
            .ToList();
    }

    public static UiElementInfo? FindOne(
        IEnumerable<UiElementInfo> elements, UiQuery query)
    {
        var all = Find(elements, query);
        return query.Index >= 0 && query.Index < all.Count
            ? all[query.Index] : null;
    }

    private static int Score(UiElementInfo el, UiQuery q)
    {
        int score = 0;
        if (!string.IsNullOrWhiteSpace(q.AutomationId))
        {
            if (!string.Equals(el.AutomationId, q.AutomationId,
                    StringComparison.OrdinalIgnoreCase))
                return -1;
            score += 100;
        }
        if (!string.IsNullOrWhiteSpace(q.Name))
        {
            if (string.Equals(el.Name, q.Name,
                    StringComparison.OrdinalIgnoreCase))
                score += 80;
            else if (el.Name.StartsWith(q.Name,
                    StringComparison.OrdinalIgnoreCase))
                score += 50;
            else if (el.Name.Contains(q.Name,
                    StringComparison.OrdinalIgnoreCase))
                score += 30;
            else return -1;
        }
        if (!string.IsNullOrWhiteSpace(q.NameContains))
        {
            if (!el.Name.Contains(q.NameContains,
                    StringComparison.OrdinalIgnoreCase) &&
                !(el.Value?.Contains(q.NameContains,
                    StringComparison.OrdinalIgnoreCase) ?? false))
                return -1;
            score += 30;
        }
        if (!string.IsNullOrWhiteSpace(q.ControlType))
        {
            if (!string.Equals(el.ControlType, q.ControlType,
                    StringComparison.OrdinalIgnoreCase))
                return -1;
            score += 20;
        }
        if (!string.IsNullOrWhiteSpace(q.ClassName))
        {
            if (!string.Equals(el.ClassName, q.ClassName,
                    StringComparison.OrdinalIgnoreCase))
                return -1;
            score += 10;
        }
        if (el.Enabled) score += 5;
        if (!el.Offscreen) score += 5;
        if (el.Width > 0 && el.Height > 0) score += 2;
        return score;
    }

    /// <summary>Digest chhota rakho: bekaar container (naam/id/
    /// pattern kuch nahi) hatao, hadd se zyada hon to interactive
    /// pehle. Screenshot ki jagah yahi digest jata hai — chhota,
    /// tez, aur naam ke saath.</summary>
    public static (List<UiElementInfo> Kept, bool Truncated)
        TrimDigest(IReadOnlyList<UiElementInfo> elements, int max)
    {
        var useful = elements.Where(el =>
            el.Name.Length > 0 || el.AutomationId.Length > 0 ||
            el.Patterns.Count > 0 || el.Focused).ToList();
        if (useful.Count <= max) return (useful, false);
        var ranked = useful
            .OrderByDescending(el => el.Focused)
            // Patti ka Samne dekho/Background button digest
            // trim mein kabhi na katay — naam se click ka
            // yahi rasta hai.
            .ThenByDescending(el => el.Name is
                "Samne dekho" or "Background")
            .ThenBy(el => el.Depth)
            .ThenByDescending(el => el.Patterns.Count > 0)
            .ThenByDescending(el => el.Enabled && !el.Offscreen)
            .ThenBy(el => el.Index)
            .Take(max)
            .OrderBy(el => el.Index)
            .ToList();
        return (ranked, true);
    }

    /// <summary>Digest ke liye raw collect ki hadd: manga gaya
    /// max jitna, us se kuch zyada (TrimDigest bekaar container
    /// hatata aur interactive pehle rakhta hai) lekin kabhi
    /// poora 2500 wala tree nahi jab max chhota ho. Pehle har
    /// digest 2500 tak collect karta tha chahe max 50 ho.</summary>
    public static int CollectLimit(int maxElements) =>
        Math.Clamp(maxElements * 4, 100, 2500);

    /// <summary>Point ke neeche sab se specific (chhota) element
    /// jo point ko cover kare — coordinate click se pehle confirm
    /// ke click asal mein kis par parega.</summary>
    public static UiElementInfo? AtPoint(
        IEnumerable<UiElementInfo> elements, int x, int y) =>
        elements
            .Where(el => el.Width > 0 && el.Height > 0 &&
                x >= el.X && x < el.X + el.Width &&
                y >= el.Y && y < el.Y + el.Height)
            .OrderBy(el => (long)el.Width * el.Height)
            .ThenByDescending(el => el.Depth)
            .FirstOrDefault();

    /// <summary>Do element ek hi hain? Khali naam/id kabhi
    /// pehchan nahi banta — do alag khali-naam element "same"
    /// maan kar andha click nahi hoga.</summary>
    public static bool SameElement(
        UiElementInfo? a, UiElementInfo? b)
    {
        if (a is null || b is null) return false;
        if (a.AutomationId.Length > 0 &&
            string.Equals(a.AutomationId, b.AutomationId,
                StringComparison.OrdinalIgnoreCase))
            return true;
        if (a.Name.Length > 0 &&
            string.Equals(a.Name, b.Name,
                StringComparison.OrdinalIgnoreCase))
            return true;
        // Naam dono khali hon to bounds+type hi pehchan hai;
        // naam mukhtalif ho to bounds milne par bhi same nahi.
        return a.Name.Length == 0 && b.Name.Length == 0 &&
            a.Width > 0 && a.Height > 0 &&
            Math.Abs(a.X - b.X) <= 2 &&
            Math.Abs(a.Y - b.Y) <= 2 &&
            Math.Abs(a.Width - b.Width) <= 2 &&
            Math.Abs(a.Height - b.Height) <= 2 &&
            string.Equals(a.ControlType, b.ControlType,
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Keyboard focus asal target par hai? Wahi
    /// element, ya target ke andar wala inner editor (bounds
    /// target ke andar). Focus mismatch ho to Ctrl+A/Delete
    /// kabhi nahi — woh doosri field/document saaf kar dega.</summary>
    public static bool FocusMatches(
        UiElementInfo target, UiElementInfo? focused)
    {
        if (focused is null || focused.IsPassword) return false;
        if (target.AutomationId.Length > 0 &&
            string.Equals(target.AutomationId,
                focused.AutomationId,
                StringComparison.OrdinalIgnoreCase))
            return true;
        bool sameBounds =
            Math.Abs(target.X - focused.X) <= 2 &&
            Math.Abs(target.Y - focused.Y) <= 2 &&
            Math.Abs(target.Width - focused.Width) <= 2 &&
            Math.Abs(target.Height - focused.Height) <= 2;
        if (sameBounds && target.Name.Length > 0 &&
            string.Equals(target.Name, focused.Name,
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(target.ControlType,
                focused.ControlType,
                StringComparison.OrdinalIgnoreCase))
            return true;
        // Inner editor: focused bounds target ke andar aur
        // target ka khasa hissa (bara container ho to andar
        // ki koi doosri field match nahi banegi).
        return target.Width > 0 && target.Height > 0 &&
            focused.Width > 0 && focused.Height > 0 &&
            (long)focused.Width * focused.Height * 4 >=
                (long)target.Width * target.Height &&
            focused.X >= target.X - 2 &&
            focused.Y >= target.Y - 2 &&
            focused.X + focused.Width <=
                target.X + target.Width + 2 &&
            focused.Y + focused.Height <=
                target.Y + target.Height + 2;
    }
}

/// <summary>Element click ka fallback faisla (pure, testable).
/// Center physical click sirf tab jab point ke neeche wahi
/// element confirm ho — under null/mismatch par andha click
/// kabhi nahi. Focus+Enter sirf left single click ka fallback
/// hai; right/double click Enter se kabhi nahi hoga (Enter
/// khol dega, context menu/double-click nahi banega) — woh
/// saaf refuse hoga.</summary>
public enum ClickFallback { CenterClick, KeyboardEnter, Refuse }

public static class UiClickPlan
{
    public static (ClickFallback Action, string Reason) Decide(
        string button, int count, UiElementInfo info,
        UiElementInfo? under)
    {
        bool leftSingle =
            string.Equals(button, "left",
                StringComparison.OrdinalIgnoreCase) && count == 1;
        if (info.Width > 0 && info.Height > 0 && !info.Offscreen)
        {
            if (UiMatching.SameElement(info, under))
                return (ClickFallback.CenterClick,
                    "point ke neeche wahi element confirm hai");
            if (leftSingle)
                return (ClickFallback.KeyboardEnter,
                    under is null
                        ? "point ke neeche element confirm nahi " +
                          "hua — andha center click nahi, " +
                          "focus+Enter"
                        : "point ke neeche doosra element hai — " +
                          "andha center click nahi, focus+Enter");
            return (ClickFallback.Refuse,
                under is null
                    ? "point ke neeche element confirm nahi hua"
                    : $"point ke neeche \"{under.Name}\" " +
                      $"({under.ControlType}) hai, " +
                      $"\"{info.Name}\" nahi");
        }
        if (leftSingle)
            return (ClickFallback.KeyboardEnter,
                "element screen par nazar nahi — focus+Enter");
        return (ClickFallback.Refuse,
            "element screen par nazar nahi hai");
    }
}

/// <summary>Coordinate mapping: screenshot (logical/image) point
/// ko physical point mein scale se badlo. 150% par image 1280
/// wide ho to physical = image * (1920/1280). Andaza kabhi nahi:
/// scale display se ata hai.</summary>
public static class CoordinateMap
{
    public static (int X, int Y) ImageToPhysical(
        int imageX, int imageY, int imageWidth, int imageHeight,
        int physicalWidth, int physicalHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0)
            return (imageX, imageY);
        int x = (int)Math.Round(
            imageX * (double)physicalWidth / imageWidth);
        int y = (int)Math.Round(
            imageY * (double)physicalHeight / imageHeight);
        return (Math.Clamp(x, 0, Math.Max(0, physicalWidth - 1)),
                Math.Clamp(y, 0, Math.Max(0, physicalHeight - 1)));
    }

    /// <summary>Screenshot image point -> physical point,
    /// region ke saath: physical = origin + image point *
    /// (region size / image size). Full screenshot par region
    /// = poori screen, origin 0,0. Region screenshot par yahi
    /// hisaab sahi hai; sirf screen size se hisaab region par
    /// ghalat jagah click karega. Dims ghalat hon to caller
    /// pehle validate kare — yahan andaza nahi, point waisa
    /// hi wapas nahi jayega balkay region origin par rukega
    /// sirf jab image dims hi na hon (caller refuse karega).</summary>
    public static (int X, int Y) ImageRegionToPhysical(
        int imageX, int imageY, int imageWidth, int imageHeight,
        int originX, int originY,
        int regionWidth, int regionHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0 ||
            regionWidth <= 0 || regionHeight <= 0)
            return (originX, originY);
        int x = originX + (int)Math.Round(
            imageX * (double)regionWidth / imageWidth);
        int y = originY + (int)Math.Round(
            imageY * (double)regionHeight / imageHeight);
        return (Math.Clamp(x, originX,
                    originX + regionWidth - 1),
                Math.Clamp(y, originY,
                    originY + regionHeight - 1));
    }

    public static (int X, int Y) LogicalToPhysical(
        int logicalX, int logicalY, double scale) =>
        scale <= 0
            ? (logicalX, logicalY)
            : ((int)Math.Round(logicalX * scale),
               (int)Math.Round(logicalY * scale));

    public static (int X, int Y) PhysicalToLogical(
        int physicalX, int physicalY, double scale) =>
        scale <= 0
            ? (physicalX, physicalY)
            : ((int)Math.Round(physicalX / scale),
               (int)Math.Round(physicalY / scale));
}

/// <summary>Typing readback jaanch: field ki asal value darkhwast
/// se exact milti hai ya nahi. Pehla harf gira ho to yahi pakarta
/// hai (value chhoti / shuru mukhtalif).</summary>
public static class TypingVerify
{
    public static bool Exact(string? readback, string expected) =>
        readback is not null &&
        string.Equals(readback, expected, StringComparison.Ordinal);

    /// <summary>Append typing: readback expected par khatam ho
    /// aur us se pehle wala hissa purani value ho.</summary>
    public static bool Appended(
        string? readback, string before, string typed) =>
        readback is not null &&
        string.Equals(readback, before + typed,
            StringComparison.Ordinal);

    public static string Explain(string? readback, string expected)
    {
        if (readback is null)
            return "readback nahi mila (field value nahi deta)";
        if (Exact(readback, expected))
            return "readback exact match";
        if (expected.Length > 1 &&
            string.Equals(readback, expected[1..],
                StringComparison.Ordinal))
            return "pehla harf gir gaya tha";
        return $"readback mukhtalif hai (lambai {readback.Length}, " +
               $"chahiye {expected.Length})";
    }
}

/// <summary>Typing ka mehfooz hisaab (pure, testable).
/// Append mein purani (before) value hamesha mehfooz: round 2
/// repair bhi before+text hi likhega, sirf naya text nahi —
/// warna Ctrl+A purana text mita dega. Before maloom hi na ho
/// (value pattern nahi / kata hua 200-char digest value) to
/// expected/repair maloom nahi: null, aur caller Ctrl+A wala
/// repair bilkul nahi karega.</summary>
public static class TypingPlan
{
    /// <summary>Field ki aakhri value jo honi chahiye.
    /// Clear par sirf naya text; append par before+text;
    /// before maloom na ho to null (andaza nahi).</summary>
    public static string? Expected(
        bool clearFirst, string? beforeFull, string text) =>
        clearFirst ? text
        : beforeFull is null ? null
        : beforeFull + text;

    /// <summary>Ctrl+A+Delete ke baad jo likhna hai taake
    /// before mehfooz rahe. Null = repair mehfooz nahi,
    /// Ctrl+A bilkul mat karo: before maloom nahi, ya before
    /// mein newline/tab hai (keyboard se dobara likhne par
    /// Enter/Tab dab jayega, form submit/focus badal sakta
    /// hai — purana text waisa hi chhodna behtar hai).</summary>
    public static string? RepairText(
        bool clearFirst, string? beforeFull, string text)
    {
        if (clearFirst) return text;
        if (beforeFull is null) return null;
        if (beforeFull.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0)
            return null;
        return beforeFull + text;
    }
}

/// <summary>Readback poll: sust app/web field value dair se
/// update karta hai; ek hi foran readback par mismatch maan
/// kar Ctrl+A repair chalana ghalat hai. Exact milte hi ruk
/// jao, warna hadd tak thori thori dair se dobara parho.</summary>
public static class ReadbackPoll
{
    public static async Task<(string? Last, bool Exact, int Reads)>
        UntilExactAsync(Func<Task<string?>> read, string expected,
            int timeoutMs, int intervalMs, CancellationToken ct,
            Func<int, Task>? delay = null)
    {
        delay ??= ms => Task.Delay(ms, ct);
        string? last = null;
        int reads = 0;
        int waited = 0;
        while (true)
        {
            last = await read().ConfigureAwait(false);
            reads++;
            if (TypingVerify.Exact(last, expected))
                return (last, true, reads);
            if (waited >= timeoutMs)
                return (last, false, reads);
            int step = Math.Min(
                Math.Max(1, intervalMs), timeoutMs - waited);
            await delay(step).ConfigureAwait(false);
            waited += step;
        }
    }
}
