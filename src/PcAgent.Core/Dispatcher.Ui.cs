using System.Diagnostics;
using System.Text.Json;

namespace PcAgent.Core;

/// <summary>
/// v0.11.0 element-first operator commands + local batch runner.
///
/// Speed usool (Aamir: "jasy jo kuch kha jata hy forn search
/// krky dy dty ho, yah bi tumhari trha forn forn kam kary"):
/// ek command = poora batch PC par hi chalta hai, har step ke
/// baad verify, screenshot sirf zaroorat/fail par, har step ka
/// waqt naapa jata hai aur slow step ki wajah report mein ati
/// hai. Roundtrip gintee batch result mein saaf likhi hoti hai
/// (1 command = 1 roundtrip, chahe steps 20 hon).
/// </summary>
public sealed partial class CommandDispatcher
{
    // v0.12.0 screen yaad + digest cache (800ms), action ke
    // baad cache saaf taake purani halat par action na ho.
    private readonly DigestCache _digestCache = new();
    private UiDigest? _lastDigest;

    private async Task<UiDigest> CachedDigestAsync(
        int max, CancellationToken ct)
    {
        // Hit shart: cache wala digest is max ko poora karta
        // ho (truncated na ho, ya count >= max). Purani shart
        // (count >= min(max,50)) chhoti screen par kabhi hit
        // nahi deti thi aur truncated chhota digest baray max
        // par bhi wapas kar deti thi.
        if (_digestCache.TryGetFor(max, DateTimeOffset.UtcNow,
                out var cached))
            return cached;
        var fresh = await _opt.Os.UiDigestAsync(max, ct)
            .ConfigureAwait(false);
        _digestCache.Put(fresh, DateTimeOffset.UtcNow);
        _lastDigest = fresh;
        return fresh;
    }

    /// <summary>agent.plan: hukum samjho, plan banao, action
    /// nahi. Pehla step saboot wala hota hai.</summary>
    private object ExecuteAgentPlan(JsonElement p)
    {
        var instruction = OptString(p, "instruction") ??
            OptString(p, "task") ?? OptString(p, "text") ??
            throw Invalid("agent.plan needs instruction");
        var plan = TaskPlanner.Plan(instruction);
        return new
        {
            understood = plan.Understood,
            intent = plan.Intent,
            blocked = plan.Blocked,
            blockReason = plan.BlockReason,
            steps = plan.Steps,
            stepCount = plan.Steps.Count,
            planMs = plan.PlanMs,
            report = AdvanceReport.Build(plan.Understood,
                plan.Steps.Select(s => s.Label).ToList(),
                new List<string>(),
                plan.Steps.Select(s => s.Label).ToList(),
                plan.BlockReason, plan.PlanMs, 1),
            roundtrips = 1,
        };
    }

    /// <summary>v0.13.0 gpu.status: asal device, pasand, faisla
    /// har kaam qisam ke liye, CapCut preference halat. GPU na
    /// mile to Unknown/CPU saaf, andaza nahi.</summary>
    private async Task<object> ExecuteGpuStatusAsync(
        JsonElement p, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var devices = await _opt.Os.GpuDevicesAsync(ct)
            .ConfigureAwait(false);
        var settings = _opt.Settings();
        // Sach: bench naap kabhi chalaya hi nahi gaya, settings
        // mein pari purani/manual values naap ka saboot nahi —
        // faislay mein istemal nahi hotin, Auto kaam ki qisam
        // dekh kar chunta hai.
        var video = GpuCompute.Decide(settings.ComputeMode,
            devices, "video");
        var general = GpuCompute.Decide(settings.ComputeMode,
            devices, "general");
        var (btnOn, btnText, note) = GpuCompute.UiState(devices);
        string? capcutExe = null;
        string capcutPref = GpuCompute.ModeAuto;
        try
        {
            capcutExe = await _opt.Os.ResolveAppExeAsync(
                "CapCut", ct).ConfigureAwait(false);
            if (capcutExe is not null)
                capcutPref = await _opt.Os
                    .GetGraphicsPreferenceAsync(capcutExe, ct)
                    .ConfigureAwait(false);
        }
        catch { /* CapCut na mile to Unknown halat hi sach hai */ }
        return new
        {
            mode = GpuCompute.NormalizeMode(settings.ComputeMode),
            gpuAvailable = video.GpuAvailable,
            devices = devices.Select(d => new
            {
                name = d.Name, vendor = d.Vendor,
                vramBytes = d.VramBytes, vram = d.VramText,
                driver = d.DriverVersion,
                dedicated = d.Dedicated, encoder = d.Encoder,
                excluded = GpuCompute.IsExcludedAdapter(d.Name),
            }).ToList(),
            deviceCount = devices.Count,
            bestDevice = video.Device?.Name ?? "Unknown",
            videoEffective = video.Effective,
            videoReason = video.Reason,
            generalEffective = general.Effective,
            generalReason = general.Reason,
            gpuButtonEnabled = btnOn,
            gpuButtonText = btnText,
            note,
            capcutFound = capcutExe is not null,
            capcutPreference = capcutPref,
            capcutGuide = GpuCompute.CapCutGuide,
            benchCpuMs = (double?)null,
            benchGpuMs = (double?)null,
            benchNote = "Bench naap abhi nahi hota — Auto " +
                "kaam ki qisam dekh kar chunta hai, speed " +
                "ka dawa nahi.",
            durationMs = sw.ElapsedMilliseconds,
            roundtrips = 1,
        };
    }

