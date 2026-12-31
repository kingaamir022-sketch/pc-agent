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
    int Index)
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
            .ThenByDescending(el => el.Patterns.Count > 0)
            .ThenByDescending(el => el.Enabled && !el.Offscreen)
            .ThenBy(el => el.Index)
            .Take(max)
            .OrderBy(el => el.Index)
            .ToList();
        return (ranked, true);
    }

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
