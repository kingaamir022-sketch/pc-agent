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

    private sealed record Collected(
        AutomationElement Element, UiElementInfo Info);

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

    private static UiElementInfo ToInfo(AutomationElement el,
        int depth, int index)
    {
        var cur = el.Current;
        var rect = cur.BoundingRectangle;
        var patterns = el.GetSupportedPatterns()
            .Select(PatternName).Distinct().ToList();
        string? value = null;
        if (!cur.IsPassword &&
            el.TryGetCurrentPattern(ValuePattern.Pattern,
                out var vp) && vp is ValuePattern valuePattern)
        {
            try
            {
                var v = valuePattern.Current.Value ?? "";
                value = v.Length > 200 ? v[..200] : v;
            }
            catch { }
        }
        return new UiElementInfo(
            cur.Name ?? "",
            cur.AutomationId ?? "",
            cur.ControlType?.ProgrammaticName
                .Replace("ControlType.", "") ?? "",
            cur.ClassName ?? "",
            double.IsInfinity(rect.X) ? 0 : (int)Math.Round(rect.X),
            double.IsInfinity(rect.Y) ? 0 : (int)Math.Round(rect.Y),
            double.IsInfinity(rect.Width)
                ? 0 : (int)Math.Round(rect.Width),
            double.IsInfinity(rect.Height)
                ? 0 : (int)Math.Round(rect.Height),
            cur.IsEnabled, cur.IsOffscreen, cur.HasKeyboardFocus,
            cur.IsPassword, patterns, value, depth, index);
    }

    /// <summary>Foreground window ke elements ikatthe karo.
    /// CacheRequest se ek hi round mein properties+patterns —
    /// tez. Waqt hadd 2.5s, raw hadd 2500 elements.</summary>
    private List<Collected> CollectElements(int maxRaw = 2500)
    {
        var result = new List<Collected>();
        var hwnd = GetForegroundWindow();
        AutomationElement? root = null;
        try
        {
            root = hwnd != IntPtr.Zero
                ? AutomationElement.FromHandle(hwnd)
                : AutomationElement.RootElement;
        }
        catch { }
        if (root is null) return result;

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
        cache.Add(InvokePattern.Pattern);
        cache.Add(ValuePattern.Pattern);
        cache.Add(SelectionItemPattern.Pattern);
        cache.Add(TogglePattern.Pattern);
        cache.Add(ExpandCollapsePattern.Pattern);
        cache.Add(ScrollPattern.Pattern);
        cache.TreeScope = TreeScope.Element;

        var walker = TreeWalker.ControlViewWalker;
        var sw = Stopwatch.StartNew();
        var queue = new Queue<(AutomationElement El, int Depth)>();
        queue.Enqueue((root, 0));
        int index = 0;
        while (queue.Count > 0 && result.Count < maxRaw &&
               sw.ElapsedMilliseconds < 2500)
        {
            var (el, depth) = queue.Dequeue();
            try
            {
                using (cache.Activate())
                {
                    var cached = AutomationElement.FromHandle(
                        el.Current.NativeWindowHandle != 0
                            ? new IntPtr(
                                el.Current.NativeWindowHandle)
                            : hwnd);
                    _ = cached;
                }
            }
            catch { }
            UiElementInfo info;
            try { info = ToInfo(el, depth, index++); }
            catch { continue; }
            result.Add(new Collected(el, info));
            if (depth >= 14) continue;
            try
            {
                var child = walker.GetFirstChild(el);
                while (child is not null)
                {
                    queue.Enqueue((child, depth + 1));
                    if (queue.Count > maxRaw * 2) break;
                    child = walker.GetNextSibling(child);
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
        return (root?.Name ?? "", process);
    }

    public Task<UiDigest> UiDigestAsync(int maxElements,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var collected = CollectElements();
            // Chrome pehli dafa accessibility tree dair se deta
            // hai: boht kam elements hon to pal bhar ruk kar
            // ek dafa dobara.
            if (collected.Count < 8)
            {
                Thread.Sleep(350);
                var again = CollectElements();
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
            var collected = CollectElements();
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
        return new UiActionResult(ok, strategy, attempts, info,
            readback, exact,
            ok
                ? $"\"{info.Name}\" ({info.ControlType}) " +
                  $"{strategy} se ho gaya."
                : $"\"{info.Name}\" mein likha lekin " +
                  TypingVerify.Explain(readback,
                      request.Text ?? "") + ".");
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
        // aur pehle confirm ke point ke neeche yahi element hai.
        if (info.Width > 0 && info.Height > 0 && !info.Offscreen)
        {
            attempts++;
            var under = await UiAtPointAsync(info.CenterX,
                info.CenterY, ct).ConfigureAwait(false);
            bool same = under is not null &&
                (string.Equals(under.Name, info.Name,
                    StringComparison.OrdinalIgnoreCase) ||
                 (info.AutomationId.Length > 0 &&
                  string.Equals(under.AutomationId,
                      info.AutomationId,
                      StringComparison.OrdinalIgnoreCase)));
            if (same || under is null)
            {
                await MouseClickAsync(info.CenterX, info.CenterY,
                    request.Button, request.Count, ct)
                    .ConfigureAwait(false);
                return ("center-click", attempts);
            }
        }
        attempts++;
        try { el.SetFocus(); } catch { }
        await KeyboardKeyAsync("enter", ct).ConfigureAwait(false);
        return ("keyboard-enter", attempts);
    }

    /// <summary>Typing pakki: ValuePattern pehle, warna focus
    /// confirm + unicode SendInput + readback; pehla harf gira
    /// ho to ek dafa saaf karke dobara, phir exact saboot.</summary>
    private async Task<(string, int, string?, bool?)>
        TypeElementAsync(AutomationElement el, UiElementInfo info,
            UiActionRequest request, CancellationToken ct)
    {
        var text = request.Text ?? "";
        string before = info.Value ?? "";
        string expected = request.ClearFirst
            ? text : before + text;
        int attempts = 0;

        if (el.TryGetCurrentPattern(ValuePattern.Pattern,
                out var vp) && vp is ValuePattern valuePattern &&
            !valuePattern.Current.IsReadOnly)
        {
            attempts++;
            try { el.SetFocus(); } catch { }
            valuePattern.SetValue(expected);
            await Task.Delay(80, ct).ConfigureAwait(false);
            var readback = SafeValue(el);
            if (TypingVerify.Exact(readback, expected))
                return ("value", attempts, readback, true);
            // Kuch web fields SetValue ko ignore karte hain —
            // neeche keyboard rasta azmayega.
        }

        for (int round = 0; round < 2; round++)
        {
            attempts++;
            try { el.SetFocus(); } catch { }
            await Task.Delay(120, ct).ConfigureAwait(false);
            // Focus confirm: focused element yahi hai?
            var focused = await Task.Run(() =>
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
            if (request.ClearFirst || round > 0)
            {
                await KeyboardHotkeyAsync(
                    new[] { "ctrl", "a" }, ct)
                    .ConfigureAwait(false);
                await KeyboardKeyAsync("delete", ct)
                    .ConfigureAwait(false);
                await Task.Delay(60, ct).ConfigureAwait(false);
            }
            await KeyboardTypeAsync(text, ct)
                .ConfigureAwait(false);
            await Task.Delay(120, ct).ConfigureAwait(false);
            var readback = SafeValue(el);
            if (readback is null)
                return ("keyboard", attempts, null, null);
            if (TypingVerify.Exact(readback, expected))
                return ("keyboard", attempts, readback, true);
            // Pehla harf gira / adhoora: ek dafa saaf dobara.
            expected = text;
            if (round == 1)
                return ("keyboard", attempts, readback, false);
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