    /// <summary>Local-only (OriginGate): pasand app se badli,
    /// save. GPU/Auto par CapCut preference high-performance
    /// (option on ho to); CPU chunne par CapCut preference
    /// wapas Auto — warna CPU chunne ke baad bhi CapCut GPU
    /// par atka rehta tha.</summary>
    private async Task<object> ExecuteGpuSetModeAsync(
        JsonElement p, CancellationToken ct)
    {
        var mode = GpuCompute.NormalizeMode(
            OptString(p, "mode") ?? "auto");
        var settings = _opt.Settings();
        settings.ComputeMode = mode;
        _opt.SaveSettings?.Invoke();
        string capcutDetail = "";
        if (mode == GpuCompute.ModeCpu)
        {
            var r = await ApplyCapCutPreferenceAsync(
                GpuCompute.ModeAuto, ct).ConfigureAwait(false);
            capcutDetail = r.Detail;
        }
        else if (settings.CapCutGpuHighPerf)
        {
            var r = await ApplyCapCutPreferenceAsync(
                GpuCompute.ModeGpu, ct).ConfigureAwait(false);
            capcutDetail = r.Detail;
        }
        var status = await ExecuteGpuStatusAsync(p, ct)
            .ConfigureAwait(false);
        return new { saved = true, mode, capcutDetail, status };
    }

    private async Task<(bool Ok, string Detail)>
        ApplyCapCutPreferenceAsync(string mode,
            CancellationToken ct)
    {
        var exe = await _opt.Os.ResolveAppExeAsync("CapCut", ct)
            .ConfigureAwait(false);
        if (exe is null)
            return (false, "CapCut is PC par nahi mila — " +
                "preference nahi lagi, koi nuqsan nahi.");
        // GPU preference sirf asal GPU ho tab; Auto wapas
        // lane ke liye GPU ki shart nahi.
        if (GpuCompute.NormalizeMode(mode) ==
                GpuCompute.ModeGpu)
        {
            var devices = await _opt.Os.GpuDevicesAsync(ct)
                .ConfigureAwait(false);
            if (GpuCompute.Best(devices) is null)
                return (false, "GPU nahi mila — CapCut CPU " +
                    "par normal chalega, preference nahi lagi.");
        }
        return await _opt.Os.SetGraphicsPreferenceAsync(
            exe, mode, ct).ConfigureAwait(false);
    }

    private async Task<object> ExecuteGpuApplyCapCutAsync(
        CancellationToken ct)
    {
        var (ok, detail) = await ApplyCapCutPreferenceAsync(
            GpuCompute.ModeGpu, ct).ConfigureAwait(false);
        return new
        {
            applied = ok, detail,
            guide = GpuCompute.CapCutGuide,
        };
    }

    private static UiQuery ParseUiQuery(JsonElement p)
    {
        var q = Prop(p, "query") ?? Prop(p, "selector") ?? p;
        return new UiQuery(
            Name: OptString(q, "name"),
            NameContains: OptString(q, "nameContains") ??
                OptString(q, "contains"),
            AutomationId: OptString(q, "automationId") ??
                OptString(q, "id"),
            ControlType: OptString(q, "controlType") ??
                OptString(q, "role") ?? OptString(q, "type"),
            ClassName: OptString(q, "className"),
            Index: Math.Max(0, OptInt(q, "index") ?? 0));
    }

    private async Task<object> ExecuteUiDigestAsync(
        JsonElement p, CancellationToken ct)
    {
        int max = Math.Clamp(OptInt(p, "maxElements") ?? 200,
            10, 500);
        var sw = Stopwatch.StartNew();
        var digest = await CachedDigestAsync(max, ct)
            .ConfigureAwait(false);
        return new
        {
            windowTitle = digest.WindowTitle,
            fingerprint = ScreenMemory.Fingerprint(digest),
            cacheHits = _digestCache.Hits,
            processName = digest.ProcessName,
            display = digest.Display,
            elements = digest.Elements,
            elementCount = digest.Elements.Count,
            truncated = digest.Truncated,
            focused = digest.Focused,
            durationMs = sw.ElapsedMilliseconds,
            roundtrips = 1,
        };
    }

