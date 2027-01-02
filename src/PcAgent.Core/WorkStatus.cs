namespace PcAgent.Core;

/// <summary>v0.10.2 status patti + timer (user order: screen
/// upar chhoti patti hamesha, kaam wali app dhake nahi; kaam
/// kar raha / ruka / STOP / offline / mukammal rang ke saath;
/// kaam ka naam + abhi konsa step; timer minute:second;
/// gintee progress masalan 23/42; kuch dair progress na ho to
/// "Ruka hua hai — wajah", khamoshi nahi).
/// Correction (user 2026-12-27): kaam rukay to timer NAHI
/// rukega — start se mukammal tak kul time chalta rahega
/// taake saaf pata chale itna time kyun laga. Rukne ka time
/// alag note hota hai (kab, kitni dair, wajah), mukammal
/// report mein kul time + asal kaam time + ruka time/wajah,
/// har step ka time slow step pakarne ke liye.</summary>
public enum WorkPillState
{
    Ready,
    Working,
    Paused,
    Stopped,
    Offline,
    Completed,
}

public sealed record WorkStepTiming(
    string Step, TimeSpan Duration, bool Finished,
    TimeSpan PausedDuration = default)
{
    public string DurationText =>
        WorkStatusTracker.FormatDuration(Duration);
    public TimeSpan ActiveDuration =>
        Duration > PausedDuration
            ? Duration - PausedDuration : TimeSpan.Zero;
    public string ActiveText =>
        WorkStatusTracker.FormatDuration(ActiveDuration);
    public string PausedText =>
        WorkStatusTracker.FormatDuration(PausedDuration);
}

/// <summary>Rukne ka ek waqfa: kab ruka (kaam start ke kitni
/// dair baad + waqt), kitni dair ruka, wajah kya thi.</summary>
public sealed record WorkPauseEvent(
    string Reason, string StartedAtUtc,
    TimeSpan StartedAfter, TimeSpan Duration, bool Finished)
{
    public string StartedAfterText =>
        WorkStatusTracker.FormatDuration(StartedAfter);
    public string DurationText =>
        WorkStatusTracker.FormatDuration(Duration);
}

public sealed record WorkStatusSnapshot(
    WorkPillState State,
    string Label,
    string ColorName,
    string WorkName,
    string StepName,
    TimeSpan Elapsed,
    string ElapsedText,
    int? Completed,
    int? Total,
    string ProgressText,
    string Reason,
    bool TimerRunning,
    IReadOnlyList<WorkStepTiming> StepTimings,
    TimeSpan ActiveElapsed = default,
    TimeSpan PausedElapsed = default,
    IReadOnlyList<WorkPauseEvent>? PauseEvents = null,
    bool PillVisible = false,
    // v0.10.5 background kaam toggle: button sirf jab agent
    // asal mein kaam kar raha ho (active session). Kaam na
    // ho / mukammal report grace mein button nahi.
    // ShowWorkInFront OFF (default) = background, user apna
    // kaam kare; ON = kaam samne nazar aye.
    bool ViewWorkButtonVisible = false,
    bool ShowWorkInFront = false,
    // v0.10.7: do commands ke darmiyan poora task jaari hai
    // (patti + timer + Samne dekho lagatar), sirf ek command
    // ki second bhar ki jhalak nahi.
    bool BetweenCommands = false,
    // Batch ke andar ka action (asal task step ke neeche):
    // asal step naam/gintee is se kabhi nahi badalti.
    string SubStepName = "",
    // v0.14.0 STOP: timer paused rehta hai, STOP ka waqt kul
    // timer mein nahi ginta — alag note hota hai.
    TimeSpan StoppedElapsed = default)
{
    public string ViewWorkButtonText => ShowWorkInFront
        ? WorkStatusTracker.BackgroundButtonText
        : WorkStatusTracker.ShowInFrontButtonText;
    public string ActiveText =>
        WorkStatusTracker.FormatDuration(ActiveElapsed);
    public string PausedText =>
        WorkStatusTracker.FormatDuration(PausedElapsed);
    public string StoppedText =>
        WorkStatusTracker.FormatDuration(StoppedElapsed);
    /// <summary>Mukammal/ruka report: kul time, asal kaam
    /// time, ruka time + wajah — sab saaf.</summary>
    public string TimeReport =>
        $"Kul time {ElapsedText}, asal kaam {ActiveText}, " +
        $"ruka {PausedText}" +
        (StoppedElapsed > TimeSpan.Zero
            ? $", STOP par timer paused {StoppedText} " +
              "(kul mein nahi gina)"
            : "") +
        ((PauseEvents?.Count ?? 0) > 0
            ? " (" + string.Join("; ", PauseEvents!.Select(e =>
                $"{e.StartedAfterText} par ruka, " +
                $"{e.DurationText}, wajah: {e.Reason}")) + ")"
            : "");
    /// <summary>Patti ki doosri line: kaam — step, gintee,
    /// wajah (rukay par wajah lazmi, khamoshi nahi).</summary>
    public string DetailLine
    {
        get
        {
            var parts = new List<string>();
            if (WorkName.Length > 0) parts.Add(WorkName);
            // Gintee step se pehle: lambi line katay bhi to
            // N/total hamesha nazar aye.
            if (ProgressText.Length > 0) parts.Add(ProgressText);
            if (StepName.Length > 0 &&
                !string.Equals(StepName, WorkName,
                    StringComparison.OrdinalIgnoreCase))
                parts.Add(StepName);
            if (SubStepName.Length > 0 &&
                !string.Equals(SubStepName, StepName,
                    StringComparison.OrdinalIgnoreCase))
                parts.Add(SubStepName);
            if (BetweenCommands &&
                State == WorkPillState.Working)
                parts.Add(
                    WorkStatusTracker.BetweenStepText);
            if (Reason.Length > 0) parts.Add(Reason);
            if (State == WorkPillState.Completed)
            {
                // Mukammal update sab saaf: kul, asal, ruka
                // wajah samet, har step ka time.
                parts.Add(TimeReport);
                if (StepTimings.Count > 0)
                    parts.Add("steps: " + string.Join(", ",
                        StepTimings.Select(t =>
                            $"{t.Step} {t.DurationText}")));
            }
            // Ruka waqt sirf asal rukay par dikhe; kaam
            // chaltay/darmiyan purana ruka gintee line par
            // barhta hua nahi lagega.
            else if (PausedElapsed > TimeSpan.Zero &&
                     State is WorkPillState.Paused or
                         WorkPillState.Offline or
                         WorkPillState.Stopped)
                parts.Add($"ruka {PausedText}");
            return string.Join("  ·  ", parts);
        }
    }

    public object ToPayload() => new
    {
        state = State.ToString().ToLowerInvariant(),
        label = Label,
        color = ColorName,
        workName = WorkName,
        stepName = StepName,
        elapsedSeconds = Math.Round(Elapsed.TotalSeconds, 1),
        elapsedText = ElapsedText,
        completed = Completed,
        total = Total,
        progressText = ProgressText,
        pillVisible = PillVisible,
        viewWorkButtonVisible = ViewWorkButtonVisible,
        viewWorkButtonText = ViewWorkButtonText,
        showWorkInFront = ShowWorkInFront,
        betweenCommands = BetweenCommands,
        subStepName = SubStepName,
        reason = Reason,
        timerRunning = TimerRunning,
        activeSeconds = Math.Round(
            ActiveElapsed.TotalSeconds, 1),
        activeText = ActiveText,
        pausedSeconds = Math.Round(
            PausedElapsed.TotalSeconds, 1),
        pausedText = PausedText,
        stoppedSeconds = Math.Round(
            StoppedElapsed.TotalSeconds, 1),
        stoppedText = StoppedText,
        timeReport = TimeReport,
        pauseEvents = (PauseEvents ??
            Array.Empty<WorkPauseEvent>()).Select(e => new
        {
            reason = e.Reason,
            startedAtUtc = e.StartedAtUtc,
            startedAfterText = e.StartedAfterText,
            seconds = Math.Round(e.Duration.TotalSeconds, 1),
            durationText = e.DurationText,
            finished = e.Finished,
        }).ToList(),
        stepTimings = StepTimings.Select(s => new
        {
            step = s.Step,
            seconds = Math.Round(s.Duration.TotalSeconds, 1),
            durationText = s.DurationText,
            activeText = s.ActiveText,
            pausedText = s.PausedText,
            finished = s.Finished,
        }).ToList(),
    };
}

