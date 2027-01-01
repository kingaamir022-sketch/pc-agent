namespace PcAgent.Core;

/// <summary>
/// Relay reconnect policy.
///
/// v0.11.1 asal jad (PC saboot 2026-12-31): relay.offline ki
/// 4719 lines, har kuch second "1.5 second koi jawab nahi" —
/// heartbeat khud zinda socket kaat deta tha. Network ping
/// 26-85ms, WiFi 93%, CPU/RAM halke, ek hi process, magar
/// status roundtrip 2.67s: SilenceAbortMs=1500 internet +
/// Cloudflare Durable Object ke liye bohat sakht tha. Pong
/// dair se aya, socket kata, reconnect loop, bar bar offline
/// (online flip 5-15s).
///
/// Nayi policy — MAKE-BEFORE-BREAK:
/// - Ping har 500ms, har ping ke saath seq; pong par RTT naapo
///   (last/avg/max, log/status mein kabhi kabhi).
/// - 2s khamoshi (inbound) = DEGRADED, abort NAHI: urgent probe
///   ping bhejo aur replacement connection parallel shuru karo,
///   purana socket zinda rakho.
/// - Replacement auth_ok ho jaye to purana abort/swap; purana
///   pong pehle aa jaye to replacement band, purana jaari.
/// - Sirf 6s musalsal khamoshi AUR replacement fail ho to
///   offline declare/abort. Ek waqt mein ek hi replacement.
/// - Duplicate command nahi: command_ack + Dispatcher ka
///   in-flight/cached result barqarar (dono socket par wahi
///   command aye to kaam ek dafa, result wahi).
///
/// Sach hisaab (jhoota 5s dawa khatam):
/// - Zinda magar sust rabta: degraded pehchan zyada se zyada
///   ProbeAfterMs + ek ping tick = 2500ms, replacement connect
///   hadd 1500 + auth hadd 1000, yani swap zyada se zyada
///   WorstCaseSwapMs = 5000ms mein. Is doran purana socket
///   relay par maujood hai aur relay socketStaleMs (10s) is se
///   bara hai, is liye controller ko online dikhna barqarar
///   rehta hai — offline flip nahi hota.
/// - Asal network band: agent 6s khamoshi (+ ek tick) par
///   offline declare karta hai (WorstCaseOfflineDeclareMs =
///   6500ms), relay 10s stale par offline dikhata hai. Yah
///   honest hai: band network par 5s mein online ka dawa
///   jhoot tha, wahi jhoot flap ki jad bana.
/// - Bari send/unacked result ki ack-grace barqarar: woh
///   khamoshi mara rabta nahi, probe/replacement bhi nahi.
/// </summary>
public static class RelayReconnect
{
    public const int FirstBackoffMs = 100;
    public const int MaxBackoffMs = 250;
    public const int ReplacedWaitMs = 250;
    public const int PingIntervalMs = 500;
    /// <summary>Itni inbound khamoshi par degraded + urgent probe
    /// + parallel replacement shuru. Abort bilkul nahi.</summary>
    public const int ProbeAfterMs = 2_000;
    /// <summary>Sirf itni musalsal khamoshi AUR replacement fail
    /// honay par offline declare/abort (v0.11.0 mein 1500 tha —
    /// wahi flap ki jad tha).</summary>
    public const int SilenceAbortMs = 6_000;
    public const int ConnectTimeoutMs = 1_500;
    public const int AuthTimeoutMs = 1_000;
    public const int SupervisorRestartMs = 100;
    public const int HealthyResetSeconds = 15;
    /// <summary>Degraded/probe ki halki log line is se zyada
    /// bar bar nahi (log spam band).</summary>
    public const int DegradedLogThrottleMs = 30_000;
    /// <summary>RTT stats (last/avg/max) log mein itne waqfay se.</summary>
    public const int RttLogIntervalMs = 60_000;
    /// <summary>Supervisor restart ki log line bhi throttled:
    /// loop bar bar mare to har flap par security record nahi.</summary>
    public const int SupervisorLogThrottleMs = 30_000;