    private async Task<object> ExecuteUiFindAsync(
        JsonElement p, CancellationToken ct)
    {
        var query = ParseUiQuery(p);
        if (query.IsEmpty)
            throw Invalid("ui.find needs name/nameContains/" +
                "automationId/controlType");
        var sw = Stopwatch.StartNew();
        var digest = await CachedDigestAsync(500, ct)
            .ConfigureAwait(false);
        var matches = UiMatching.Find(digest.Elements, query);
        return new
        {
            found = matches.Count > 0,
            count = matches.Count,
            matches = matches.Take(20).ToList(),
            windowTitle = digest.WindowTitle,
            durationMs = sw.ElapsedMilliseconds,
            roundtrips = 1,
        };
    }

    private async Task<object> ExecuteUiActAsync(
        CommandObj cmd, JsonElement p, CancellationToken ct)
    {
        var query = ParseUiQuery(p);
        if (query.IsEmpty)
            throw Invalid(cmd.Type + " needs name/nameContains/" +
                "automationId/controlType (element naam se)");
        var action = cmd.Type switch
        {
            CommandTypes.UiClick => "click",
            CommandTypes.UiType => "type",
            CommandTypes.UiSelect => "select",
            CommandTypes.UiToggle => "toggle",
            _ => "click",
        };
        var text = OptString(p, "text");
        if (action == "type")
        {
            if (text is null)
                throw Invalid("ui.type needs text");
            if (text.Length > 10000)
                throw Invalid("text exceeds 10000 chars cap");
        }
        var request = new UiActionRequest(
            action, query, text,
            ClearFirst: OptBool(p, "clear") ??
                OptBool(p, "clearFirst") ?? false,
            Button: OptString(p, "button") ?? "left",
            Count: Math.Clamp(OptInt(p, "count") ?? 1, 1, 2),
            ScrollDeltaY: OptInt(p, "scrollDeltaY") ?? 0);
        // Ghalat window guard: expectWindow/process diya ho to
        // pehle saboot, match na ho to action hi nahi.
        var expectWindow = OptString(p, "expectWindow");
        var expectProcess = OptString(p, "expectProcess");
        if (expectWindow is not null || expectProcess is not null)
        {
            var now = await _opt.Os.UiDigestAsync(50, ct)
                .ConfigureAwait(false);
            var guard = ScreenMemory.WindowGuard(now,
                expectWindow, expectProcess);
            if (guard is not null)
                throw new AgentException(
                    ErrorCodes.NotFound, guard);
        }
        var sw = Stopwatch.StartNew();
        var result = await _opt.Os.UiActAsync(request, ct)
            .ConfigureAwait(false);
        _digestCache.Invalidate();
        if (!result.Ok)
            throw new AgentException(ErrorCodes.NotFound,
                result.Detail)
            { ResultData = result };
        return new
        {
            ok = true,
            action,
            strategy = result.Strategy,
            attempts = result.Attempts,
            element = result.Element,
            readback = result.Readback,
            readbackExact = result.ReadbackExact,
            detail = result.Detail,
            durationMs = sw.ElapsedMilliseconds,
            roundtrips = 1,
        };
    }

    /// <summary>Element/text/window anay ka intezar PC par hi
    /// (poll local, roundtrip ek). Timeout par saaf wajah +
    /// us waqt screen par kya tha (chhota digest naam).</summary>
    private async Task<object> ExecuteUiWaitAsync(
        JsonElement p, CancellationToken ct)
    {
        var query = ParseUiQuery(p);
        var text = OptString(p, "text");
        var windowTitle = OptString(p, "windowTitle");
        bool gone = OptBool(p, "gone") ?? false;
        int timeoutMs = Math.Clamp(
            OptInt(p, "timeoutMs") ?? OptInt(p, "waitMs") ?? 10000,
            100, 60000);
        if (query.IsEmpty && text is null && windowTitle is null)
            throw Invalid("ui.wait needs name/text/windowTitle");
        var sw = Stopwatch.StartNew();
        UiElementInfo? found = null;
        string lastWindow = "";
        while (true)
        {
            var digest = await _opt.Os.UiDigestAsync(500, ct)
                .ConfigureAwait(false);
            lastWindow = digest.WindowTitle;
            found = query.IsEmpty ? null
                : UiMatching.FindOne(digest.Elements, query);
            bool present = found is not null ||
                (text is not null && digest.Elements.Any(e =>
                    e.Name.Contains(text,
                        StringComparison.OrdinalIgnoreCase) ||
                    (e.Value?.Contains(text,
                        StringComparison.OrdinalIgnoreCase)
                        ?? false))) ||
                (windowTitle is not null &&
                    digest.WindowTitle.Contains(windowTitle,
                        StringComparison.OrdinalIgnoreCase));
            if (present != gone)
                return new
                {
                    ok = true,
                    found = present,
                    gone,
                    element = found,
                    windowTitle = digest.WindowTitle,
                    waitedMs = sw.ElapsedMilliseconds,
                    roundtrips = 1,
                };
            if (sw.ElapsedMilliseconds >= timeoutMs)
                throw new AgentException(ErrorCodes.Timeout,
                    $"ui.wait {timeoutMs}ms mein " +
                    (gone ? "gayab nahi hua" : "nahi aya") +
                    $": {query.Describe()}" +
                    (text is null ? "" : $" text \"{text}\"") +
                    $". Us waqt window: \"{lastWindow}\".")
                {
                    ResultData = new
                    {
                        waitedMs = sw.ElapsedMilliseconds,
                        windowTitle = lastWindow,
                    },
                };
            await Task.Delay(120, ct).ConfigureAwait(false);
        }
    }