/// <summary>Patti ki jagah/size ka saaf hisaab: screen upar
/// beech mein chhoti patti, kaam wali app ka sirf upar wala
/// kinara dhake, poori screen kabhi nahi.</summary>
public static class StatusPillLayout
{
    public const int HeightLogical = 52;
    public const int TopMarginLogical = 8;
    public const int MinWidthLogical = 380;
    public const int MaxWidthLogical = 760;
    /// <summary>v0.10.5 toggle button size (logical, DPI se
    /// scale): "Samne dekho"/"Background" 150% par saaf
    /// parha jaye, text kata nahi.</summary>
    public const int ViewWorkButtonWidthLogical = 128;
    public const int ViewWorkButtonHeightLogical = 40;
    public const int ViewWorkButtonGapLogical = 10;

    /// <summary>Button patti ke dayein kinare, darmiyan mein.
    /// Timer is ke bayein aata hai; text jagah is ke hisaab
    /// se kam hoti hai, kuch dhakta nahi.</summary>
    public static (int X, int Y, int Width, int Height)
        PlaceViewWorkButton(int pillWidthPx, int pillHeightPx,
            int padPx, int buttonWidthPx, int buttonHeightPx)
    {
        var width = Math.Clamp(buttonWidthPx, 1,
            Math.Max(1, pillWidthPx - padPx * 2));
        var height = Math.Clamp(buttonHeightPx, 1,
            Math.Max(1, pillHeightPx - 8));
        var x = Math.Max(padPx, pillWidthPx - padPx - width);
        var y = Math.Max(0, (pillHeightPx - height) / 2);
        return (x, y, width, height);
    }

    public static bool ViewWorkButtonContains(
        (int X, int Y, int Width, int Height) rect,
        int pointX, int pointY) =>
        pointX >= rect.X && pointX < rect.X + rect.Width &&
        pointY >= rect.Y && pointY < rect.Y + rect.Height;

    /// <summary>v0.10.8: button par click drag nahi banna
    /// chahiye. 150% scaling par haath/agent click mein
    /// chhoti harkat aam hai; pehle 6 logical px se zyada
    /// harkat par click drag ban jata tha aur toggle
    /// chalta hi nahi tha. Button par down hua ho to up
    /// kahin qareeb ho, click hi gina jayega.</summary>
    public static bool IsToggleClick(bool downOnButton,
        int downX, int downY, int upX, int upY,
        int slopPx) =>
        downOnButton &&
        Math.Abs(upX - downX) <= Math.Max(24, slopPx) &&
        Math.Abs(upY - downY) <= Math.Max(24, slopPx);

    public static (int X, int Y, int Width, int Height) Place(
        int workX, int workY, int workWidth, int workHeight,
        int desiredWidthPx, int heightPx, int topMarginPx)
    {
        var maxWidth = Math.Max(200, workWidth - 16);
        var width = Math.Clamp(desiredWidthPx, 200, maxWidth);
        var height = Math.Clamp(heightPx, 32,
            Math.Max(32, workHeight - 16));
        var x = workX + Math.Max(0, (workWidth - width) / 2);
        // v0.10.8 (Aamir: toggle theek kaam nahi karta, patti
        // upar top-nav/Bell/bookmarks dhakti thi aur click
        // wahan lagta tha): patti ab screen ke neeche beech
        // mein, taskbar ke upar — upar wali app navigation
        // kabhi nahi dhakegi.
        var y = workY + Math.Max(0,
            workHeight - height - Math.Max(0, topMarginPx));
        return (x, y, width, height);
    }

    public static string Truncate(string text, int maxChars)
    {
        text = (text ?? "").Trim();
        if (maxChars < 4 || text.Length <= maxChars) return text;
        return text[..(maxChars - 1)].TrimEnd() + "…";
    }
}

public sealed class WorkStatusTracker
{
    /// <summary>Itni dair naya progress na aye to patti
    /// "Ruka hua hai — wajah" dikhayegi, khamoshi nahi.</summary>
    public static readonly TimeSpan DefaultNoProgressAfter =
        TimeSpan.FromSeconds(15);
    /// <summary>Mukammal/fail ke baad patti itni dair report
    /// dikha kar chhup jayegi (user correction: patti sirf
    /// kaam ke doran, hamesha yahin nahi).</summary>
    public static readonly TimeSpan FinishedPillGrace =
        TimeSpan.FromSeconds(8);
    /// <summary>v0.10.7 (user: patti/button sirf command ki
    /// second aata hai, darmiyan gayab): ek command khatam
    /// honay se poora task khatam nahi hota. Agli command
    /// tak patti + timer + "Samne dekho" lagatar rahenge.
    /// Itni dair koi agli command na aye aur task band
    /// karne ka signal (workFinal / task.complete) bhi na
    /// aye to task wahin mukammal/ruka maan kar report
    /// dikha kar patti chhup jayegi — hamesha latki nahi
    /// rahegi.</summary>
    public static readonly TimeSpan BetweenCommandsGrace =
        TimeSpan.FromSeconds(90); // v0.11.0: 180 se kam, kaam na ho to patti latki nahi
    public const string BetweenStepText =
        "Agla step tayyar ho raha hai";
    public const string BetweenReason =
        "commands ke darmiyan agla step tayyar ho raha hai";
    /// <summary>v0.10.5 toggle (user wazahat: agent ko kaam
    /// kaha, mujko bhi usi waqt kaam karna hai to agent
    /// background mein karta rahe; mera kaam ho jaye to
    /// option ON karon to kaam nazar aye jo kar raha hai).
    /// Default background/OFF; ON par agent window/Kaam page
    /// samne; phir OFF par wapas background. Toggle sirf
    /// kaam ke doran hai.</summary>
    public const string ShowInFrontButtonText = "Samne dekho";
    public const string BackgroundButtonText = "Background";
    /// <summary>Grace par band task itni dair ke andar wahi
    /// naam se wapas aye to wahi timer jaari hoga.</summary>
    public static readonly TimeSpan ResumeAfterGraceWindow =
        TimeSpan.FromMinutes(30);

    /// <summary>Halat badli: patti foran refresh ho, 500ms
    /// poll ka intezar nahi — pehli command se hi patti
    /// nazar aye (screenshot se pehle).</summary>
    public event Action? Changed;

    private void Notify()
    {
        try { Changed?.Invoke(); } catch { }
    }

    /// <summary>"Step 5/28: Screenshot check" / "5/28 - naam"
    /// se gintee + asal step naam alag karo. Gintee na ho to
    /// naam waisa hi, gintee null.</summary>
    public static (string Step, int? Completed, int? Total)
        ParseStepProgress(string? stepName)
    {
        var text = Clean(stepName);
        var m = System.Text.RegularExpressions.Regex.Match(
            text,
            @"^(?:step\s*)?(\d{1,6})\s*/\s*(\d{1,6})" +
            @"\s*(?:[:\-–—.]+\s*)?(.*)$",
            System.Text.RegularExpressions.RegexOptions
                .IgnoreCase);
        if (!m.Success ||
            !int.TryParse(m.Groups[1].Value, out var done) ||
            !int.TryParse(m.Groups[2].Value, out var total) ||
            total <= 0 || done < 0 || done > total)
            return (text, null, null);
        var rest = m.Groups[3].Value.Trim();
        return (rest.Length > 0 ? rest : text, done, total);
    }

    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _noProgressAfter;
    private readonly List<Session> _stack = new();
    private Session? _lastFinished;
    private bool _stopped;
    private bool _offline;
    private bool _showWorkInFront;
    private string _externalReason = "";