    /// <summary>
    /// Sust magar zinda rabte par sab se bura swap waqt:
    /// degraded pehchan (2000 + tick 500) + replacement connect
    /// hadd 1500 + auth hadd 1000 = 5000ms. Controller ko is
    /// doran online dikhta rehta hai (purana socket relay par,
    /// relay stale hadd 10s).
    /// </summary>
    public static int WorstCaseSwapMs =>
        ProbeAfterMs + PingIntervalMs
        + ConnectTimeoutMs + AuthTimeoutMs;

    /// <summary>
    /// Asal band network par offline declare honay ka sab se
    /// bura waqt: 6s khamoshi + ek ping tick = 6500ms. Is se
    /// pehle offline kehna jhoot hoga jab tak replacement
    /// koshish jaari hai.
    /// </summary>
    public static int WorstCaseOfflineDeclareMs =>
        SilenceAbortMs + PingIntervalMs;

    /// <summary>
    /// Purana naam, sach matlab: controller ko online dikhna
    /// replacement se barqarar rehta hai, is liye "online tak"
    /// ka worst case swap wala hai (5000ms), abort wala nahi.
    /// </summary>
    public static int WorstCaseOnlineMs => WorstCaseSwapMs;

    /// <summary>
    /// Virtual-clock simulation: rabta toota, kuch koshishein
    /// nakam (connect hadd tak atak kar), phir kamyab koshish
    /// (connectMs + authMs). halfOpen = sust rabta jahan
    /// replacement parallel banta hai: pehchan ProbeAfterMs +
    /// tick, phir replacement connect/auth — purana socket is
    /// doran zinda, controller online hi dekhta hai.
    /// </summary>
    public static int SimulateOnlineMs(
        int failedAttempts, int connectMs, int authMs,
        bool halfOpen = false)
    {
        int t = halfOpen
            ? ProbeAfterMs + PingIntervalMs
            : 0;
        if (halfOpen && failedAttempts == 0)
        {
            // Replacement pehli koshish mein auth ho gaya: swap,
            // koi backoff/offline darmiyan mein nahi aya.
            t += Math.Min(connectMs, ConnectTimeoutMs);
            t += Math.Min(authMs, AuthTimeoutMs);
            return t;
        }
        int backoff = FirstBackoffMs;
        for (int i = 0; i < failedAttempts; i++)
        {
            t += WaitMs(backoff, null);
            t += ConnectTimeoutMs;
            backoff = NextBackoffMs(backoff, healthy: false);
        }
        t += WaitMs(backoff, null);
        t += Math.Min(connectMs, ConnectTimeoutMs);
        t += Math.Min(authMs, AuthTimeoutMs);
        return t;
    }

    /// <summary>
    /// Auth reject / token ghayb par lamba backoff: yah halat
    /// khud theek nahi hoti (pairing dobara lazmi hai), is liye
    /// 100-250ms par bar bar connect/auth karna relay par spam
    /// aur rate-limit (auth 180/min) ka khatra tha. 30 second
    /// ruk kar koshish; pairing code likhne par Start() foran
    /// dobara chalata hai, intezar nahi karna padta.
    /// </summary>
    public const int AuthRejectBackoffMs = 30_000;

    /// <summary>Relay error code auth reject hai? unknown_device /
    /// bad_device_token = token relay par qabool nahi; claim ke
    /// code walay reject bhi bar bar koshish se theek nahi hote.</summary>
    public static bool IsAuthRejectCode(string? code) =>
        code is "unknown_device" or "bad_device_token" or
            "invalid_code" or "pairing_burned" or
            "pairing_already_used" or "pairing_expired" or
            "auth_required";

    /// <summary>
    /// Benign relay error: socket zinda hai, offline kehna jhoot
    /// hoga. unknown_message_type (purana relay command_ack na
    /// samjhe) aur already_authenticated (rabta pehle se auth
    /// hai) par status online hi rahega, security record bhi
    /// nahi banega.
    /// </summary>
    public static bool IsBenignRelayError(string? code) =>
        code is "unknown_message_type" or "already_authenticated";