    // ---- ui.batch: local batch runner ----

    public const int UiBatchMaxSteps = 50;

    private static readonly Dictionary<string, string>
        UiStepTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["find"] = CommandTypes.UiFind,
            ["digest"] = CommandTypes.UiDigest,
            ["click"] = CommandTypes.UiClick,
            ["clickElement"] = CommandTypes.UiClick,
            ["type"] = CommandTypes.UiType,
            ["typeElement"] = CommandTypes.UiType,
            ["select"] = CommandTypes.UiSelect,
            ["toggle"] = CommandTypes.UiToggle,
            ["waitFor"] = CommandTypes.UiWait,
            ["wait"] = "wait",
            ["key"] = CommandTypes.KeyboardKey,
            ["hotkey"] = CommandTypes.KeyboardHotkey,
            ["scroll"] = CommandTypes.MouseScroll,
            ["clickXY"] = CommandTypes.MouseClick,
            ["screenshot"] = CommandTypes.Screenshot,
            ["assertText"] = "assertText",
            ["assertCount"] = "assertCount",
            ["scrollUntil"] = "scrollUntil",
            ["search"] = CommandTypes.PcSearch,
        };

    private async Task<object> ExecuteUiBatchAsync(
        CommandObj cmd, int timeoutMs, CancellationToken ct)
    {
        var p = cmd.Params;
        var stepsEl = Prop(p, "steps") ?? Prop(p, "actions") ??
            throw Invalid("ui.batch needs params.steps array");
        if (stepsEl.ValueKind != JsonValueKind.Array)
            throw Invalid("steps must be an array");
        var steps = stepsEl.EnumerateArray().ToList();
        if (steps.Count is 0 or > UiBatchMaxSteps)
            throw Invalid(
                $"steps must have 1-{UiBatchMaxSteps} entries");
        int resumeFrom = Math.Clamp(
            OptInt(p, "resumeFrom") ?? 0, 0, steps.Count);
        bool screenshotOnFail =
            OptBool(p, "screenshotOnFail") ?? true;
        string? boundTaskTitle = OptString(p, "taskId") is { } tid
            ? _opt.Tasks.Get(tid)?.Title : null;

        var results = new List<object>();
        var batchSw = Stopwatch.StartNew();
        long firstStepMs = -1;
        // Screen yaad sirf zaroorat par: pehle wala digest tab
        // hi lo jab window guard check karna ho ya screenDiff
        // manga gaya ho. Har batch par before+after do baray
        // digest speed kha jate thay, aksar bina faiday ke.
        bool wantDiff = OptBool(p, "screenDiff") ??
            OptBool(p, "diff") ?? false;
        var expectWindow = OptString(p, "expectWindow");
        var expectProcess = OptString(p, "expectProcess");
        UiDigest? beforeDigest = null;
        if (wantDiff || expectWindow is not null ||
            expectProcess is not null)
        {
            try
            {
                beforeDigest = await _opt.Os
                    .UiDigestAsync(500, ct).ConfigureAwait(false);
                var guard = ScreenMemory.WindowGuard(
                    beforeDigest, expectWindow, expectProcess);
                if (guard is not null)
                    throw new AgentException(
                        ErrorCodes.NotFound, guard);
            }
            catch (AgentException) { throw; }
            catch { /* digest na mile to batch phir bhi chale */ }
        }

        async Task<object> Partial(int failedIndex, string code,
            string message)
        {
            object? failShot = null;
            if (screenshotOnFail)
            {
                try
                {
                    failShot = await _opt.Os.ScreenshotAsync(
                        null, null, null, null,
                        ScreenshotOptions.FastMaxWidth,
                        new ScreenshotOptions("jpeg",
                            ScreenshotOptions.FastQuality),
                        ct).ConfigureAwait(false);
                }
                catch { /* saboot na mile to bhi report jaye */ }
            }
            throw new AgentException(code, message)
            {
                ResultData = new
                {
                    ok = false,
                    completed = resumeFrom + results.Count,
                    total = steps.Count,
                    failedIndex,
                    resumeFrom = failedIndex,
                    error = new { code, message },
                    results,
                    screenshotOnFail = failShot,
                    report = AdvanceReport.Build(
                        OptString(p, "task") ?? "ui.batch",
                        steps.Select((s, ix) =>
                            OptString(s, "label") ??
                            $"step {ix + 1}").ToList(),
                        results.Select((r, ix) =>
                            $"step {resumeFrom + ix + 1}").ToList(),
                        steps.Skip(failedIndex).Select((s, ix) =>
                            OptString(s, "label") ??
                            $"step {failedIndex + ix + 1}")
                            .ToList(),
                        message, batchSw.ElapsedMilliseconds, 1),
                    durationMs = batchSw.ElapsedMilliseconds,
                    firstStepMs,
                    roundtrips = 1,
                },
            };
        }

        for (int i = resumeFrom; i < steps.Count; i++)
        {
            var el = steps[i];
            if (el.ValueKind != JsonValueKind.Object)
                return await Partial(i, ErrorCodes.InvalidCommand,
                    $"steps[{i}] must be an object")
                    .ConfigureAwait(false);
            var name = OptString(el, "action") ??
                OptString(el, "op") ?? OptString(el, "type");
            var label = OptString(el, "label") ?? name ?? "step";
            try
            {
                _opt.WorkStatus.UpdateStep(cmd.Id,
                    $"Step {i + 1}/{steps.Count}: {label}",
                    i, steps.Count);
            }
            catch { }
            if (_opt.Stop.IsStopped)
            {
                _opt.Tasks.PauseActive("emergency_stop");
                return await Partial(i, ErrorCodes.Stopped,
                    "Agent STOP mode mein hai. PC par app se " +
                    "dobara ON karein.").ConfigureAwait(false);
            }
            if (name is null ||
                !UiStepTypes.TryGetValue(name.Trim(),
                    out var stepType))
                return await Partial(i,
                    ErrorCodes.InvalidCommand,
                    $"steps[{i}] action maloom nahi: " +
                    $"{name ?? "(khali)"}. find/click/type/select/" +
                    "toggle/waitFor/assertText/assertCount/" +
                    "scrollUntil/key/hotkey/screenshot/search " +
                    "mein se ek dein.").ConfigureAwait(false);

            // Bounded retry: find/wait/assert khud dobara;
            // click/type sirf jab step wazeh retry kahe —
            // duplicate action ka khatra nahi lena.
            int maxAttempts = Math.Clamp(
                OptInt(el, "attempts") ??
                (stepType is CommandTypes.UiFind or
                    CommandTypes.UiWait or "assertText" or
                    "assertCount" ? 2 : 1), 1, 3);
            var stepSw = Stopwatch.StartNew();
            object? data = null;
            string? failCode = null, failMessage = null;
            int attempt = 0;
            for (; attempt < maxAttempts; attempt++)
            {
                try
                {
                    data = await ExecuteUiStepAsync(cmd, p, el,
                        stepType, i, boundTaskTitle, timeoutMs, ct)
                        .ConfigureAwait(false);
                    failCode = null;
                    break;
                }
                catch (AgentException ex)
                {
                    failCode = ex.Code;
                    failMessage = ex.Message;
                    if (attempt + 1 < maxAttempts)
                        await Task.Delay(250, ct)
                            .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    failCode = ErrorCodes.Timeout;
                    failMessage = $"step {i + 1} ({label}) waqt " +
                        "par mukammal nahi hua";
                    break;
                }
                catch (Exception ex)
                {
                    failCode = ErrorCodes.OsError;
                    failMessage = $"step {i + 1} ({label}) par " +
                        "masla: " + ex.Message;
                    break;
                }
            }
            if (firstStepMs < 0)
                firstStepMs = batchSw.ElapsedMilliseconds;
            // Khud sambhalna: element na mile (NotFound = action
            // chala hi nahi, duplicate khatra nahi) to alternate
            // naam hadd ke andar try karo.
            if (failCode == ErrorCodes.NotFound &&
                stepType is CommandTypes.UiFind or
                    CommandTypes.UiClick or CommandTypes.UiType or
                    CommandTypes.UiSelect or CommandTypes.UiToggle)
            {
                var origName = OptString(el, "name") ??
                    OptString(el, "nameContains");
                if (origName is not null)
                    foreach (var alt in
                        Recovery.AlternateNames(origName))
                    {
                        try
                        {
                            var altEl = WithName(el, alt);
                            data = await ExecuteUiStepAsync(
                                cmd, p, altEl, stepType, i,
                                boundTaskTitle, timeoutMs, ct)
                                .ConfigureAwait(false);
                            failCode = null;
                            failMessage = null;
                            label += $" (alternate naam: {alt})";
                            break;
                        }
                        catch (AgentException) { /* agla */ }
                    }
            }
            if (failCode is not null)
                return await Partial(i, failCode, failMessage!)
                    .ConfigureAwait(false);
            _digestCache.Invalidate();

            // Verify: step ke baad expectText/expectName screen
            // par hai ya nahi — andha agla step nahi.
            var expect = OptString(el, "expectText") ??
                OptString(el, "expectName");
            if (expect is not null)
            {
                bool seen = false;
                var verifySw = Stopwatch.StartNew();
                while (verifySw.ElapsedMilliseconds < 3000)
                {
                    var digest = await _opt.Os
                        .UiDigestAsync(500, ct)
                        .ConfigureAwait(false);
                    seen = digest.Elements.Any(e =>
                        e.Name.Contains(expect,
                            StringComparison.OrdinalIgnoreCase) ||
                        (e.Value?.Contains(expect,
                            StringComparison.OrdinalIgnoreCase)
                            ?? false)) ||
                        digest.WindowTitle.Contains(expect,
                            StringComparison.OrdinalIgnoreCase);
                    if (seen) break;
                    await Task.Delay(150, ct)
                        .ConfigureAwait(false);
                }
                if (!seen)
                    return await Partial(i, ErrorCodes.NotFound,
                        $"step {i + 1} ({label}) ke baad " +
                        $"\"{expect}\" screen par nazar nahi aya — " +
                        "verify fail, agla step nahi chalaya.")
                        .ConfigureAwait(false);
            }

            results.Add(new
            {
                index = i,
                action = name,
                label,
                ok = true,
                attempts = attempt + 1,
                durationMs = stepSw.ElapsedMilliseconds,
                data,
            });
            try
            {
                _opt.WorkStatus.Progress(cmd.Id, i + 1,
                    steps.Count);
            }
            catch { }
        }
        object? screenDiff = null;
        if (wantDiff && beforeDigest is not null)
        {
            try
            {
                var after = await _opt.Os.UiDigestAsync(500, ct)
                    .ConfigureAwait(false);
                var diff = ScreenMemory.Compare(
                    beforeDigest, after);
                screenDiff = new
                {
                    windowChanged = diff.WindowChanged,
                    added = diff.Added,
                    removed = diff.Removed,
                    summary = diff.Summary,
                    fingerprintBefore =
                        ScreenMemory.Fingerprint(beforeDigest),
                    fingerprintAfter =
                        ScreenMemory.Fingerprint(after),
                };
            }
            catch { }
        }
        return new
        {
            ok = true,
            completed = steps.Count,
            total = steps.Count,
            resumedFrom = resumeFrom,
            results,
            screenDiff,
            report = AdvanceReport.Build(
                OptString(p, "task") ?? "ui.batch",
                steps.Select((s, ix) => OptString(s, "label") ??
                    $"step {ix + 1}").ToList(),
                steps.Skip(resumeFrom).Select((s, ix) =>
                    OptString(s, "label") ??
                    $"step {resumeFrom + ix + 1}").ToList(),
                new List<string>(), null,
                batchSw.ElapsedMilliseconds, 1),
            durationMs = batchSw.ElapsedMilliseconds,
            firstStepMs,
            roundtrips = 1,
            speedNote = $"{steps.Count - resumeFrom} steps ek " +
                $"command mein PC par chale, kul " +
                $"{batchSw.ElapsedMilliseconds}ms, roundtrip 1.",
        };
    }

    private static JsonElement WithName(JsonElement el,
        string name)
    {
        var dict = new Dictionary<string, JsonElement>();
        foreach (var prop in el.EnumerateObject())
            if (prop.Name is not ("name" or "nameContains"))
                dict[prop.Name] = prop.Value.Clone();
        dict["nameContains"] = JsonSerializer
            .SerializeToElement(name, JsonUtil.Options);
        return JsonSerializer.SerializeToElement(
            dict, JsonUtil.Options);
    }

    private async Task<object?> ExecuteUiStepAsync(
        CommandObj cmd, JsonElement batchParams, JsonElement el,
        string stepType, int index, string? boundTaskTitle,
        int timeoutMs, CancellationToken ct)
    {
        if (stepType == "wait")
        {
            int ms = Math.Clamp(OptInt(el, "ms") ??
                OptInt(el, "waitMs") ?? 0, 0, 10000);
            if (ms > 0)
                await Task.Delay(ms, ct).ConfigureAwait(false);
            return new { waitedMs = ms };
        }
        if (stepType is "assertText" or "assertCount")
        {
            var query = ParseUiQuery(el);
            var text = OptString(el, "text") ??
                OptString(el, "expectText");
            var digest = await _opt.Os.UiDigestAsync(500, ct)
                .ConfigureAwait(false);
            int count = !query.IsEmpty
                ? UiMatching.Find(digest.Elements, query).Count
                : text is null ? 0 : digest.Elements.Count(e =>
                    e.Name.Contains(text,
                        StringComparison.OrdinalIgnoreCase));
            if (stepType == "assertCount")
            {
                int expected = OptInt(el, "count") ??
                    OptInt(el, "expected") ?? 1;
                if (count != expected)
                    throw new AgentException(
                        ErrorCodes.NotFound,
                        $"assertCount: {count} mile, chahiye " +
                        $"{expected} ({query.Describe()})");
                return new { count, expected };
            }
            if (count == 0)
                throw new AgentException(ErrorCodes.NotFound,
                    "assertText nahi mila: " +
                    (text ?? query.Describe()));
            return new { count };
        }
        if (stepType == "scrollUntil")
        {
            var query = ParseUiQuery(el);
            int maxScrolls = Math.Clamp(
                OptInt(el, "maxScrolls") ?? 10, 1, 30);
            for (int s = 0; s <= maxScrolls; s++)
            {
                var digest = await _opt.Os.UiDigestAsync(500, ct)
                    .ConfigureAwait(false);
                var hit = UiMatching.FindOne(
                    digest.Elements, query);
                if (hit is not null && !hit.Offscreen)
                    return new { found = true, scrolls = s,
                        element = hit };
                if (s == maxScrolls) break;
                await _opt.Os.MouseScrollAsync(null, null,
                    OptInt(el, "deltaY") ?? -3, 0, ct)
                    .ConfigureAwait(false);
                await Task.Delay(200, ct).ConfigureAwait(false);
            }
            throw new AgentException(ErrorCodes.NotFound,
                $"{maxScrolls} scroll ke baad bhi nahi mila: " +
                query.Describe());
        }

        // Baqi steps synthetic command se — wahi gates jo akeli
        // command par hain (policy/category/voice/sensitive).
        var merged = new Dictionary<string, JsonElement>();
        foreach (var key in new[] { "task", "purpose",
                     "taskKind", "permissionCategory",
                     "replyText", "commentReply", "taskId" })
            if (Prop(batchParams, key) is { } batchVal)
                merged[key] = batchVal.Clone();
        foreach (var prop in el.EnumerateObject())
            if (prop.Name is not ("action" or "op" or "type" or
                    "label" or "attempts" or "expectText" or
                    "expectName"))
                merged[prop.Name] = prop.Value.Clone();
        if (stepType == CommandTypes.Screenshot &&
            !merged.ContainsKey("fast") &&
            !merged.ContainsKey("maxWidth") &&
            !merged.ContainsKey("full"))
            merged["fast"] = JsonDocument.Parse("true")
                .RootElement.Clone();
        var synthetic = new CommandObj
        {
            Id = cmd.Id + ":" + index,
            Type = stepType,
            Params = JsonSerializer.SerializeToElement(
                merged, JsonUtil.Options),
            Approved = cmd.Approved,
            Origin = cmd.Origin,
            TimeoutMs = cmd.TimeoutMs,
        };
        GateCheck(synthetic, boundTaskTitle);
        return await ExecuteAsync(synthetic, timeoutMs, ct)
            .ConfigureAwait(false);
    }


    /// <summary>pc.search: sab sources parallel, pehla natija
    /// jaldi, har hisse ka waqt + kul gintee. Khamosh intezar
    /// nahi — jo source sust ho us ka naam+waqt report mein.</summary>
    private async Task<object> ExecutePcSearchAsync(
        JsonElement p, CancellationToken ct)
    {
        var query = ReqString(p, "query");
        int max = Math.Clamp(OptInt(p, "maxResults") ?? 30,
            1, 100);
        var kinds = new HashSet<string>(
            OptStringArray(p, "kinds") ??
            new List<string> { "app", "file", "setting",
                "process", "window", "element" },
            StringComparer.OrdinalIgnoreCase);
        var totalSw = Stopwatch.StartNew();
        var timings = new System.Collections.Concurrent
            .ConcurrentDictionary<string, long>();
        long firstHitMs = -1;
        var firstLock = new object();

        async Task<List<SearchHit>> Source(string name,
            Func<Task<List<SearchHit>>> run)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var hits = await run().ConfigureAwait(false);
                timings[name] = sw.ElapsedMilliseconds;
                if (hits.Count > 0)
                    lock (firstLock)
                    {
                        if (firstHitMs < 0)
                            firstHitMs = totalSw.ElapsedMilliseconds;
                    }
                return hits;
            }
            catch
            {
                timings[name] = sw.ElapsedMilliseconds;
                return new List<SearchHit>();
            }
        }

        var tasks = new List<Task<List<SearchHit>>>();
        if (kinds.Contains("setting"))
            tasks.Add(Source("setting", () =>
                Task.FromResult(SettingsCatalog.Search(query))));
        if (kinds.Contains("app") || kinds.Contains("file"))
            tasks.Add(Source("local", () =>
                _opt.Os.SearchLocalAsync(query, kinds, ct)));
        if (kinds.Contains("window"))
            tasks.Add(Source("window", async () =>
            {
                var windows = await _opt.Os.WindowListAsync(ct)
                    .ConfigureAwait(false);
                return windows.Select(w => new SearchHit(
                    "window", w.Title, w.ProcessName, null,
                    SearchRank.Score(w.Title, query)))
                    .Where(h => h.Score >= 0).ToList();
            }));
        if (kinds.Contains("process"))
            tasks.Add(Source("process", async () =>
            {
                var procs = await _opt.Os.ProcessListAsync(ct)
                    .ConfigureAwait(false);
                return procs.Select(pr => new SearchHit(
                    "process", pr.Name, $"pid {pr.Pid}", null,
                    SearchRank.Score(pr.Name, query)))
                    .Where(h => h.Score >= 0).ToList();
            }));
        if (kinds.Contains("element"))
            tasks.Add(Source("element", async () =>
            {
                var digest = await _opt.Os.UiDigestAsync(500, ct)
                    .ConfigureAwait(false);
                return digest.Elements
                    .Select(e => new SearchHit("element", e.Name,
                        $"{e.ControlType} @ {e.CenterX},{e.CenterY}",
                        null, SearchRank.Score(e.Name, query)))
                    .Where(h => h.Score >= 0).ToList();
            }));

        var all = (await Task.WhenAll(tasks)
            .ConfigureAwait(false)).SelectMany(h => h).ToList();
        var ranked = SearchRank.Rank(all, max);
        return new
        {
            query,
            count = ranked.Count,
            totalFound = all.Count,
            results = ranked,
            firstResultMs = firstHitMs,
            durationMs = totalSw.ElapsedMilliseconds,
            sourceTimingsMs = timings,
            roundtrips = 1,
        };
    }

    /// <summary>Batch step gates — akeli command walay hi:
    /// policy (hamesha mana), custom mana/ijazat, category,
    /// comment reply, voice, sensitive. Batch koi gate bypass
    /// nahi karta.</summary>
    private string? GateCheck(CommandObj synthetic,
        string? boundTaskTitle)
    {
        var policy = PolicyGuard.Evaluate(synthetic);
        if (!policy.Allowed)
            throw new AgentException(ErrorCodes.PolicyRefused,
                policy.Message!);
        var settingsNow = _opt.Settings();
        var texts = PolicyGuard.ExtractTextFields(synthetic.Params)
            .Append(boundTaskTitle ?? "").ToList();
        foreach (var text in texts)
        {
            var forbiddenHit =
                settingsNow.MatchCustomForbidden(text);
            if (forbiddenHit is not null)
                throw new AgentException(ErrorCodes.PolicyRefused,
                    "Yeh kaam aap ne khud mana kiya hua hai: \"" +
                    forbiddenHit.Label + "\". Ijazat page se badal " +
                    "sakte hain.");
            var customHit = settingsNow.MatchCustomPermission(text);
            if (customHit is not null && !customHit.Enabled)
                throw new AgentException(ErrorCodes.PermissionOff,
                    "Yeh kaam abhi band hai: \"" + customHit.Label +
                    "\" ki ijazat Ijazat page par OFF hai.");
        }
        string? commentReplyText = null;
        var categoryId = PermissionClassifier.CategoryFor(
            synthetic, boundTaskTitle);
        if (categoryId is not null)
        {
            var category = PermissionCatalog.Find(categoryId)!;
            if (!settingsNow.IsPermissionEnabled(categoryId))
                throw new AgentException(ErrorCodes.PermissionOff,
                    PermissionClassifier.RefusalMessage(category));
            if (categoryId == PermissionCatalog.CommentReply)
            {
                commentReplyText =
                    OptString(synthetic.Params, "replyText") ??
                    OptString(synthetic.Params, "commentReply") ??
                    (synthetic.Type == CommandTypes.KeyboardType ||
                     synthetic.Type == CommandTypes.UiType
                        ? OptString(synthetic.Params, "text")
                        : null);
                if (!string.IsNullOrWhiteSpace(commentReplyText))
                {
                    var decision =
                        _opt.CommentGuard.Check(commentReplyText);
                    if (!decision.Allowed)
                        throw new AgentException(
                            ErrorCodes.PolicyRefused,
                            decision.Message!);
                }
            }
        }
        if (CommandOrigins.Parse(synthetic.Origin) ==
            CommandOrigin.Voice)
        {
            var voiceCategory =
                OriginGate.VoiceRefusalCategory(synthetic);
            if (voiceCategory is not null)
                throw new AgentException(ErrorCodes.VoiceRefused,
                    OriginGate.VoiceRefusalMessage(voiceCategory));
        }
        // Remote Help: host beech mein band kar de to baqi steps
        // nahi chalte; hamesha-mana kaam batch mein bhi mana hai.
        if (CommandOrigins.Parse(synthetic.Origin) ==
                CommandOrigin.RemoteHelp)
        {
            if (_opt.RemoteHelp is null ||
                !_opt.RemoteHelp.Session.CanAcceptCommands)
                throw new AgentException(
                    ErrorCodes.RemoteHelpNotActive,
                    "Remote Help session band ho gaya hai, baqi " +
                    "steps nahi chale.");
            if (RemoteHelpPolicy.IsForbidden(synthetic,
                    out var helpCategory, out var helpMessage))
                throw new AgentException(ErrorCodes.PolicyRefused,
                    helpMessage + " (" + helpCategory + ")");
        }
        if (SensitiveGate.IsSensitive(synthetic, out var reason))
            throw new AgentException(ErrorCodes.ApprovalRequired,
                "Yeh sensitive kaam hai (" + reason + "), batch " +
                "mein nahi hota; alag command + approval chahiye.");
        return commentReplyText;
    }
}