    public WorkStatusTracker(Func<DateTimeOffset>? clock = null,
        TimeSpan? noProgressAfter = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _noProgressAfter = noProgressAfter is { } t &&
            t > TimeSpan.Zero ? t : DefaultNoProgressAfter;
    }

    private sealed class Session
    {
        public required string Id;
        // Poora task ek session: har nayi command isi par
        // jaari hoti hai, CurrentCommandId us command ki id
        // hai taake gui.batch progress isi session ko mile.
        public string CurrentCommandId = "";
        public string GroupKey = "";
        public bool WorkNameExplicit;
        public bool ProgressExplicit;
        // Is command ke doran progress updates ana expected
        // hain (gui/ui.batch har step par)? Akeli lambi
        // command (shell/export/wait) progress nahi bhejti —
        // usay 15s khamoshi par "ruka hua" kehna jhoot hai,
        // woh asal mein chal rahi hai.
        public bool ExpectProgress;
        public string WorkName = "";
        public string StepName = "";
        public string SubStepName = "";
        public bool StepOpen;
        public int ActiveCommands;
        public HashSet<string> CommandIds = new();
        // Grace par band hua task wahi naam se wapas aye to
        // timer wahin se jaari (reset/jump nahi).
        public bool FinalizedFromBetween;
        public int? Completed;
        public int? Total;
        public string Reason = "";
        public bool Paused;
        public bool CompletedWork;
        // Command khatam, task jaari: agli command ka
        // intezar. LastCommandOk batata hai aakhri command
        // theek hui ya masla aya (idle par wahi report).
        public bool BetweenCommands;
        public DateTimeOffset? BetweenSince;
        public bool LastCommandOk = true;
        public int CommandsDone;
        public DateTimeOffset StartedAt;
        public DateTimeOffset? FinishedAt;
        // Report dikhane ka waqt (idle-finalize par FinishedAt
        // aakhri command ka waqt hai, report ab dikhegi).
        public DateTimeOffset? ReportShownAt;
        public TimeSpan ActiveAccumulated;
        public DateTimeOffset? ActiveSince;
        public DateTimeOffset LastProgressAt;
        public DateTimeOffset StepStartedAt;
        public TimeSpan StepPausedAccumulated;
        public DateTimeOffset? StepPauseStartedAt;
        public TimeSpan PausedAccumulated;
        public DateTimeOffset? PauseStartedAt;
        // v0.14.0 STOP freeze: STOP ke doran kul timer,
        // gintee aur ruka waqt sab wahin rukay rehte hain.
        public TimeSpan StopAccumulated;
        public DateTimeOffset? StopStartedAt;
        public string PauseKind = "";
        public string PauseReasonOpen = "";
        public List<WorkPauseEvent> PauseEvents = new();
        public List<WorkStepTiming> Timings = new();
    }

    private DateTimeOffset Now() => _clock();

    private static string Clean(string? text, int max = 120)
    {
        var clean = CheckpointRedactor.Clean(text, max)
            .Replace("\r", " ").Replace("\n", " ").Trim();
        while (clean.Contains("  "))
            clean = clean.Replace("  ", " ");
        return clean;
    }

    /// <summary>Command shuru. v0.10.7: pichli command ke
    /// baad task jaari ho (commands ke darmiyan wali halat)
    /// to yahi command usi poore task ka agla step hai —
    /// timer wahin se jaari (0 se nahi), kaam ka naam aur
    /// "Samne dekho" toggle barqarar, patti gayab nahi hui
    /// thi. Sirf wazeh doosra task (alag groupKey: taskId ya
    /// wazeh workName) aye to purana band karke naya timer.
    /// v0.14.0 foreground: "Step N/total: naam" se gintee +
    /// asal step naam; chal rahe task ke andar wahi naam ki
    /// command (status/fast-lane samet) naya session/timer
    /// nahi banayegi; grace par band task wahi naam se
    /// wapas aye to timer wahin se jaari, reset/jump nahi.
    /// Wapas session id milta hai.</summary>
    public string Begin(string workName, string? stepName = null,
        int? completed = null, int? total = null, string? id = null,
        string? groupKey = null, bool workNameExplicit = false,
        bool progressExplicit = false,
        bool? expectProgress = null)
    {
        string result;
        lock (_lock)
        {
            var now = Now();
            ExpireBetweenLocked(now);
            var cleanName = Clean(workName) is { Length: > 0 } w
                ? w : "Kaam";
            var cleanGroup = Clean(groupKey, 200);
            // Step label wali gintee: wazeh params na hon to
            // label hi gintee hai (Step 5/28), naam asal.
            var (parsedStep, parsedDone, parsedTotal) =
                ParseStepProgress(stepName);
            if (parsedTotal is not null && !progressExplicit)
            {
                completed = parsedDone;
                total = parsedTotal;
                progressExplicit = true;
            }
            var cleanStep = parsedStep;
            var top = _stack.Count > 0 ? _stack[^1] : null;
            bool SameTask(Session session) =>
                (cleanGroup.Length > 0 &&
                 string.Equals(cleanGroup, session.GroupKey,
                     StringComparison.OrdinalIgnoreCase)) ||
                (cleanGroup.Length == 0 &&
                 session.GroupKey.Length > 0);
            if (top is { BetweenCommands: true })
            {
                // Wahi task sirf saboot par: groupKey dono
                // taraf wahi ho, ya chal raha task wazeh naam/
                // taskId wala ho aur agli command us ke andar
                // ka step ho (groupKey khali). Dono taraf
                // groupKey khali = alag kaam ho sakta hai —
                // purane timer mein join nahi hoga, naya
                // timer 0 se. Khali groupKey wale purane kaam
                // par wazeh naya task aye to woh bhi alag hai.
                if (SameTask(top) && _stopped)
                    // STOP par nayi command gintee/step nahi
                    // badhayegi — wahin ruka rahega.
                    return top.Id;
                if (SameTask(top))
                    result = ContinueTaskLocked(top, now,
                        cleanName, cleanStep, completed, total,
                        id, cleanGroup, workNameExplicit,
                        progressExplicit, expectProgress);
                else
                {
                    // Wazeh doosra task: purana wahin band
                    // (report purani jagah mehfooz), naya
                    // timer 0 se.
                    FinalizeBetweenLocked(top, now);
                    result = BeginNewLocked(now, cleanName,
                        cleanStep, completed, total, id,
                        cleanGroup, workNameExplicit,
                        progressExplicit, expectProgress);
                }
            }
            else if (top is not null && SameTask(top))
            {
                // Task chal raha hai aur yahi naam ki doosri
                // command andar ayi (masalan status check):
                // naya session/timer bilkul nahi, yahi task
                // ka step/gintee aage badhega.
                if (_stopped) return top.Id;
                result = JoinActiveLocked(top, now, cleanName,
                    cleanStep, completed, total, id,
                    workNameExplicit, progressExplicit,
                    expectProgress);
            }
            else if (top is null && cleanGroup.Length > 0 &&
                     _lastFinished is { FinalizedFromBetween: true }
                         finished &&
                     string.Equals(cleanGroup, finished.GroupKey,
                         StringComparison.OrdinalIgnoreCase) &&
                     finished.ReportShownAt is { } shownAt &&
                     now - shownAt <= ResumeAfterGraceWindow &&
                     !_stopped)
            {
                // Grace khamoshi par band hua tha, kaam asal
                // mein wahi jaari hai: band waqt timer mein
                // nahi gina jayega (timestamps utna aage),
                // timer wahin se jaari jahan ruka tha —
                // 0 se reset bhi nahi, achanak jump bhi nahi.
                var gap = finished.FinishedAt is { } finAt &&
                    now > finAt ? now - finAt : TimeSpan.Zero;
                finished.StartedAt += gap;
                finished.StepStartedAt += gap;
                finished.LastProgressAt += gap;
                finished.FinishedAt = null;
                finished.ReportShownAt = null;
                finished.CompletedWork = false;
                finished.Paused = false;
                finished.Reason = "";
                finished.FinalizedFromBetween = false;
                finished.BetweenCommands = true;
                finished.BetweenSince = now;
                _stack.Add(finished);
                _lastFinished = null;
                result = ContinueTaskLocked(finished, now,
                    cleanName, cleanStep, completed, total,
                    id, cleanGroup, workNameExplicit,
                    progressExplicit, expectProgress);
            }
            else
                result = BeginNewLocked(now, cleanName,
                    cleanStep, completed, total, id,
                    cleanGroup, workNameExplicit,
                    progressExplicit, expectProgress);
        }
        Notify();
        return result;
    }