    /// <summary>Agli koshish se pehle kitna rukna hai.</summary>
    public static int WaitMs(int backoffMs, int? closeCode) =>
        WaitMs(backoffMs, closeCode, authRejectedOrTokenMissing: false);

    public static int WaitMs(int backoffMs, int? closeCode,
        bool authRejectedOrTokenMissing) =>
        authRejectedOrTokenMissing
            ? AuthRejectBackoffMs
            : closeCode == 4000
                ? ReplacedWaitMs
                : Math.Clamp(backoffMs, FirstBackoffMs, MaxBackoffMs);

    /// <summary>Backoff barhao; sehatmand (auth + dair chala) rabta
    /// toota ho to pehle wali tez koshish par wapas.</summary>
    public static int NextBackoffMs(int backoffMs, bool healthy) =>
        healthy
            ? FirstBackoffMs
            : Math.Min(MaxBackoffMs,
                Math.Max(FirstBackoffMs, backoffMs) * 2);

    /// <summary>
    /// Bari result ack-grace: ping usi socket par result ke
    /// peeche queue hota hai, relay pong tab tak nahi bhej
    /// sakta jab tak poori bari message process na kar le.
    /// Size ke hisaab se grace; grace khatam + khamoshi ho to
    /// phir probe/abort policy chalegi.
    /// </summary>
    public static int AckGraceMs(long unackedBytes) =>
        unackedBytes <= 0 ? 0
        : (int)Math.Min(30_000,
            2_000 + unackedBytes / 1024 * 20);

    private static bool SilenceExcused(
        DateTimeOffset now, bool sendInProgress,
        long unackedBytes, DateTimeOffset? unackedSince) =>
        sendInProgress ||
        (unackedBytes > 0 && unackedSince is not null &&
         now - unackedSince.Value <
             TimeSpan.FromMilliseconds(AckGraceMs(unackedBytes)));

    /// <summary>
    /// Degraded/probe kab: ProbeAfterMs (2s) inbound khamoshi,
    /// magar bari send/ack-grace wali khamoshi par nahi. Is par
    /// urgent probe ping + parallel replacement shuru hota hai,
    /// purana socket kata NAHI jata.
    /// </summary>
    public static bool ShouldProbeForSilence(
        DateTimeOffset now, DateTimeOffset lastInbound,
        bool sendInProgress, long unackedBytes,
        DateTimeOffset? unackedSince) =>
        !SilenceExcused(now, sendInProgress, unackedBytes,
            unackedSince) &&
        now - lastInbound >
            TimeSpan.FromMilliseconds(ProbeAfterMs);

    /// <summary>
    /// Offline declare/abort kab: sirf SilenceAbortMs (6s)
    /// musalsal inbound khamoshi AUR replacement bhi fail/
    /// maujood na ho. Replacement abhi koshish mein ho to
    /// purana socket zinda rakho — swap ho sakta hai.
    /// </summary>
    public static bool ShouldAbortForSilence(
        DateTimeOffset now, DateTimeOffset lastInbound,
        DateTimeOffset lastOutboundProgress, bool sendInProgress) =>
        ShouldAbortForSilence(now, lastInbound,
            lastOutboundProgress, sendInProgress,
            unackedBytes: 0, unackedSince: null,
            commandExecuting: false, replacementInFlight: false);

    public static bool ShouldAbortForSilence(
        DateTimeOffset now, DateTimeOffset lastInbound,
        DateTimeOffset lastOutboundProgress, bool sendInProgress,
        long unackedBytes, DateTimeOffset? unackedSince,
        bool commandExecuting) =>
        ShouldAbortForSilence(now, lastInbound,
            lastOutboundProgress, sendInProgress,
            unackedBytes, unackedSince, commandExecuting,
            replacementInFlight: false);

