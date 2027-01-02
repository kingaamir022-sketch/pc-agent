using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// v0.11.0 element-first operator — Windows UI Automation.
///
/// Purana tareeqa andha coordinate click tha: 150% scaling par
/// screenshot se naapa point asal button se hat jata tha.
/// Ab: foreground window ka element tree parho (naam/id/type/
/// bounds/patterns), element naam se dhoondo, pattern se chalao
/// (Invoke/Value/Selection/Toggle), physical click sirf element
/// center par aakhri fallback — woh bhi element-under-point
/// confirm karke. Typing ValuePattern/readback se pakki,
/// password field mein kabhi nahi.
/// </summary>
public sealed partial class WindowsOsLayer
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointStruct point);
    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct { public int X, Y; }

    private UiDisplayInfo DisplayInfo()
    {
        var screen = Screen.PrimaryScreen?.Bounds ??
            new Rectangle(0, 0, 1920, 1080);
        double scale = 1.0;
        try
        {
            var hwnd = GetForegroundWindow();
            uint dpi = hwnd != IntPtr.Zero
                ? GetDpiForWindow(hwnd) : 96;
            if (dpi > 0) scale = dpi / 96.0;
        }
        catch { }
        int cx = 0, cy = 0;
        try
        {
            if (GetCursorPos(out var pt)) { cx = pt.X; cy = pt.Y; }
        }
        catch { }
        return new UiDisplayInfo(screen.Width, screen.Height,
            Math.Round(scale, 3), cx, cy);
    }

    public Task<UiDisplayInfo> UiDisplayAsync(CancellationToken ct) =>
        Task.FromResult(DisplayInfo());

    // Element null = Win32 fallback element (UIA initializer
    // fail ho to Hwnd se click/type hoga, digest khali nahi).
    private sealed record Collected(
        AutomationElement? Element, UiElementInfo Info,
        IntPtr Hwnd = default);

    private static string PatternName(AutomationPattern p) =>
        p == InvokePattern.Pattern ? "invoke"
        : p == ValuePattern.Pattern ? "value"
        : p == SelectionItemPattern.Pattern ? "selectionItem"
        : p == TogglePattern.Pattern ? "toggle"
        : p == ExpandCollapsePattern.Pattern ? "expandCollapse"
        : p == ScrollPattern.Pattern ? "scroll"
        : p == TextPattern.Pattern ? "text"
        : p.ProgrammaticName.Replace("PatternIdentifiers.Pattern",
            "").ToLowerInvariant();

    private static T Safe<T>(Func<T> read, T fallback)
    {
        try { return read(); } catch { return fallback; }
    }

    /// <summary>Element info har property alag mehfooz: ek
    /// property fail ho to poora element/tree gayab nahi
    /// hoga (elements=0 wali jad: root par ek exception aur
    /// saara digest khali, windowTitle bhi khali).</summary>
    private static UiElementInfo ToInfo(AutomationElement el,
        int depth, int index)
    {
        var cur = el.Current;
        var rect = Safe(() => cur.BoundingRectangle,
            System.Windows.Rect.Empty);
        var patterns = Safe(() => el.GetSupportedPatterns()
            .Select(PatternName).Distinct().ToList(),
            new List<string>());
        string? value = null;
        bool valueTruncated = false;
        if (!Safe(() => cur.IsPassword, false) &&
            Safe(() => el.TryGetCurrentPattern(
                ValuePattern.Pattern, out var vpObj) &&
                vpObj is ValuePattern, false) &&
            el.TryGetCurrentPattern(ValuePattern.Pattern,
                out var vpObj2) &&
            vpObj2 is ValuePattern valuePattern)
        {
            try
            {
                var v = valuePattern.Current.Value ?? "";
                valueTruncated = v.Length > 200;
                value = valueTruncated ? v[..200] : v;
            }
            catch { }
        }
        return new UiElementInfo(
            Safe(() => cur.Name, "") ?? "",
            Safe(() => cur.AutomationId, "") ?? "",
            Safe(() => cur.ControlType?.ProgrammaticName
                .Replace("ControlType.", ""), "") ?? "",
            Safe(() => cur.ClassName, "") ?? "",
            double.IsInfinity(rect.X) || double.IsNaN(rect.X)
                ? 0 : (int)Math.Round(rect.X),
            double.IsInfinity(rect.Y) || double.IsNaN(rect.Y)
                ? 0 : (int)Math.Round(rect.Y),
            double.IsInfinity(rect.Width) ||
                double.IsNaN(rect.Width)
                ? 0 : (int)Math.Round(rect.Width),
            double.IsInfinity(rect.Height) ||
                double.IsNaN(rect.Height)
                ? 0 : (int)Math.Round(rect.Height),
            Safe(() => cur.IsEnabled, false),
            Safe(() => cur.IsOffscreen, false),
            Safe(() => cur.HasKeyboardFocus, false),
            Safe(() => cur.IsPassword, false),
            patterns, value, depth, index,
            valueTruncated);
    }

    /// <summary>CacheRequest se bhara element parho: har
    /// property/pattern Cached se — ek bulk fetch, har
    /// property par alag cross-process roundtrip nahi. Cache
    /// mein na ho/stale ho to Current par fallback.</summary>
    private static UiElementInfo ToInfoCached(
        AutomationElement el, int depth, int index)
    {
        try
        {
            var cur = el.Cached;
            var rect = cur.BoundingRectangle;
            var patterns = new List<string>();
            string? value = null;
            void Pattern(AutomationPattern pat, string name)
            {
                if (el.TryGetCachedPattern(pat, out var o) &&
                    o is not null)
                {
                    patterns.Add(name);
                    if (pat == ValuePattern.Pattern &&
                        !cur.IsPassword &&
                        o is ValuePattern vp)
                    {
                        try
                        {
                            var v = vp.Cached.Value ?? "";
                            value = v.Length > 200
                                ? v[..200] : v;
                        }
                        catch { }
                    }
                }
            }
            Pattern(InvokePattern.Pattern, "invoke");
            Pattern(ValuePattern.Pattern, "value");
            Pattern(SelectionItemPattern.Pattern,
                "selectionItem");
            Pattern(TogglePattern.Pattern, "toggle");
            Pattern(ExpandCollapsePattern.Pattern,
                "expandCollapse");
            Pattern(ScrollPattern.Pattern, "scroll");
            Pattern(TextPattern.Pattern, "text");
            return new UiElementInfo(
                cur.Name ?? "",
                cur.AutomationId ?? "",
                cur.ControlType?.ProgrammaticName
                    .Replace("ControlType.", "") ?? "",
                cur.ClassName ?? "",
                double.IsInfinity(rect.X)
                    ? 0 : (int)Math.Round(rect.X),
                double.IsInfinity(rect.Y)
                    ? 0 : (int)Math.Round(rect.Y),
                double.IsInfinity(rect.Width)
                    ? 0 : (int)Math.Round(rect.Width),
                double.IsInfinity(rect.Height)
                    ? 0 : (int)Math.Round(rect.Height),
                cur.IsEnabled, cur.IsOffscreen,
                cur.HasKeyboardFocus, cur.IsPassword,
                patterns, value, depth, index);
        }
        catch
        {
            return ToInfo(el, depth, index);
        }
    }

    /// <summary>Foreground window ke elements ikatthe karo.
    /// CacheRequest ASAL istemal: root/child/sibling sab cache
    /// ke saath liye jate hain aur properties/patterns Cached
    /// se parhe jate hain — pehle cache bana kar phenk diya
    /// jata tha aur har property Current se alag roundtrip
    /// mein ati thi. Waqt hadd 2.5s, raw hadd maxRaw (queue
    /// bhi hadd ke andar, result+queue kabhi maxRaw se zyada
    /// nahi).</summary>
    private static bool _uiaPreloaded;
    private static void PreloadUiaProviders()
    {
        if (_uiaPreloaded) return;
        _uiaPreloaded = true;
        // Single-file bundle se providers pehle load karo:
        // Automation ka initializer file path se load karta
        // hai, pehle se loaded assembly mil jaye to woh
        // rasta nahi leta.
        try
        {
            System.Reflection.Assembly.Load(
                "UIAutomationClientSideProviders");
        }
        catch { }
        try
        {
            var dir = AppContext.BaseDirectory;
            var path = System.IO.Path.Combine(dir,
                "UIAutomationClientSideProviders.dll");
            if (System.IO.File.Exists(path))
                System.Reflection.Assembly.LoadFrom(path);
        }
        catch { }
    }

    private List<Collected> CollectElements(int maxRaw = 2500)
    {
        maxRaw = Math.Clamp(maxRaw, 10, 2500);
        PreloadUiaProviders();
        try
        {
            return CollectElementsUia(maxRaw);
        }
        catch
        {
            // UIA type initializer phir bhi fail ho to
            // ui.digest/ui.click marna nahi chahiye:
            // Win32 child-window tree se naam/bounds wala
            // asal digest, click BM_CLICK/center se.
            return CollectElementsWin32(maxRaw);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(
        IntPtr hWnd, EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(
        IntPtr hWnd, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(
        IntPtr hWnd, out RectStruct rect);
    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();
    [StructLayout(LayoutKind.Sequential)]
    private struct RectStruct
    { public int Left, Top, Right, Bottom; }

    private List<Collected> CollectElementsWin32(int maxRaw)
    {
        var result = new List<Collected>();
        var roots = new List<IntPtr>();
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero) roots.Add(fg);
        foreach (var pill in OwnPillWindows(fg))
            roots.Add(pill);
        void Add(IntPtr h, int depth)
        {
            if (result.Count >= maxRaw) return;
            var nameSb = new System.Text.StringBuilder(512);
            GetWindowText(h, nameSb, nameSb.Capacity);
            var classSb = new System.Text.StringBuilder(256);
            GetClassName(h, classSb, classSb.Capacity);
            GetWindowRect(h, out var r);
            var cls = classSb.ToString();
            var type = cls.Contains("Button",
                    StringComparison.OrdinalIgnoreCase)
                ? "Button"
                : cls.Contains("Edit",
                    StringComparison.OrdinalIgnoreCase)
                ? "Edit" : cls;
            result.Add(new Collected(null, new UiElementInfo(
                nameSb.ToString(), "", type, cls,
                r.Left, r.Top,
                Math.Max(0, r.Right - r.Left),
                Math.Max(0, r.Bottom - r.Top),
                IsWindowEnabled(h), !IsWindowVisible(h),
                GetFocus() == h, false,
                new List<string> { "win32" },
                type == "Edit" ? nameSb.ToString() : null,
                depth, result.Count), h));
        }
        foreach (var root in roots)
        {
            Add(root, 0);
            EnumChildWindows(root, (h, _) =>
            {
                Add(h, 1);
                return result.Count < maxRaw;
            }, IntPtr.Zero);
        }
        return result;
    }

    private List<Collected> CollectElementsUia(int maxRaw)
    {
        var hwnd = GetForegroundWindow();
        var pillWindows = OwnPillWindows(hwnd);
        // Patti ke liye jagah mehfooz: foreground tree
        // hadd bhar de tab bhi Samne button shamil ho.
        var result = CollectFromWindow(hwnd,
            pillWindows.Count > 0
                ? Math.Max(10, maxRaw - 10) : maxRaw);
        // Patti (PC Agent Status) alag topmost NOACTIVATE
        // window hai, foreground kabhi nahi banti — us ke
        // elements (Samne dekho/Background button) digest/
        // find/click mein lazmi shamil hon warna button
        // naam se kabhi nahi milta.
        foreach (var pillHwnd in pillWindows)
        {
            if (result.Count >= maxRaw) break;
            var extra = CollectFromWindow(pillHwnd,
                Math.Min(50, maxRaw - result.Count));
            foreach (var item in extra)
                result.Add(item with
                {
                    Info = item.Info with
                    {
                        Index = result.Count,
                    },
                });
        }
        return result;
    }

    private static List<IntPtr> OwnPillWindows(
        IntPtr foreground)
    {
        var list = new List<IntPtr>();
        try
        {
            var ownPid = (uint)Environment.ProcessId;
            EnumWindows((hWnd, _) =>
            {
                if (hWnd == foreground ||
                    !IsWindowVisible(hWnd))
                    return true;
                GetWindowThreadProcessId(hWnd, out uint pid);
                if (pid != ownPid) return true;
                var sb = new System.Text.StringBuilder(256);
                GetWindowText(hWnd, sb, sb.Capacity);
                if (sb.ToString() == "PC Agent Status")
                    list.Add(hWnd);
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return list;
    }

    private List<Collected> CollectFromWindow(IntPtr hwnd,
        int maxRaw)
    {
        var result = new List<Collected>();
        if (maxRaw <= 0) return result;

        var cache = new CacheRequest();
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.IsEnabledProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.HasKeyboardFocusProperty);
        cache.Add(AutomationElement.IsPasswordProperty);
        cache.Add(ValuePattern.ValueProperty);
        cache.Add(InvokePattern.Pattern);
        cache.Add(ValuePattern.Pattern);
        cache.Add(SelectionItemPattern.Pattern);
        cache.Add(TogglePattern.Pattern);
        cache.Add(ExpandCollapsePattern.Pattern);
        cache.Add(ScrollPattern.Pattern);
        cache.Add(TextPattern.Pattern);
        cache.TreeScope = TreeScope.Element;
        // Full mode: cached element par baad mein asal action
        // (Invoke/Value) bhi chal sakta hai.
        cache.AutomationElementMode =
            AutomationElementMode.Full;

        AutomationElement? root = null;
        try
        {
            root = hwnd != IntPtr.Zero
                ? AutomationElement.FromHandle(hwnd)
                : AutomationElement.RootElement;
        }
        catch { }
        if (root is null) return result;
        // Cache fail ho to baghair cache wala root hi sahi —
        // pehle GetUpdatedCache ki ek exception par poora
        // digest elements=0 ho jata tha (apni window par bhi).
        try { root = root.GetUpdatedCache(cache); }
        catch { /* asal root barqarar */ }

        var walker = TreeWalker.ControlViewWalker;
        var sw = Stopwatch.StartNew();
        var queue = new Queue<(AutomationElement El, int Depth)>();
        queue.Enqueue((root, 0));
        int index = 0;
        while (queue.Count > 0 && result.Count < maxRaw &&
               sw.ElapsedMilliseconds < 2500)
        {
            var (el, depth) = queue.Dequeue();
            // Info fail ho tab bhi bachay lazmi dekho: ek
            // kharab element poora subtree nahi khayega.
            try
            {
                result.Add(new Collected(el,
                    ToInfoCached(el, depth, index++)));
            }
            catch
            {
                try
                {
                    result.Add(new Collected(el,
                        ToInfo(el, depth, index++)));
                }
                catch { index++; }
            }
            if (depth >= 14) continue;
            if (result.Count + queue.Count >= maxRaw) continue;
            try
            {
                AutomationElement? child;
                try
                {
                    child = walker.GetFirstChild(el, cache);
                }
                catch
                {
                    child = walker.GetFirstChild(el);
                }
                while (child is not null &&
                       result.Count + queue.Count < maxRaw)
                {
                    queue.Enqueue((child, depth + 1));
                    AutomationElement? next;
                    try
                    {
                        next = walker.GetNextSibling(child, cache);
                    }
                    catch
                    {
                        next = walker.GetNextSibling(child);
                    }
                    child = next;
                }
            }
            catch { /* element gayab ho gaya, agla */ }
        }
        return result;
    }

    private (string Title, string Process) ForegroundNames(
        List<Collected> collected)
    {
        var root = collected.FirstOrDefault()?.Info;
        string process = "";
        try
        {
            var hwnd = GetForegroundWindow();
            GetWindowThreadProcessId(hwnd, out uint pid);
            process = Process.GetProcessById((int)pid).ProcessName;
        }
        catch { }
        var title = root?.Name ?? "";
        if (title.Length == 0 ||
            title == "PC Agent Status")
        {
            // UIA root naam na de to asal window title Win32
            // se — windowTitle khali kabhi nahi jab window hai.
            try
            {
                var hwnd = GetForegroundWindow();
                var sb = new System.Text.StringBuilder(512);
                if (hwnd != IntPtr.Zero)
                    GetWindowText(hwnd, sb, sb.Capacity);
                if (sb.Length > 0) title = sb.ToString();
            }
            catch { }
        }
        return (title, process);
    }

    public Task<UiDigest> UiDigestAsync(int maxElements,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            // Collect hadd manga gaya max ke hisaab se — max
            // 50 ho to poora 2500 wala tree nahi parhna.
            int collectMax = UiMatching.CollectLimit(maxElements);
            var collected = CollectElements(collectMax);
            // Chrome pehli dafa accessibility tree dair se deta
            // hai: boht kam elements hon to pal bhar ruk kar
            // ek dafa dobara.
            if (collected.Count < 8)
            {
                Thread.Sleep(350);
                var again = CollectElements(collectMax);
                if (again.Count > collected.Count)
                    collected = again;
            }
            var infos = collected.Select(c => c.Info).ToList();
            var (kept, truncated) =
                UiMatching.TrimDigest(infos, maxElements);
            var (title, process) = ForegroundNames(collected);
            return new UiDigest(title, process, DisplayInfo(),
                kept, truncated,
                infos.FirstOrDefault(e => e.Focused));
        }, ct);
    }

    public Task<UiElementInfo?> UiFocusedAsync(
        CancellationToken ct) =>
        Task.Run<UiElementInfo?>(() =>
        {
            try
            {
                var f = AutomationElement.FocusedElement;
                return f is null ? null : ToInfo(f, 0, 0);
            }
            catch { return null; }
        }, ct);

    public Task<UiElementInfo?> UiAtPointAsync(int x, int y,
        CancellationToken ct)
    {
        return Task.Run<UiElementInfo?>(() =>
        {
            try
            {
                var el = AutomationElement.FromPoint(
                    new System.Windows.Point(x, y));
                if (el is not null) return ToInfo(el, 0, 0);
            }
            catch { }
            var collected = CollectElements(1200);
            return UiMatching.AtPoint(
                collected.Select(c => c.Info), x, y);
        }, ct);
    }

    private Collected? FindCollected(UiQuery query)
    {
        var collected = CollectElements();
        var match = UiMatching.FindOne(
            collected.Select(c => c.Info), query);
        return match is null ? null
            : collected.First(c => c.Info.Index == match.Index);
    }

    public async Task<UiActionResult> UiActAsync(
        UiActionRequest request, CancellationToken ct)
    {
        // Element milne tak chhota intezar (page load par
        // element dair se ata hai) — andha click kabhi nahi.
        Collected? target = null;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 4000)
        {
            target = await Task.Run(
                () => FindCollected(request.Query), ct)
                .ConfigureAwait(false);
            if (target is not null) break;
            await Task.Delay(200, ct).ConfigureAwait(false);
        }
        if (target is null)
            return new UiActionResult(false, "none", 0, null,
                null, null,
                "Element nahi mila: " + request.Query.Describe() +
                ". ui.digest se screen ke elements dekhein.");
        var el = target.Element;
        var info = target.Info;
        if (request.Action == "type" && info.IsPassword)
            return new UiActionResult(false, "refused", 0, info,
                null, null,
                "Password field mein agent type nahi karta — " +
                "password Aamir khud likhein.");
        if (!info.Enabled)
            return new UiActionResult(false, "disabled", 0, info,
                null, null,
                $"\"{info.Name}\" abhi disabled hai, click nahi " +
                "kiya.");

        int attempts = 0;
        string strategy = "none";
        string? readback = null;
        bool? exact = null;
        if (el is null)
            return await Win32ActAsync(target, request, ct)
                .ConfigureAwait(false);
        try
        {
            switch (request.Action)
            {
                case "click":
                    (strategy, attempts) = await ClickElementAsync(
                        el, info, request, ct)
                        .ConfigureAwait(false);
                    break;
                case "toggle":
                    attempts++;
                    if (el.TryGetCurrentPattern(
                            TogglePattern.Pattern, out var tp) &&
                        tp is TogglePattern toggle)
                    {
                        toggle.Toggle();
                        strategy = "toggle";
                        readback = toggle.Current.ToggleState
                            .ToString();
                    }
                    else
                        (strategy, attempts) =
                            await ClickElementAsync(el, info,
                                request, ct).ConfigureAwait(false);
                    break;
                case "select":
                    attempts++;
                    if (el.TryGetCurrentPattern(
                            SelectionItemPattern.Pattern,
                            out var sp) &&
                        sp is SelectionItemPattern selection)
                    {
                        selection.Select();
                        strategy = "selectionItem";
                    }
                    else if (request.Text is not null &&
                        el.TryGetCurrentPattern(
                            ValuePattern.Pattern, out var vp) &&
                        vp is ValuePattern valuePattern &&
                        !valuePattern.Current.IsReadOnly)
                    {
                        valuePattern.SetValue(request.Text);
                        strategy = "value";
                        readback = valuePattern.Current.Value;
                        exact = TypingVerify.Exact(
                            readback, request.Text);
                    }
                    else
                        (strategy, attempts) =
                            await ClickElementAsync(el, info,
                                request, ct).ConfigureAwait(false);
                    break;
                case "type":
                    (strategy, attempts, readback, exact) =
                        await TypeElementAsync(el, info, request,
                            ct).ConfigureAwait(false);
                    break;
                case "focus":
                    attempts++;
                    el.SetFocus();
                    strategy = "focus";
                    break;
                case "scroll":
                    attempts++;
                    if (el.TryGetCurrentPattern(
                            ScrollPattern.Pattern, out var scp) &&
                        scp is ScrollPattern scroll)
                    {
                        scroll.Scroll(ScrollAmount.NoAmount,
                            request.ScrollDeltaY < 0
                                ? ScrollAmount.LargeIncrement
                                : ScrollAmount.LargeDecrement);
                        strategy = "scroll";
                    }
                    else
                    {
                        await MouseScrollAsync(info.CenterX,
                            info.CenterY,
                            request.ScrollDeltaY == 0
                                ? -3 : request.ScrollDeltaY,
                            0, ct).ConfigureAwait(false);
                        strategy = "center-scroll";
                    }
                    break;
                default:
                    return new UiActionResult(false, "none", 0,
                        info, null, null,
                        "Maloom action nahi: " + request.Action);
            }
        }
        catch (Exception ex)
        {
            return new UiActionResult(false, strategy, attempts,
                info, readback, exact,
                $"\"{info.Name}\" par {request.Action} fail: " +
                ex.Message);
        }
        bool ok = exact is not false;
        string detail = ok
            ? $"\"{info.Name}\" ({info.ControlType}) " +
              $"{strategy} se ho gaya."
            : strategy == "focus-mismatch"
                ? $"\"{info.Name}\" par focus confirm nahi " +
                  "hua — kuch nahi likha, Ctrl+A bhi nahi " +
                  "chalaya taake doosri field saaf na ho."
            : strategy == "repair-unsafe"
                ? $"\"{info.Name}\" mein purana text mehfooz " +
                  "rakh kar repair nahi ho saka — Ctrl+A " +
                  "nahi chalaya, purana text waisa hi hai."
            : $"\"{info.Name}\" mein likha lekin " +
              TypingVerify.Explain(readback,
                  request.Text ?? "") + ".";
        return new UiActionResult(ok, strategy, attempts, info,
            readback, exact, detail);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(
        IntPtr hWnd, uint msg, IntPtr wParam, string? lParam);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(
        PointStruct point);
    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    /// <summary>UIA na chale to Win32 asal action: Button
    /// par BM_CLICK, warna center click sirf tab jab point
    /// ke neeche wahi hwnd ho; type WM_SETTEXT + readback.</summary>
    private async Task<UiActionResult> Win32ActAsync(
        Collected target, UiActionRequest request,
        CancellationToken ct)
    {
        var info = target.Info;
        var hwnd = target.Hwnd;
        try
        {
            switch (request.Action)
            {
                case "click":
                case "toggle":
                case "select":
                    if (info.ClassName.Contains("Button",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        SendMessage(hwnd, 0x00F5 /*BM_CLICK*/,
                            IntPtr.Zero, null);
                        return new UiActionResult(true,
                            "win32-bm-click", 1, info, null,
                            null, $"\"{info.Name}\" win32 " +
                            "BM_CLICK se ho gaya.");
                    }
                    var under = WindowFromPoint(new PointStruct
                    { X = info.CenterX, Y = info.CenterY });
                    if (under != hwnd)
                        return new UiActionResult(false,
                            "win32-refused", 1, info, null, null,
                            "Center ke neeche wahi element " +
                            "nahi — andha click nahi kiya.");
                    await MouseClickAsync(info.CenterX,
                        info.CenterY, request.Button,
                        request.Count, ct).ConfigureAwait(false);
                    return new UiActionResult(true,
                        "win32-center-click", 1, info, null,
                        null, $"\"{info.Name}\" center " +
                        "click ho gaya (hwnd confirm).");
                case "type":
                    var text = request.Text ?? "";
                    var beforeSb =
                        new System.Text.StringBuilder(4096);
                    GetWindowText(hwnd, beforeSb,
                        beforeSb.Capacity);
                    var expected = request.ClearFirst
                        ? text : beforeSb.ToString() + text;
                    SendMessage(hwnd, 0x000C /*WM_SETTEXT*/,
                        IntPtr.Zero, expected);
                    var afterSb =
                        new System.Text.StringBuilder(4096);
                    GetWindowText(hwnd, afterSb,
                        afterSb.Capacity);
                    var readback = afterSb.ToString();
                    var exact = TypingVerify.Exact(
                        readback, expected);
                    return new UiActionResult(exact,
                        "win32-settext", 1, info, readback,
                        exact, exact
                            ? "Type readback exact hai."
                            : TypingVerify.Explain(readback,
                                expected));
                case "focus":
                    SetFocus(hwnd);
                    return new UiActionResult(true,
                        "win32-focus", 1, info, null, null,
                        "Focus ho gaya.");
                case "scroll":
                    await MouseScrollAsync(info.CenterX,
                        info.CenterY,
                        request.ScrollDeltaY == 0
                            ? -3 : request.ScrollDeltaY,
                        0, ct).ConfigureAwait(false);
                    return new UiActionResult(true,
                        "win32-scroll", 1, info, null, null,
                        "Scroll ho gaya.");
                default:
                    return new UiActionResult(false, "none", 0,
                        info, null, null,
                        "Maloom action nahi: " +
                        request.Action);
            }
        }
        catch (Exception ex)
        {
            return new UiActionResult(false, "win32", 1, info,
                null, null, "Win32 action fail: " + ex.Message);
        }
    }

    /// <summary>Click tartib: Invoke -> Toggle -> Selection ->
    /// ExpandCollapse -> element center physical (under-point
    /// confirm) -> focus+Enter. Har strategy saboot ke saath.</summary>
    private async Task<(string Strategy, int Attempts)>
        ClickElementAsync(AutomationElement el, UiElementInfo info,
            UiActionRequest request, CancellationToken ct)
    {
        int attempts = 0;
        if (request.Button == "left" && request.Count == 1)
        {
            attempts++;
            if (el.TryGetCurrentPattern(InvokePattern.Pattern,
                    out var ip) && ip is InvokePattern invoke)
            {
                invoke.Invoke();
                return ("invoke", attempts);
            }
            if (el.TryGetCurrentPattern(TogglePattern.Pattern,
                    out var tp) && tp is TogglePattern toggle)
            {
                toggle.Toggle();
                return ("toggle", attempts);
            }
            if (el.TryGetCurrentPattern(
                    SelectionItemPattern.Pattern, out var sp) &&
                sp is SelectionItemPattern selection)
            {
                selection.Select();
                return ("selectionItem", attempts);
            }
            if (el.TryGetCurrentPattern(
                    ExpandCollapsePattern.Pattern, out var ep) &&
                ep is ExpandCollapsePattern expand)
            {
                if (expand.Current.ExpandCollapseState ==
                    ExpandCollapseState.Collapsed)
                    expand.Expand();
                else
                    expand.Collapse();
                return ("expandCollapse", attempts);
            }
        }
        // Physical fallback: sirf element ke asal center par,
        // aur pehle confirm ke point ke neeche yahi element
        // hai. Under null/mismatch par andha click kabhi
        // nahi. Enter fallback sirf left single ke liye;
        // right/double click Enter se nahi banega — saaf
        // refuse, ghalat action se behtar rukna hai.
        UiElementInfo? under = null;
        if (info.Width > 0 && info.Height > 0 && !info.Offscreen)
            under = await UiAtPointAsync(info.CenterX,
                info.CenterY, ct).ConfigureAwait(false);
        var (fallback, reason) = UiClickPlan.Decide(
            request.Button, request.Count, info, under);
        attempts++;
        switch (fallback)
        {
            case ClickFallback.CenterClick:
                await MouseClickAsync(info.CenterX, info.CenterY,
                    request.Button, request.Count, ct)
                    .ConfigureAwait(false);
                return ("center-click", attempts);
            case ClickFallback.KeyboardEnter:
                try { el.SetFocus(); } catch { }
                await KeyboardKeyAsync("enter", ct)
                    .ConfigureAwait(false);
                return ("keyboard-enter", attempts);
            default:
                throw new AgentException(ErrorCodes.NotFound,
                    $"\"{info.Name}\" par " +
                    $"{request.Button} click" +
                    (request.Count == 2 ? " (double)" : "") +
                    $" nahi kiya: {reason}. Andha click/Enter " +
                    "fallback nahi chalaya; ui.digest se " +
                    "element ki asal halat dekhein.");
        }
    }

    /// <summary>Typing pakki: ValuePattern pehle, warna focus
    /// confirm + unicode SendInput + readback poll; pehla harf
    /// gira ho to ek dafa repair, phir exact saboot.
    /// Mehfooz usool: before value hamesha poori (SafeValue,
    /// 200-char kata digest value kabhi nahi — woh overwrite
    /// karke purana text mita deta tha); append repair mein
    /// before+text dobara likha jata hai, sirf naya text nahi;
    /// focus mismatch par Ctrl+A/Delete/type kuch nahi.</summary>
    private async Task<(string, int, string?, bool?)>
        TypeElementAsync(AutomationElement el, UiElementInfo info,
            UiActionRequest request, CancellationToken ct)
    {
        var text = request.Text ?? "";
        // Poori asal value, kata hua info.Value kabhi nahi.
        string? beforeFull = SafeValue(el);
        string? expected = TypingPlan.Expected(
            request.ClearFirst, beforeFull, text);
        int attempts = 0;
        bool valuePatternTried = false;

        if (expected is not null &&
            el.TryGetCurrentPattern(ValuePattern.Pattern,
                out var vp) && vp is ValuePattern valuePattern &&
            !valuePattern.Current.IsReadOnly)
        {
            attempts++;
            valuePatternTried = true;
            try { el.SetFocus(); } catch { }
            valuePattern.SetValue(expected);
            var poll = await ReadbackPoll.UntilExactAsync(
                () => Task.FromResult(SafeValue(el)),
                expected, timeoutMs: 1200, intervalMs: 100, ct)
                .ConfigureAwait(false);
            if (poll.Exact)
                return ("value", attempts, poll.Last, true);
            // Kuch web fields SetValue ko ignore karte hain —
            // neeche keyboard rasta azmayega, magar current
            // value dekh kar: aadha lag gaya ho to append
            // dobara nahi, repair hoga.
        }

        for (int round = 0; round < 2; round++)
        {
            attempts++;
            try { el.SetFocus(); } catch { }
            // Focus confirm poll: focused element yahi hai?
            // Mismatch par Ctrl+A kabhi nahi, type bhi nahi —
            // woh doosri field/document mein jayega.
            UiElementInfo? focused = null;
            bool focusOk = false;
            for (int waited = 0; waited <= 600; waited += 100)
            {
                focused = await Task.Run(() =>
                {
                    try
                    {
                        var f = AutomationElement.FocusedElement;
                        return f is null ? null : ToInfo(f, 0, 0);
                    }
                    catch { return null; }
                }, ct).ConfigureAwait(false);
                if (focused is { IsPassword: true })
                    return ("refused", attempts, null, false);
                if (UiMatching.FocusMatches(info, focused))
                {
                    focusOk = true;
                    break;
                }
                if (waited < 600)
                    await Task.Delay(100, ct)
                        .ConfigureAwait(false);
            }
            if (!focusOk)
            {
                if (round == 1)
                    return ("focus-mismatch", attempts,
                        SafeValue(el), false);
                continue; // dobara SetFocus, kuch likha nahi
            }

            var current = SafeValue(el);
            // Clear, repair round, ya ValuePattern aadha lag
            // gaya (current before se badla magar expected
            // nahi) — teeno mein pehle saaf karke poora
            // expected likhna hoga, before samet.
            bool needClear = request.ClearFirst || round > 0 ||
                (valuePatternTried && current is not null &&
                 beforeFull is not null &&
                 current != beforeFull && current != expected);
            string typeText;
            if (needClear)
            {
                var repair = TypingPlan.RepairText(
                    request.ClearFirst, beforeFull, text);
                if (repair is null)
                    // Before mehfooz nahi ho sakta (maloom
                    // nahi / newline wala) — Ctrl+A bilkul
                    // nahi, purana text waisa hi chhodo.
                    return ("repair-unsafe", attempts, current,
                        false);
                typeText = repair;
                await KeyboardHotkeyAsync(
                    new[] { "ctrl", "a" }, ct)
                    .ConfigureAwait(false);
                await KeyboardKeyAsync("delete", ct)
                    .ConfigureAwait(false);
                await Task.Delay(60, ct).ConfigureAwait(false);
            }
            else
            {
                typeText = text; // append: sirf naya hissa
            }
            await KeyboardTypeAsync(typeText, ct)
                .ConfigureAwait(false);
            if (expected is null)
            {
                // Before maloom nahi tha, exact saboot bhi
                // nahi ban sakta — jhoota exact nahi.
                await Task.Delay(120, ct).ConfigureAwait(false);
                return ("keyboard", attempts, SafeValue(el),
                    null);
            }
            // Readback poll: sust field dair se update kare
            // to foran mismatch maan kar repair nahi chalega.
            var poll = await ReadbackPoll.UntilExactAsync(
                () => Task.FromResult(SafeValue(el)),
                expected, timeoutMs: 1500, intervalMs: 100, ct)
                .ConfigureAwait(false);
            if (poll.Exact)
                return ("keyboard", attempts, poll.Last, true);
            if (poll.Last is null)
                return ("keyboard", attempts, null, null);
            if (round == 1)
                return ("keyboard", attempts, poll.Last, false);
            // Agla round repair: expected wahi before+text,
            // before mehfooz rahega.
        }
        return ("keyboard", attempts, SafeValue(el), false);
    }

    private static string? SafeValue(AutomationElement el)
    {
        try
        {
            if (el.Current.IsPassword) return null;
            if (el.TryGetCurrentPattern(ValuePattern.Pattern,
                    out var vp) && vp is ValuePattern valuePattern)
                return valuePattern.Current.Value;
        }
        catch { }
        return null;
    }

    // ---- foran search: local index cache ----

    private readonly TtlCache<List<(string Name, string Path)>>
        _appIndex = new(TimeSpan.FromMinutes(5));
    private readonly TtlCache<List<(string Name, string Path)>>
        _fileIndex = new(TimeSpan.FromMinutes(2));

    private List<(string Name, string Path)> AppIndex()
    {
        if (_appIndex.TryGet(out var cached) && cached is not null)
            return cached;
        var apps = new List<(string, string)>();
        var roots = new[]
        {
            Environment.GetFolderPath(
                Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(
                Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(
                Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(
                Environment.SpecialFolder.CommonDesktopDirectory),
        };
        foreach (var root in roots.Where(r => r.Length > 0))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(
                    root, "*.lnk", SearchOption.AllDirectories))
                    apps.Add((Path.GetFileNameWithoutExtension(file),
                        file));
            }
            catch { }
        }
        _appIndex.Set(apps);
        return apps;
    }

    private List<(string Name, string Path)> FileIndex()
    {
        if (_fileIndex.TryGet(out var cached) && cached is not null)
            return cached;
        var files = new List<(string, string)>();
        var roots = new[]
        {
            Environment.GetFolderPath(
                Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(
                Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(
                Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(
                Environment.SpecialFolder.MyVideos),
        };
        foreach (var root in roots.Where(r =>
                     r.Length > 0 && Directory.Exists(r)))
        {
            try
            {
                var pending = new Queue<(string Dir, int Depth)>();
                pending.Enqueue((root, 0));
                while (pending.Count > 0 && files.Count < 8000)
                {
                    var (dir, depth) = pending.Dequeue();
                    try
                    {
                        foreach (var file in
                                 Directory.EnumerateFiles(dir))
                            files.Add((Path.GetFileName(file),
                                file));
                        if (depth < 3)
                            foreach (var sub in Directory
                                         .EnumerateDirectories(dir))
                                pending.Enqueue((sub, depth + 1));
                    }
                    catch { }
                }
            }
            catch { }
        }
        _fileIndex.Set(files);
        return files;
    }

    public Task<List<SearchHit>> SearchLocalAsync(string query,
        IReadOnlySet<string> kinds, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var hits = new List<SearchHit>();
            if (kinds.Contains("app"))
                hits.AddRange(AppIndex()
                    .Select(a => new SearchHit("app", a.Name,
                        a.Path, a.Path,
                        SearchRank.Score(a.Name, query)))
                    .Where(h => h.Score >= 0));
            if (kinds.Contains("file"))
                hits.AddRange(FileIndex()
                    .Select(f => new SearchHit("file", f.Name,
                        f.Path, f.Path,
                        SearchRank.Score(f.Name, query)))
                    .Where(h => h.Score >= 0));
            return hits;
        }, ct);
    }
}