    private string BeginNewLocked(DateTimeOffset now,
        string cleanName, string cleanStep, int? completed,
        int? total, string? id, string cleanGroup,
        bool workNameExplicit, bool progressExplicit,
        bool? expectProgress)
    {
        // Naya kaam hamesha background se shuru: window
        // khud samne aa kar user ka kaam nahi rokegi.
        // Andar wala kaam ho to toggle halat barqarar.
        if (_stack.Count == 0) _showWorkInFront = false;
        // Neeche walay kaam ka kul timer chalta rahega,
        // sirf asal-kaam time andar walay ke doran rukega.
        if (_stack.Count > 0) FreezeActive(_stack[^1], now);
        var session = new Session
        {
            Id = Guid.NewGuid().ToString("N"),
            CurrentCommandId = id ?? "",
            GroupKey = cleanGroup,
            WorkNameExplicit = workNameExplicit,
            ProgressExplicit = progressExplicit,
            ExpectProgress = expectProgress ?? total is > 0,
            WorkName = cleanName,
            StepName = cleanStep,
            Completed = ClampCount(completed, total),
            Total = total is > 0 ? total : null,
            StartedAt = now,
            StepStartedAt = now,
            LastProgressAt = now,
            StepOpen = true,
            ActiveCommands = 1,
        };
        if (!string.IsNullOrWhiteSpace(id))
            session.CommandIds.Add(id);
        if (session.StepName.Length == 0)
            session.StepName = session.WorkName;
        if (_stopped) session.StopStartedAt = now;
        _stack.Add(session);
        MaybeStart(session, now);
        return session.Id;
    }

    /// <summary>Chal rahe task ke andar wahi task ki command:
    /// timer/session wahi, sirf step/gintee aage. Andar wali
    /// command khatam honay se task darmiyan nahi jayega jab
    /// tak bahar wali bhi khatam na ho (ActiveCommands).</summary>
    private string JoinActiveLocked(Session session,
        DateTimeOffset now, string cleanName, string cleanStep,
        int? completed, int? total, string? id,
        bool workNameExplicit, bool progressExplicit,
        bool? expectProgress)
    {
        session.ActiveCommands++;
        if (!string.IsNullOrWhiteSpace(id))
        {
            session.CommandIds.Add(id);
            session.CurrentCommandId = id;
        }
        // Andar wali halki command bahar wali batch ki
        // progress tawaqqu khatam nahi karegi.
        if (expectProgress == true)
            session.ExpectProgress = true;
        if (session.Paused && !_offline &&
            session.PauseKind != "external")
        {
            EndPause(session, now);
            session.Paused = false;
            session.Reason = "";
        }
        if (workNameExplicit)
        {
            session.WorkName = cleanName;
            session.WorkNameExplicit = true;
        }
        if (progressExplicit)
        {
            if (total is > 0) session.Total = total;
            if (completed is not null)
                session.Completed = ClampCount(completed,
                    session.Total);
            session.ProgressExplicit = true;
        }
        if (cleanStep.Length > 0 &&
            !string.Equals(cleanStep, session.StepName,
                StringComparison.Ordinal))
        {
            CloseStep(session, now, finished: true);
            session.StepName = cleanStep;
            session.SubStepName = "";
            session.StepStartedAt = now;
            session.StepOpen = true;
            session.StepPausedAccumulated = TimeSpan.Zero;
            session.StepPauseStartedAt =
                session.PauseStartedAt is null ? null : now;
        }
        session.LastProgressAt = now;
        MaybeStart(session, now);
        return session.Id;
    }

    /// <summary>Commands ke darmiyan se agli command: wahi
    /// session, wahi timer. Darmiyan ka waqt asal kaam ka
    /// hissa hai (agla step tayyar ho raha tha) — ruka waqt
    /// mein nahi ginta, kul timer kabhi ruka hi nahi tha.</summary>
    private string ContinueTaskLocked(Session session,
        DateTimeOffset now, string cleanName, string? stepName,
        int? completed, int? total, string? id,
        string cleanGroup, bool workNameExplicit,
        bool progressExplicit, bool? expectProgress = null)
    {
        EndPause(session, now);
        // Har command apni progress tawaqqu lati hai: batch
        // step progress degi, akeli lambi command nahi —
        // purani command ki tawaqqu agli par nahi lagegi.
        session.ExpectProgress =
            expectProgress ?? total is > 0;
        session.BetweenCommands = false;
        session.BetweenSince = null;
        session.Paused = false;
        session.Reason = "";
        session.ActiveCommands = 1;
        session.CommandIds.Clear();
        if (!string.IsNullOrWhiteSpace(id))
            session.CommandIds.Add(id);
        session.CurrentCommandId = id ?? "";
        if (cleanGroup.Length > 0)
            session.GroupKey = cleanGroup;
        // Kaam ka naam: wazeh naam aye to wahi; warna pehla
        // naam barqarar (har command ka auto naam — Screenshot,
        // Mouse chalaya — poore task ka naam nahi badlega).
        if (workNameExplicit)
        {
            session.WorkName = cleanName;
            session.WorkNameExplicit = true;
        }
        // Gintee: wazeh progress (workCompleted/workTotal ya
        // bound task) hamesha lage; command-wali gintee
        // (gui.batch actions) sirf tab jab purani bhi waisi
        // thi, warna poore task ki gintee kharab na ho.
        if (progressExplicit)
        {
            if (total is > 0) session.Total = total;
            if (completed is not null)
                session.Completed = ClampCount(completed,
                    session.Total);
            session.ProgressExplicit = true;
        }
        else if (!session.ProgressExplicit)
        {
            session.Total = total is > 0 ? total : null;
            session.Completed = ClampCount(completed, total);
        }
        // Pichla asal step band (darmiyan waqt samet), naya
        // asal step shuru. Step naam na aye to purana asal
        // naam hi rahega, "agla step" naam nahi banega.
        CloseStep(session, now, finished: true);
        var (step, _, _) = ParseStepProgress(stepName);
        if (step.Length > 0) session.StepName = step;
        session.SubStepName = "";
        session.StepStartedAt = now;
        session.StepOpen = true;
        session.StepPausedAccumulated = TimeSpan.Zero;
        session.StepPauseStartedAt = null;
        session.LastProgressAt = now;
        MaybeStart(session, now);
        return session.Id;
    }