    public static bool ShouldAbortForSilence(
        DateTimeOffset now, DateTimeOffset lastInbound,
        DateTimeOffset lastOutboundProgress, bool sendInProgress,
        long unackedBytes, DateTimeOffset? unackedSince,
        bool commandExecuting, bool replacementInFlight)
    {
        // Khamoshi sirf INBOUND se naapi jati hai; ping outbound
        // taza rakhna zinda honay ka saboot nahi (v0.11.0 jad).
        // Command chal raha ho tab bhi policy chalti hai: kaam
        // local jaari rehta hai, result unacked resend hota hai.
        _ = lastOutboundProgress;
        _ = commandExecuting;
        if (replacementInFlight) return false;
        if (SilenceExcused(now, sendInProgress, unackedBytes,
                unackedSince))
            return false;
        return now - lastInbound >
            TimeSpan.FromMilliseconds(SilenceAbortMs);
    }

    /// <summary>
    /// Supervisor: relay loop/task mar jaye (exception ya bina
    /// wajah return) to khud restart — sirf Stop (ct cancel) ya
    /// generation badalna rokta hai. App offline atki na rahe.
    /// </summary>
    public static bool ShouldRestartSupervisor(
        bool cancellationRequested, bool generationCurrent) =>
        !cancellationRequested && generationCurrent;

    /// <summary>Fast lane: sirf parhne walay halke command jo
    /// lambi GUI/screenshot command ke peeche queue mein nahi
    /// rukne chahiyein. Baqi sab serial lane mein tartib se,
    /// duplicate nahi.</summary>
    public static bool IsFastLane(string? commandType) =>
        commandType is "status.ping" or "care.status"
            or "permission.status" or "ui.digest"
            or "ui.find" or "pc.search";

    /// <summary>Offline report line (Roman Urdu): kab toota, kyun,
    /// kitni der mein dobara koshish, kaam mehfooz hai ya nahi.
    /// Sirf asal state transition par likhi jati hai.</summary>
    public static string OfflineReport(
        string reason, int attempt, int waitMs, int unackedResults,
        int queuedCommands)
    {
        var waitText = waitMs < 1000
            ? $"pal bhar ({waitMs}ms)"
            : $"{(int)Math.Ceiling(waitMs / 1000.0)} second";
        var mehfooz = unackedResults > 0 || queuedCommands > 0
            ? $" Kaam mehfooz hai: {unackedResults} result dobara " +
              $"bhejna hai, {queuedCommands} command queue mein hai; " +
              "online hote hi wahi se jaari hoga, mukammal steps " +
              "dobara nahi hongay."
            : " Kaam mehfooz hai; online hote hi wahi se jaari hoga.";
        return $"Relay offline ho gaya ({reason}). " +
            $"Koshish {attempt}: {waitText} mein khud dobara " +
            "juray ga." + mehfooz;
    }

    /// <summary>Online report line: kitni der offline raha, kya
    /// dobara bheja, kaam kahan se jaari hai.</summary>
    public static string OnlineReport(
        TimeSpan offlineFor, int resentResults)
    {
        var der = offlineFor.TotalSeconds < 2
            ? "pal bhar"
            : offlineFor.TotalMinutes < 1
                ? $"{(int)offlineFor.TotalSeconds} second"
                : $"{offlineFor.TotalMinutes:0.#} minute";
        var resend = resentResults > 0
            ? $" {resentResults} ruka hua result dobara bhej diya."
            : "";
        return $"Relay dobara jur gaya ({der} offline raha)." +
            resend +
            " Kaam wahi se jaari hai jahan ruka tha; mukammal " +
            "steps dobara nahi hongay.";
    }

    /// <summary>Degraded (sust rabta) ki halki line: offline
    /// NAHI hai, probe + replacement jaari hai. Throttled log.</summary>
    public static string DegradedReport(
        TimeSpan silence, long? lastRttMs)
    {
        var rtt = lastRttMs is > 0
            ? $" Aakhri pong jawab {lastRttMs}ms mein aya tha."
            : "";
        return $"Relay sust hai: {silence.TotalSeconds:0.#} second " +
            "se jawab nahi aya, magar offline nahi kiya — probe " +
            "ping aur parallel naya rabta jaari hai, purana " +
            "socket zinda hai." + rtt;
    }
}
