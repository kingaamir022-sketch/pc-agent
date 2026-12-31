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
    bool BetweenCommands = false)
{
    public string ViewWorkButtonText => ShowWorkInFront
        ? WorkStatusTracker.BackgroundButtonText
        : WorkStatusTracker.ShowInFrontButtonText;
    public string ActiveText =>
        WorkStatusTracker.FormatDuration(ActiveElapsed);
    public string PausedText =>
        WorkStatusTracker.FormatDuration(PausedElapsed);
    /// <summary>Mukammal/ruka report: kul time, asal kaam
    /// time, ruka time + wajah — sab saaf.</summary>
    public string TimeReport =>
        $"Kul time {ElapsedText}, asal kaam {ActiveText}, " +
        $"ruka {PausedText}" +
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
            if (StepName.Length > 0 &&
                !string.Equals(StepName, WorkName,
                    StringComparison.OrdinalIgnoreCase))
                parts.Add(StepName);
            if (ProgressText.Length > 0) parts.Add(ProgressText);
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
            else if (PausedElapsed > TimeSpan.Zero)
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
        reason = Reason,
        timerRunning = TimerRunning,
        activeSeconds = Math.Round(
            ActiveElapsed.TotalSeconds, 1),
        activeText = ActiveText,
        pausedSeconds = Math.Round(
            PausedElapsed.TotalSeconds, 1),
        pausedText = PausedText,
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
        public string WorkName = "";
        public string StepName = "";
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
    /// Wapas session id milta hai.</summary>
    public string Begin(string workName, string? stepName = null,
        int? completed = null, int? total = null, string? id = null,
        string? groupKey = null, bool workNameExplicit = false,
        bool progressExplicit = false)
    {
        lock (_lock)
        {
            var now = Now();
            ExpireBetweenLocked(now);
            var cleanName = Clean(workName) is { Length: > 0 } w
                ? w : "Kaam";
            var cleanGroup = Clean(groupKey, 200);
            var top = _stack.Count > 0 ? _stack[^1] : null;
            if (top is { BetweenCommands: true })
            {
                var sameTask = cleanGroup.Length == 0 ||
                    top.GroupKey.Length == 0 ||
                    string.Equals(cleanGroup, top.GroupKey,
                        StringComparison.OrdinalIgnoreCase);
                if (sameTask)
                    return ContinueTaskLocked(top, now,
                        cleanName, stepName, completed, total,
                        id, cleanGroup, workNameExplicit,
                        progressExplicit);
                // Wazeh doosra task: purana wahin band (report
                // purani jagah mehfooz), naya timer 0 se.
                FinalizeBetweenLocked(top, now);
            }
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
                WorkName = cleanName,
                StepName = Clean(stepName),
                Completed = ClampCount(completed, total),
                Total = total is > 0 ? total : null,
                StartedAt = now,
                StepStartedAt = now,
                LastProgressAt = now,
            };
            if (session.StepName.Length == 0)
                session.StepName = session.WorkName;
            _stack.Add(session);
            MaybeStart(session, now);
            return session.Id;
        }
    }

    /// <summary>Commands ke darmiyan se agli command: wahi
    /// session, wahi timer. Darmiyan ka waqt ruka waqfa
    /// (wajah ke saath) note hota hai, kul timer kabhi
    /// ruka hi nahi tha.</summary>
    private string ContinueTaskLocked(Session session,
        DateTimeOffset now, string cleanName, string? stepName,
        int? completed, int? total, string? id,
        string cleanGroup, bool workNameExplicit,
        bool progressExplicit)
    {
        EndPause(session, now);
        session.BetweenCommands = false;
        session.BetweenSince = null;
        session.Paused = false;
        session.Reason = "";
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
        // Darmiyan wala "agla step" step band, naya step shuru.
        CloseStep(session, now, finished: true);
        var step = Clean(stepName);
        session.StepName = step.Length > 0 ? step : cleanName;
        session.StepStartedAt = now;
        session.StepPausedAccumulated = TimeSpan.Zero;
        session.StepPauseStartedAt = null;
        session.LastProgressAt = now;
        MaybeStart(session, now);
        return session.Id;
    }

    /// <summary>Abhi konsa step hai + gintee. Step badle to
    /// purane step ka time note ho jata hai (speed ke liye).</summary>
    public void UpdateStep(string? id, string stepName,
        int? completed = null, int? total = null)
    {
        lock (_lock)
        {
            var session = Find(id);
            if (session is null || session.CompletedWork) return;
            var now = Now();
            var clean = Clean(stepName);
            if (clean.Length > 0 &&
                !string.Equals(clean, session.StepName,
                    StringComparison.Ordinal))
            {
                CloseStep(session, now, finished: true);
                session.StepName = clean;
                session.StepStartedAt = now;
                session.StepPausedAccumulated = TimeSpan.Zero;
                session.StepPauseStartedAt =
                    session.PauseStartedAt is null ? null : now;
            }
            if (total is > 0) session.Total = total;
            if (completed is not null)
                session.Completed = ClampCount(completed,
                    session.Total);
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
    }

    public void Resume(string? id, string? stepName = null)
    {
        lock (_lock)
        {
            var session = Find(id);
            if (session is null || session.CompletedWork) return;
            var now = Now();
            EndPause(session, now);
            session.BetweenCommands = false;
            session.BetweenSince = null;
            session.Paused = false;
            session.Reason = "";
            session.LastProgressAt = now;
            if (Clean(stepName) is { Length: > 0 } clean &&
                clean != session.StepName)
            {
                CloseStep(session, now, finished: true);
                session.StepName = clean;
                session.StepStartedAt = now;
                session.StepPausedAccumulated = TimeSpan.Zero;
                session.StepPauseStartedAt = null;
            }
            MaybeStart(session, now);
        }
    }

    /// <summary>Kaam mukammal: kul time (start se ab tak,
    /// ruka waqt samet) + asal kaam + ruka time/wajah report,
    /// gintee poori, har step ka time note.</summary>
    public void Complete(string? id, int? completed = null,
        int? total = null)
    {
        lock (_lock)
        {
            var session = Find(id);
            if (session is null) return;
            var now = Now();
            if (total is > 0) session.Total = total;
            session.Completed = session.Total is not null
                ? session.Total
                : ClampCount(completed, session.Total)
                    ?? session.Completed;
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
            _stack.Remove(session);
            _lastFinished = session;
            if (_stack.Count == 0) _showWorkInFront = false;
            RestartTop(now);
        }
    }

    /// <summary>Kaam ruk gaya (fail): mukammal nahi lagta,
    /// "Ruka hua hai — wajah" + gintee wahin ki wahin.</summary>
    public void Fail(string? id, string reason,
        int? completed = null, int? total = null)
    {
        lock (_lock)
        {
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
            _stack.Remove(session);
            _lastFinished = session;
            if (_stack.Count == 0) _showWorkInFront = false;
            RestartTop(now);
        }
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
            EnterBetweenLocked(session, now, ok: true, "");
        }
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
            EnterBetweenLocked(session, now, ok: false, clean);
        }
    }

    /// <summary>Task jaan boojh kar roka (task.pause): patti
    /// ruka wajah ke saath, timer + button barqarar, agli
    /// command wahin se jaari karegi.</summary>
    public void PauseCommand(string? id, string reason)
    {
        lock (_lock)
        {
            var session = Find(id);
            if (session is null || session.CompletedWork)
                return;
            var clean = Clean(reason) is { Length: > 0 } r
                ? r : "kaam roka gaya hai";
            EnterBetweenLocked(session, Now(), ok: false,
                clean);
        }
    }

    private void EnterBetweenLocked(Session session,
        DateTimeOffset now, bool ok, string reason)
    {
        // Command ka step band; darmiyan ka waqfa ruka time
        // mein wajah ke saath note hoga, kul timer chalta
        // rahega, asal-kaam time command tak ka hi rahega.
        CloseStep(session, now, finished: ok);
        session.CommandsDone++;
        session.LastCommandOk = ok;
        session.BetweenCommands = true;
        session.BetweenSince = now;
        session.CurrentCommandId = "";
        session.LastProgressAt = now;
        session.StepName = BetweenStepText;
        session.StepStartedAt = now;
        session.StepPausedAccumulated = TimeSpan.Zero;
        session.StepPauseStartedAt = null;
        if (ok)
        {
            session.Paused = false;
            session.Reason = "";
            StartPause(session, now, BetweenReason,
                "between");
        }
        else
        {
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
        if (_stack.Count == 0) return;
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
        // Trailing intezar ruka time mein nahi gina jayega:
        // waqfa aakhri command par hi band.
        EndPause(session, finishedAt);
        FreezeActive(session, finishedAt);
        // "Agla step" wala step report mein nahi ayega.
        if (session.StepName == BetweenStepText)
            session.StepName = session.Timings.Count > 0
                ? session.Timings[^1].Step
                : session.WorkName;
        if (session.LastCommandOk)
        {
            session.Completed = session.Total is not null
                ? session.Total : session.Completed;
            session.Paused = false;
            session.Reason = "";
            session.CompletedWork = true;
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
        lock (_lock)
        {
            if (_stack.Count == 0)
            {
                _showWorkInFront = false;
                return false;
            }
            _showWorkInFront = !_showWorkInFront;
            return _showWorkInFront;
        }
    }

    public bool SetShowWorkInFront(bool showInFront)
    {
        lock (_lock)
        {
            _showWorkInFront = showInFront && _stack.Count > 0;
            return _showWorkInFront;
        }
    }

    /// <summary>STOP / offline: kul timer chalta rahega,
    /// rukne ka waqfa wajah ke saath note; wapas online/ON
    /// ho to kaam wahin se jaari.</summary>
    public void SetExternal(bool stopped, bool offline,
        string? reason = null)
    {
        lock (_lock)
        {
            var now = Now();
            var wasBlocked = _stopped || _offline;
            _stopped = stopped;
            _offline = offline;
            _externalReason = Clean(reason);
            var blocked = stopped || offline;
            if (_stack.Count == 0) return;
            var top = _stack[^1];
            if (blocked && !wasBlocked)
                StartPause(top, now,
                    stopped ? "STOP hai" : "offline hai",
                    "external");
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
            if (session is not null && _stack.Count > 0 &&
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
                // Kul timer rukay/offline/STOP par bhi chalta
                // hai; sirf mukammal/ruka-fail ke baad band.
                _stack.Count > 0,
                timings, active, pausedElapsed, pauseEvents,
                // Patti sirf kaam start honay par: poora task
                // (commands ke darmiyan samet) ho to dikhe,
                // mukammal/ruka report kuch dair dikha kar
                // chhup jaye. Kaam na ho to STOP/offline par
                // bhi chhupi rahe.
                PillVisible: _stack.Count > 0 ||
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
                    session is { BetweenCommands: true });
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
                s.Id == id || s.CurrentCommandId == id);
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
        if (_stopped || _offline || session.Paused ||
            session.CompletedWork || session.BetweenCommands ||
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
            if (kind == "explicit")
            {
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
                    ? since - session.StartedAt : TimeSpan.Zero,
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
    /// waqt samet. Kabhi freeze nahi hota darmiyan mein.</summary>
    private static TimeSpan ElapsedOf(Session session,
        DateTimeOffset now)
    {
        var end = session.FinishedAt ?? now;
        return end > session.StartedAt
            ? end - session.StartedAt : TimeSpan.Zero;
    }

    private static TimeSpan ActiveOf(Session session,
        DateTimeOffset now) =>
        session.ActiveAccumulated +
        (session.ActiveSince is { } since && now > since
            ? now - since : TimeSpan.Zero);

    private static TimeSpan PausedOf(Session session,
        DateTimeOffset now) =>
        session.PausedAccumulated +
        (session.PauseStartedAt is { } since && now > since
            ? now - since : TimeSpan.Zero);

    private static List<WorkPauseEvent> PauseEventsOf(
        Session session, DateTimeOffset now)
    {
        var list = session.PauseEvents.ToList();
        if (session.PauseStartedAt is { } since)
            list.Add(new WorkPauseEvent(
                session.PauseReasonOpen, since.ToString("o"),
                since > session.StartedAt
                    ? since - session.StartedAt : TimeSpan.Zero,
                now > since ? now - since : TimeSpan.Zero,
                Finished: false));
        return list;
    }

    private static TimeSpan StepPausedOf(Session session,
        DateTimeOffset now) =>
        session.StepPausedAccumulated +
        (session.StepPauseStartedAt is { } since && now > since
            ? now - since : TimeSpan.Zero);

    private static void CloseStep(Session session,
        DateTimeOffset now, bool finished)
    {
        if (session.StepName.Length == 0) return;
        var duration = now > session.StepStartedAt
            ? now - session.StepStartedAt : TimeSpan.Zero;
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
        if (session.FinishedAt is null &&
            session.StepName.Length > 0 &&
            (list.Count == 0 ||
             list[^1].Step != session.StepName))
        {
            var duration = now > session.StepStartedAt
                ? now - session.StepStartedAt : TimeSpan.Zero;
            list.Add(new WorkStepTiming(
                session.StepName, duration, Finished: false,
                StepPausedOf(session, now)));
        }
        return list;
    }
}