    /// <summary>Abhi konsa step hai + gintee. Step badle to
    /// purane step ka time note ho jata hai (speed ke liye).
    /// Wazeh task gintee (N/total) ho to batch ke andar ki
    /// gintee/action asal step/gintee nahi badlegi — woh
    /// sub-step ban kar neeche dikhega.</summary>
    public void UpdateStep(string? id, string stepName,
        int? completed = null, int? total = null)
    {
        lock (_lock)
        {
            // v0.14.0: STOP par gintee/step barhna band.
            if (_stopped) return;
            var session = Find(id);
            if (session is null || session.CompletedWork) return;
            var now = Now();
            var (clean, parsedDone, parsedTotal) =
                ParseStepProgress(stepName);
            completed ??= parsedDone;
            total ??= parsedTotal;
            // Batch andar ki gintee task gintee se alag hai:
            // asal step/gintee mehfooz, action sub-step.
            var subStepOnly = session.ProgressExplicit &&
                session.Total is > 0 && total is > 0 &&
                total != session.Total;
            if (subStepOnly)
            {
                if (clean.Length > 0 &&
                    !string.Equals(clean, session.StepName,
                        StringComparison.Ordinal))
                    session.SubStepName = clean;
            }
            else
            {
                if (clean.Length > 0 &&
                    !string.Equals(clean, session.StepName,
                        StringComparison.Ordinal))
                {
                    CloseStep(session, now, finished: true);
                    session.StepName = clean;
                    session.SubStepName = "";
                    session.StepStartedAt = now;
                    session.StepOpen = true;
                    session.StepPausedAccumulated =
                        TimeSpan.Zero;
                    session.StepPauseStartedAt =
                        session.PauseStartedAt is null
                            ? null : now;
                }
                if (total is > 0) session.Total = total;
                if (completed is not null)
                    session.Completed = ClampCount(completed,
                        session.Total);
            }
            session.LastProgressAt = now;
            // Naya step/progress aya = kaam phir chal raha hai
            // (ruka waqfa band, kul timer chalta raha tha).
            // Commands ke darmiyan se bhi yahi jaari hoga.
            if ((session.Paused || session.BetweenCommands) &&
                !_stopped && !_offline)
            {
                EndPause(session, now);
                session.BetweenCommands = false;
                session.BetweenSince = null;
                session.Paused = false;
                session.Reason = "";
                MaybeStart(session, now);
            }
        }
        Notify();
    }

    public void Progress(string? id, int completed, int? total = null,
        string? stepName = null)
    {
        if (stepName is not null)
            UpdateStep(id, stepName, completed, total);
        else
            UpdateStep(id, FindStepName(id), completed, total);
    }

    private string FindStepName(string? id)
    {
        lock (_lock) return Find(id)?.StepName ?? "";
    }

    /// <summary>Kaam ruka: kul timer NAHI rukta, rukne ka
    /// waqfa kab/kitni dair/wajah alag note hota hai.</summary>
    public void Pause(string? id, string reason)
    {
        lock (_lock)
        {
            var session = Find(id);
            if (session is null || session.CompletedWork) return;
            var clean = Clean(reason) is { Length: > 0 } r
                ? r : "wajah maloom nahi";
            StartPause(session, Now(), clean, "explicit");
            session.Paused = true;
            session.Reason = clean;
        }
        Notify();
    }

    public void Resume(string? id, string? stepName = null)
    {
        lock (_lock)
        {
            // STOP mein resume nahi — Dobara ON pehle.
            if (_stopped) return;
            var session = Find(id);
            if (session is null || session.CompletedWork) return;
            var now = Now();
            EndPause(session, now);
            session.BetweenCommands = false;
            session.BetweenSince = null;
            session.Paused = false;
            session.Reason = "";
            session.LastProgressAt = now;
            var (clean, done, tot) =
                ParseStepProgress(stepName);
            if (tot is not null)
            {
                session.Total = tot;
                session.Completed = done;
                session.ProgressExplicit = true;
            }
            if (clean.Length > 0 && clean != session.StepName)
            {
                CloseStep(session, now, finished: true);
                session.StepName = clean;
                session.SubStepName = "";
                session.StepStartedAt = now;
                session.StepOpen = true;
                session.StepPausedAccumulated = TimeSpan.Zero;
                session.StepPauseStartedAt = null;
            }
            MaybeStart(session, now);
        }
        Notify();
    }

    /// <summary>Kaam mukammal: kul time (start se ab tak,
    /// ruka waqt samet) + asal kaam + ruka time/wajah report,
    /// gintee poori, har step ka time note.</summary>
    public void Complete(string? id, int? completed = null,
        int? total = null)
    {
        lock (_lock)
        {
            if (_stopped) return; // STOP: halat wahin ruki
            var session = Find(id);
            if (session is null) return;
            var now = Now();
            if (total is > 0) session.Total = total;
            // Gintee asal hi rahegi: mukammal signal par
            // 5/28 ko khud 28/28 bana dena jhoot hai.
            // Sirf di hui gintee lagegi, warna wahin ki wahin.
            if (completed is not null)
                session.Completed = ClampCount(completed,
                    session.Total);
            EndPause(session, now);
            FreezeActive(session, now);
            CloseStep(session, now, finished: true);
            session.FinishedAt = now;
            session.ReportShownAt = now;
            session.BetweenCommands = false;
            session.BetweenSince = null;
            session.Paused = false;
            session.Reason = "";
            session.CompletedWork = true;
            session.FinalizedFromBetween = false;
            session.ActiveCommands = 0;
            session.CommandIds.Clear();
            session.SubStepName = "";
            _stack.Remove(session);
            _lastFinished = session;
            if (_stack.Count == 0) _showWorkInFront = false;
            RestartTop(now);
        }
        Notify();
    }

    /// <summary>Kaam ruk gaya (fail): mukammal nahi lagta,
    /// "Ruka hua hai — wajah" + gintee wahin ki wahin.</summary>
    public void Fail(string? id, string reason,
        int? completed = null, int? total = null)
    {
        lock (_lock)
        {
            if (_stopped) return; // STOP: halat wahin ruki
            var session = Find(id);
            if (session is null) return;
            var now = Now();
            if (total is > 0) session.Total = total;
            if (completed is not null)
                session.Completed = ClampCount(completed,
                    session.Total);
            var clean = Clean(reason) is { Length: > 0 } r
                ? r : "kaam ke darmiyan masla aa gaya";
            if (session.PauseStartedAt is null)
                StartPause(session, now, clean, "fail");
            EndPause(session, now);
            FreezeActive(session, now);
            CloseStep(session, now, finished: false);
            session.FinishedAt = now;
            session.ReportShownAt = now;
            session.BetweenCommands = false;
            session.BetweenSince = null;
            session.Paused = true;
            session.CompletedWork = false;
            session.Reason = clean;
            session.FinalizedFromBetween = false;
            session.ActiveCommands = 0;
            session.CommandIds.Clear();
            session.SubStepName = "";
            _stack.Remove(session);
            _lastFinished = session;
            if (_stack.Count == 0) _showWorkInFront = false;
            RestartTop(now);
        }
        Notify();
    }

    /// <summary>v0.10.7: ek command mukammal, poora task
    /// jaari. Patti + timer + "Samne dekho" commands ke
    /// darmiyan bhi lagatar rahenge; agli command isi
    /// session ko aage badhayegi. Task asal mein khatam
    /// ho to Complete (workFinal / task.complete) ya
    /// BetweenCommandsGrace ki khamoshi par mukammal
    /// report dikha kar patti chhup jayegi.</summary>
    public void CompleteCommand(string? id,
        int? completed = null, int? total = null,
        bool progressExplicit = false)
    {
        lock (_lock)
        {
            if (_stopped) return; // STOP: halat wahin ruki
            var session = Find(id);
            if (session is null || session.CompletedWork)
                return;
            var now = Now();
            // Poore task ki wazeh gintee command-wali gintee
            // (gui.batch 3/3) se kharab na ho.
            if (progressExplicit || !session.ProgressExplicit)
            {
                if (total is > 0) session.Total = total;
                if (completed is not null)
                    session.Completed = ClampCount(completed,
                        session.Total);
            }
            if (LeaveCommandLocked(session, id)) return;
            EnterBetweenLocked(session, now, ok: true, "");
        }
        Notify();
    }

    /// <summary>Command mein masla aya, task abhi band nahi:
    /// patti peeli wajah ke saath, timer + button lagatar,
    /// agli command (theek karke dobara) isi task ko jaari
    /// karegi. Khamoshi ki hadd par ruka report + chhup.</summary>
    public void FailCommand(string? id, string reason,
        int? completed = null, int? total = null,
        bool progressExplicit = false)
    {
        lock (_lock)
        {
            if (_stopped) return; // STOP: halat wahin ruki
            var session = Find(id);
            if (session is null || session.CompletedWork)
                return;
            var now = Now();
            if (progressExplicit || !session.ProgressExplicit)
            {
                if (total is > 0) session.Total = total;
                if (completed is not null)
                    session.Completed = ClampCount(completed,
                        session.Total);
            }
            var clean = Clean(reason) is { Length: > 0 } r
                ? r : "kaam ke darmiyan masla aa gaya";
            if (LeaveCommandLocked(session, id)) return;
            EnterBetweenLocked(session, now, ok: false, clean);
        }
        Notify();
    }

    /// <summary>Task jaan boojh kar roka (task.pause): patti
    /// ruka wajah ke saath, timer + button barqarar, agli
    /// command wahin se jaari karegi.</summary>
    public void PauseCommand(string? id, string reason)
    {
        lock (_lock)
        {
            if (_stopped) return; // STOP: halat wahin ruki
            var session = Find(id);
            if (session is null || session.CompletedWork)
                return;
            var clean = Clean(reason) is { Length: > 0 } r
                ? r : "kaam roka gaya hai";
            if (LeaveCommandLocked(session, id)) return;
            EnterBetweenLocked(session, Now(), ok: false,
                clean);
        }
        Notify();
    }

    /// <summary>Andar wali command khatam: bahar wali abhi
    /// chal rahi ho to task darmiyan/ruka nahi hoga.</summary>
    private bool LeaveCommandLocked(Session session,
        string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
            session.CommandIds.Remove(id);
        if (session.ActiveCommands > 1)
        {
            session.ActiveCommands--;
            session.CommandsDone++;
            return true;
        }
        return false;
    }

    private void EnterBetweenLocked(Session session,
        DateTimeOffset now, bool ok, string reason)
    {
        session.CommandsDone++;
        session.LastCommandOk = ok;
        session.BetweenCommands = true;
        session.BetweenSince = now;
        session.CurrentCommandId = "";
        session.CommandIds.Clear();
        session.ActiveCommands = 0;
        session.LastProgressAt = now;
        if (ok)
        {
            // Darmiyan waqt ruka NAHI hai: agla step tayyar
            // ho raha hai, asal kaam ka hissa hai. Asal step
            // naam + gintee wahin, ruka waqt nahi barhega,
            // asal-kaam time chalta rahega.
            session.Paused = false;
            session.Reason = "";
            MaybeStart(session, now);
        }
        else
        {
            // Asal rukna (fail/roka): step band, ruka waqfa
            // wajah ke saath note, asal step naam wahin.
            CloseStep(session, now, finished: false);
            session.Paused = true;
            session.Reason = reason;
            StartPause(session, now, reason, "between");
        }
    }

    /// <summary>Poora task asal mein mukammal (signal mil
    /// gaya): mukammal report, phir patti chhup. Darmiyan
    /// wali halat se bhi chalega.</summary>
    public void CompleteTask(int? completed = null,
        int? total = null)
    {
        string? id;
        lock (_lock)
            id = _stack.Count > 0 ? _stack[^1].Id : null;
        if (id is not null) Complete(id, completed, total);
    }

    /// <summary>Commands ke darmiyan khamoshi hadd se barh
    /// jaye to task wahin band: aakhri command theek thi
    /// to mukammal, masla/roka tha to ruka report. Kul
    /// time aakhri command tak ka (trailing intezar task
    /// ka time nahi), report ab dikhegi phir chhup.</summary>
    private void ExpireBetweenLocked(DateTimeOffset now)
    {
        // STOP par grace bhi paused — task khud band nahi hoga.
        if (_stopped || _stack.Count == 0) return;
        var top = _stack[^1];
        if (top.BetweenCommands &&
            top.BetweenSince is { } since &&
            now - since >= BetweenCommandsGrace)
            FinalizeBetweenLocked(top, now);
    }

    private void FinalizeBetweenLocked(Session session,
        DateTimeOffset now)
    {
        var finishedAt = session.BetweenSince ?? now;
        // Trailing intezar kisi gintee mein nahi: asal step
        // aakhri command par band, ruka/asal waqt wahin tak.
        CloseStep(session, finishedAt, session.LastCommandOk);
        EndPause(session, finishedAt);
        FreezeActive(session, finishedAt);
        session.SubStepName = "";
        session.FinalizedFromBetween = true;
        if (session.LastCommandOk)
        {
            // Khamoshi mukammal honay ka saboot NAHI hai:
            // agli command nahi ayi to patti "Mukammal ho
            // gaya" jhoot nahi kahegi. Gintee wahi asal,
            // halat ruka hua wajah ke saath; wahi naam
            // wapas aye to wahin se jaari.
            session.Paused = true;
            session.Reason =
                "agli command nahi ayi — kaam mukammal " +
                "confirm nahi hua";
            session.CompletedWork = false;
        }
        else
        {
            session.Paused = true;
            session.CompletedWork = false;
            if (session.Reason.Length == 0)
                session.Reason =
                    "kaam ke darmiyan masla aa gaya";
        }
        session.FinishedAt = finishedAt;
        session.ReportShownAt = now;
        session.BetweenCommands = false;
        session.BetweenSince = null;
        session.CurrentCommandId = "";
        session.CommandIds.Clear();
        session.ActiveCommands = 0;
        _stack.Remove(session);
        _lastFinished = session;
        if (_stack.Count == 0) _showWorkInFront = false;
        RestartTop(now);
    }

    /// <summary>v0.10.5 toggle badlo. Sirf active kaam par
    /// chalega; kaam na ho to ON nahi hoga (button bhi nahi
    /// aata). Wapas nayi halat milti hai: true = samne
    /// dekho ON, false = background.</summary>
    public bool ToggleShowWorkInFront()
    {
        bool result;
        lock (_lock)
        {
            if (_stack.Count == 0)
            {
                _showWorkInFront = false;
                result = false;
            }
            else
            {
                _showWorkInFront = !_showWorkInFront;
                result = _showWorkInFront;
            }
        }
        Notify();
        return result;
    }

    public bool SetShowWorkInFront(bool showInFront)
    {
        bool result;
        lock (_lock)
        {
            _showWorkInFront = showInFront && _stack.Count > 0;
            result = _showWorkInFront;
        }
        Notify();
        return result;
    }

    /// <summary>Offline: kul timer chalta rahega, rukne ka
    /// waqfa wajah ke saath note; wapas online ho to kaam
    /// wahin se jaari.
    /// v0.14.0 STOP is se alag hai (asal PC jaanch): STOP par
    /// patti visible rehti hai saaf "STOP hai" halat ke saath
    /// (kaam ho ya na ho), timerRunning paused (kul timer,
    /// gintee, ruka waqt sab wahin rukay), STOP ka waqt kul
    /// timer mein nahi ginta, alag note hota hai. Dobara ON
    /// par timer wahin se jaari jahan ruka tha.</summary>
    public void SetExternal(bool stopped, bool offline,
        string? reason = null)
    {
        lock (_lock)
        {
            var now = Now();
            var wasStopped = _stopped;
            var wasBlocked = _stopped || _offline;
            _stopped = stopped;
            _offline = offline;
            _externalReason = Clean(reason);
            var blocked = stopped || offline;
            if (_stack.Count == 0) return;
            var top = _stack[^1];

            if (stopped && !wasStopped)
            {
                // STOP shuru: har session freeze, asal-kaam
                // time band, ruka waqfa STOP wajah se note.
                foreach (var session in _stack)
                {
                    FreezeActive(session, now);
                    session.StopStartedAt ??= now;
                }
                // Offline wala ruka pehle band karke note karo,
                // phir STOP wala alag — wajahen mix na hon.
                if (top.PauseKind == "external" &&
                    top.PauseStartedAt is not null)
                    EndPause(top, now);
                StartPause(top, now, "STOP hai", "external");
                return;
            }
            if (!stopped && wasStopped)
            {
                // STOP khatam: STOP waqt alag jama, baqi sab
                // timestamps utna aage taake timer/gintee/
                // ruka waqt wahin se jaari ho jahan ruka tha,
                // achanak jump na aye.
                foreach (var session in _stack)
                {
                    if (session.StopStartedAt is not { } stopAt)
                        continue;
                    var stopFor = now > stopAt
                        ? now - stopAt : TimeSpan.Zero;
                    if (session == top &&
                        session.PauseKind == "external" &&
                        session.PauseStartedAt is { } pauseAt &&
                        pauseAt >= stopAt)
                    {
                        // STOP wala ruka waqfa report ke liye
                        // note, magar ruka waqt mein nahi gina
                        // (timer paused tha, kul mein bhi nahi).
                        if (stopFor > TimeSpan.Zero)
                            session.PauseEvents.Add(
                                new WorkPauseEvent(
                                    "STOP hai (timer paused tha)",
                                    stopAt.ToString("o"),
                                    stopAt > session.StartedAt
                                        ? stopAt - session.StartedAt -
                                          session.StopAccumulated
                                        : TimeSpan.Zero,
                                    stopFor, Finished: true));
                        session.PauseStartedAt = null;
                        session.PauseKind = "";
                        session.PauseReasonOpen = "";
                        session.StepPauseStartedAt = null;
                    }
                    else if (session.PauseStartedAt is not null)
                    {
                        // STOP se pehle ka ruka (explicit/
                        // between/offline) wahin se jaari.
                        session.PauseStartedAt =
                            session.PauseStartedAt.Value + stopFor;
                        if (session.StepPauseStartedAt is { } sp)
                            session.StepPauseStartedAt = sp + stopFor;
                    }
                    session.StepStartedAt += stopFor;
                    session.LastProgressAt += stopFor;
                    if (session.BetweenSince is { } between)
                        session.BetweenSince = between + stopFor;
                    session.StopAccumulated += stopFor;
                    session.StopStartedAt = null;
                }
                if (offline)
                {
                    // STOP khatam magar offline jaari: kul
                    // timer phir chale, ruka wajah offline.
                    StartPause(top, now, "offline hai",
                        "external");
                    return;
                }
                if (!top.CompletedWork && !top.Paused)
                {
                    top.LastProgressAt = now;
                    MaybeStart(top, now);
                }
                return;
            }
            if (stopped) return; // STOP jaari, sab frozen

            if (blocked && !wasBlocked)
                StartPause(top, now, "offline hai", "external");
            else if (!blocked && wasBlocked &&
                     !top.CompletedWork)
            {
                // Sirf bahar wala ruka khatam; pehle se explicit
                // ruka ho to woh barqarar rahega.
                if (top.PauseKind == "external")
                    EndPause(top, now);
                if (!top.Paused)
                {
                    top.LastProgressAt = now;
                    MaybeStart(top, now);
                }
            }
        }
    }

    public WorkStatusSnapshot Snapshot()
    {
        lock (_lock)
        {
            var now = Now();
            // Commands ke darmiyan khamoshi hadd paar ho to
            // task band + report (patti 500ms poll se yahi
            // khud ho jayega, agli command ka intezar nahi).
            ExpireBetweenLocked(now);
            var session = _stack.Count > 0
                ? _stack[^1] : _lastFinished;

            // Progress na ho to khamoshi nahi: hadd ke baad
            // ruka hua + wajah; kul timer phir bhi chalta
            // rahega, rukne ka waqfa hadd se note hoga.
            // Commands ke darmiyan wali halat is se alag hai:
            // woh "agla step" hai, ruka hua nahi lagega.
            // Akeli lambi command progress bhejti hi nahi
            // (ExpectProgress false) — usay khamoshi par
            // jhoota "ruka hua" kabhi nahi kahenge, woh asal
            // mein chal rahi hai; rukna sirf explicit/STOP/
            // offline/fail par lagega.
            if (session is not null && _stack.Count > 0 &&
                session.ExpectProgress &&
                !session.Paused && !session.CompletedWork &&
                !session.BetweenCommands &&
                !_stopped && !_offline &&
                now - session.LastProgressAt >= _noProgressAfter)
            {
                var pauseAt = session.LastProgressAt +
                    _noProgressAfter;
                var pauseReason =
                    $"{(int)_noProgressAfter.TotalSeconds} second " +
                    "se naya progress nahi — jawab ka intezar hai";
                StartPause(session, pauseAt, pauseReason,
                    "no-progress");
                session.Paused = true;
                session.Reason = pauseReason;
            }

            WorkPillState state;
            string label, color, reason = "";
            if (_stopped)
            {
                state = WorkPillState.Stopped;
                label = "STOP hai";
                color = "laal";
                reason = _externalReason.Length > 0
                    ? _externalReason
                    : "Dobara ON sirf PC par app se hoga";
            }
            else if (_offline)
            {
                state = WorkPillState.Offline;
                label = "Offline hai";
                color = "laal";
                reason = _externalReason.Length > 0
                    ? _externalReason
                    : "rabta wapas aate hi kaam wahin se jaari hoga";
            }
            else if (session is null)
            {
                state = WorkPillState.Ready;
                label = "Tayyar hai";
                color = "hara";
            }
            else if (_stack.Count > 0 && !session.Paused)
            {
                state = WorkPillState.Working;
                // Commands ke darmiyan: task jaari hai, sirf
                // agla step tayyar ho raha hai.
                label = session.BetweenCommands
                    ? "Kaam jaari hai"
                    : "Kaam kar raha hai";
                color = "hara";
            }
            else if (session.CompletedWork)
            {
                state = WorkPillState.Completed;
                label = "Mukammal ho gaya";
                color = "hara";
            }
            else
            {
                state = WorkPillState.Paused;
                label = "Ruka hua hai";
                color = "peela";
                reason = session.Reason.Length > 0
                    ? session.Reason : "wajah maloom nahi";
            }

            var elapsed = session is null
                ? TimeSpan.Zero : ElapsedOf(session, now);
            var active = session is null
                ? TimeSpan.Zero : ActiveOf(session, now);
            var pausedElapsed = session is null
                ? TimeSpan.Zero : PausedOf(session, now);
            var pauseEvents = session is null
                ? new List<WorkPauseEvent>()
                : PauseEventsOf(session, now);
            var timings = session is null
                ? new List<WorkStepTiming>()
                : TimingsOf(session, now);
            var stoppedElapsed = session is null
                ? TimeSpan.Zero
                : session.StopAccumulated +
                  (session.StopStartedAt is { } stopAt &&
                   now > stopAt ? now - stopAt : TimeSpan.Zero);
            var progress = session?.Total is > 0
                ? $"{session.Completed ?? 0}/{session.Total}"
                : "";
            return new WorkStatusSnapshot(
                state, label, color,
                session?.WorkName ?? "",
                session?.StepName ?? "",
                elapsed, FormatDuration(elapsed),
                session?.Completed, session?.Total,
                progress, reason,
                // Kul timer rukay/offline par chalta hai;
                // v0.14.0 STOP par paused, mukammal/ruka-fail
                // ke baad band.
                _stack.Count > 0 && !_stopped,
                timings, active, pausedElapsed, pauseEvents,
                // Patti kaam start honay par: poora task
                // (commands ke darmiyan samet) ho to dikhe,
                // mukammal/ruka report kuch dair dikha kar
                // chhup jaye. v0.14.0: STOP par hamesha
                // visible saaf STOP halat ke saath (kaam ho
                // ya na ho); kaam baghair offline par chhupi.
                PillVisible: _stopped || _stack.Count > 0 ||
                    ((session?.ReportShownAt ??
                      session?.FinishedAt) is { } shown &&
                     now - shown < FinishedPillGrace),
                // Button poore task par: command chal rahi ho,
                // commands ke darmiyan ho, ruka/STOP/offline
                // ho — sab mein. Sirf asal mukammal/ruka
                // report grace mein button nahi.
                ViewWorkButtonVisible: _stack.Count > 0,
                ShowWorkInFront: _stack.Count > 0 &&
                    _showWorkInFront,
                BetweenCommands: _stack.Count > 0 &&
                    session is { BetweenCommands: true },
                SubStepName: _stack.Count > 0
                    ? session?.SubStepName ?? "" : "",
                StoppedElapsed: stoppedElapsed);
        }
    }

    /// <summary>minute:second (ghanta ho to ghanta:minute:second).</summary>
    public static string FormatDuration(TimeSpan value)
    {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        var totalSeconds = (long)Math.Floor(value.TotalSeconds);
        var seconds = totalSeconds % 60;
        var minutes = totalSeconds / 60 % 60;
        var hours = totalSeconds / 3600;
        return hours > 0
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{minutes}:{seconds:00}";
    }

    private Session? Find(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
            return _stack.LastOrDefault(s =>
                s.Id == id || s.CurrentCommandId == id ||
                s.CommandIds.Contains(id));
        return _stack.Count > 0 ? _stack[^1] : null;
    }

    private static int? ClampCount(int? completed, int? total)
    {
        if (completed is null) return null;
        var value = Math.Max(0, completed.Value);
        return total is > 0 ? Math.Min(value, total.Value) : value;
    }

    private void MaybeStart(Session session, DateTimeOffset now)
    {
        // Commands ke darmiyan (Paused false) asal kaam
        // time chalta rahega — ruka waqt nahi barhega.
        if (_stopped || _offline || session.Paused ||
            session.CompletedWork ||
            _stack.Count == 0 || _stack[^1] != session)
            return;
        session.ActiveSince ??= now;
    }

    private static void FreezeActive(Session session,
        DateTimeOffset now)
    {
        if (session.ActiveSince is { } since)
        {
            if (now > since)
                session.ActiveAccumulated += now - since;
            session.ActiveSince = null;
        }
    }

    /// <summary>Rukne ka waqfa shuru: kab + wajah note, asal
    /// kaam time rukta hai, kul timer chalta rehta hai.</summary>
    private static void StartPause(Session session,
        DateTimeOffset now, string reason, string kind)
    {
        FreezeActive(session, now);
        if (session.PauseStartedAt is not null)
        {
            // Pehle se ruka hai: explicit wajah bahar wali par
            // jeetay taake online honay par khud na chal pare.
            if (kind == "explicit" ||
                (kind == "external" &&
                 session.PauseKind == "external"))
            {
                // Explicit wajah jeetay; offline se STOP ho
                // jaye to wajah STOP saaf dikhe.
                if (kind == "explicit" ||
                    session.PauseKind != "explicit")
                    session.PauseKind = kind;
                session.PauseReasonOpen = reason;
            }
            return;
        }
        session.PauseStartedAt = now;
        session.PauseKind = kind;
        session.PauseReasonOpen = reason;
        session.StepPauseStartedAt ??= now;
    }

    private static void EndPause(Session session,
        DateTimeOffset now)
    {
        if (session.PauseStartedAt is not { } since) return;
        var duration = now > since ? now - since : TimeSpan.Zero;
        session.PausedAccumulated += duration;
        if (session.StepPauseStartedAt is { } stepSince)
        {
            if (now > stepSince)
                session.StepPausedAccumulated += now - stepSince;
            session.StepPauseStartedAt = null;
        }
        // Zero waqfa report mein nahi (masalan trailing
        // intezar band karte waqt).
        if (duration > TimeSpan.Zero)
            session.PauseEvents.Add(new WorkPauseEvent(
                session.PauseReasonOpen,
                since.ToString("o"),
                since > session.StartedAt
                    ? since - session.StartedAt -
                      session.StopAccumulated
                    : TimeSpan.Zero,
                duration, Finished: true));
        session.PauseStartedAt = null;
        session.PauseKind = "";
        session.PauseReasonOpen = "";
    }

    private void RestartTop(DateTimeOffset now)
    {
        if (_stack.Count == 0) return;
        var top = _stack[^1];
        top.LastProgressAt = now;
        MaybeStart(top, now);
    }

    /// <summary>Kul time: start se mukammal/ab tak, ruka
    /// waqt samet. Rukay/offline par freeze nahi hota;
    /// v0.14.0 sirf STOP par paused (STOP waqt kul mein
    /// nahi ginta).</summary>
    private static DateTimeOffset EffectiveNow(
        Session session, DateTimeOffset now) =>
        session.StopStartedAt is { } stopAt && stopAt < now
            ? stopAt : now;

    private static TimeSpan ElapsedOf(Session session,
        DateTimeOffset now)
    {
        var end = session.FinishedAt ??
            EffectiveNow(session, now);
        var elapsed = end > session.StartedAt
            ? end - session.StartedAt : TimeSpan.Zero;
        elapsed -= session.StopAccumulated;
        return elapsed > TimeSpan.Zero
            ? elapsed : TimeSpan.Zero;
    }

    private static TimeSpan ActiveOf(Session session,
        DateTimeOffset now) =>
        session.ActiveAccumulated +
        (session.ActiveSince is { } since && now > since
            ? now - since : TimeSpan.Zero);

    private static TimeSpan PausedOf(Session session,
        DateTimeOffset now)
    {
        var effective = EffectiveNow(session, now);
        return session.PausedAccumulated +
            (session.PauseStartedAt is { } since &&
             effective > since
                ? effective - since : TimeSpan.Zero);
    }

    private static List<WorkPauseEvent> PauseEventsOf(
        Session session, DateTimeOffset now)
    {
        var list = session.PauseEvents.ToList();
        var effective = EffectiveNow(session, now);
        if (session.PauseStartedAt is { } since)
            list.Add(new WorkPauseEvent(
                session.PauseReasonOpen, since.ToString("o"),
                since > session.StartedAt
                    ? since - session.StartedAt -
                      session.StopAccumulated
                    : TimeSpan.Zero,
                effective > since
                    ? effective - since : TimeSpan.Zero,
                Finished: false));
        return list;
    }

    private static TimeSpan StepPausedOf(Session session,
        DateTimeOffset now)
    {
        var effective = EffectiveNow(session, now);
        return session.StepPausedAccumulated +
            (session.StepPauseStartedAt is { } since &&
             effective > since
                ? effective - since : TimeSpan.Zero);
    }

    private static void CloseStep(Session session,
        DateTimeOffset now, bool finished)
    {
        if (!session.StepOpen ||
            session.StepName.Length == 0) return;
        session.StepOpen = false;
        var effective = EffectiveNow(session, now);
        var duration = effective > session.StepStartedAt
            ? effective - session.StepStartedAt : TimeSpan.Zero;
        if (session.Timings.Count > 0 &&
            session.Timings[^1].Step == session.StepName &&
            duration == TimeSpan.Zero)
            return;
        session.Timings.Add(new WorkStepTiming(
            session.StepName, duration, finished,
            StepPausedOf(session, now)));
    }

    private static List<WorkStepTiming> TimingsOf(
        Session session, DateTimeOffset now)
    {
        var list = session.Timings.ToList();
        if (session.FinishedAt is null && session.StepOpen &&
            session.StepName.Length > 0 &&
            (list.Count == 0 ||
             list[^1].Step != session.StepName))
        {
            var effective = EffectiveNow(session, now);
            var duration = effective > session.StepStartedAt
                ? effective - session.StepStartedAt
                : TimeSpan.Zero;
            list.Add(new WorkStepTiming(
                session.StepName, duration, Finished: false,
                StepPausedOf(session, now)));
        }
        return list;
    }
}
