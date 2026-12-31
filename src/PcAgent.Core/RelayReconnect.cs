namespace PcAgent.Core;

/// <summary>
/// Relay reconnect policy (v0.9.7, user: Relay offline laal atka,
/// app khud dobara nahi jur raha tha).
///
/// Asal wajahen jo code mein milin:
/// 1. Bari result (screenshot) bhejte waqt send-lock busy hota tha,
///    ping skip ho jata tha, pong nahi ata tha — aur heartbeat
///    20s khamoshi par khud socket kaat deta tha, halanke rabta
///    zinda tha aur data ja raha tha. Reconnect par wahi bari
///    result dobara, phir wahi kaat — offline atka hua lagta tha.
/// 2. Send timeout lock ke intezar samet gina jata tha: bari send
///    ke peeche khara chhota message timeout par poora socket
///    abort kar deta tha.
/// 3. Purani connection ka finally nayi connection ki online halat
///    par offline likh deta tha (generation check nahi tha).
///
/// Policy (user lock, 10s se kam karke 5s): kaam ke darmiyan
/// offline ho to 5 second ke andar khud online (internet theek
/// ho; internet band alag hai). Is liye har hadd chhoti: ping
/// 500ms, khamoshi 1.5s par kaato, backoff 100-250ms, replaced
/// rukna 250ms, connect 1.5s, auth 1s. Sab se bura hisaab
/// 4750ms hai (WorstCaseOnlineMs + simulation test se sabit:
/// aadha-mara pehchan 2000 + rukna 250 + connect 1500 + auth
/// 1000). Khamoshi par
/// socket sirf tab kaato jab na inbound aya ho na outbound
/// progress hui ho; sehatmand rabte par backoff reset.
/// </summary>
public static class RelayReconnect
{
    public const int FirstBackoffMs = 100;
    public const int MaxBackoffMs = 250;
    public const int ReplacedWaitMs = 250;
    public const int PingIntervalMs = 500;
    public const int SilenceAbortMs = 1_500;
    public const int ConnectTimeoutMs = 1_500;
    public const int AuthTimeoutMs = 1_000;
    public const int SupervisorRestartMs = 100;
    public const int HealthyResetSeconds = 15;
    /// <summary>User lock: offline is se zyada nahi (5 second).</summary>
    public const int MaxOfflineMs = 5_000;

    /// <summary>
    /// Sab se bura waqt (ms) tootne se online tak, jab internet
    /// theek ho aur relay jawab de raha ho: aadha-mara rabta
    /// pehchan-na (khamoshi 1500 + ek ping tick 500) + sab se
    /// bara rukna (replaced 250) + connect hadd 1500 + auth
    /// hadd 1000 = 4750ms, 5s lock ke andar.
    /// </summary>
    public static int WorstCaseOnlineMs =>
        SilenceAbortMs + PingIntervalMs
        + ReplacedWaitMs
        + ConnectTimeoutMs + AuthTimeoutMs;

    /// <summary>
    /// Virtual-clock simulation: rabta toota, kuch koshishein
    /// nakam (connect hadd tak atak kar), phir kamyab koshish
    /// (connectMs + authMs). Online honay ka kul waqt ms mein.
    /// Asal policy constants istemal hotay hain, andaza nahi.
    /// </summary>
    public static int SimulateOnlineMs(
        int failedAttempts, int connectMs, int authMs,
        bool halfOpen = false)
    {
        int t = halfOpen
            ? SilenceAbortMs + PingIntervalMs
            : 0;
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

    /// <summary>Agli koshish se pehle kitna rukna hai.</summary>
    public static int WaitMs(int backoffMs, int? closeCode) =>
        closeCode == 4000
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
    /// Heartbeat socket kab kaate: sirf jab inbound bhi purana ho
    /// AUR koi send progress bhi na hui ho. Bari result ja rahi ho
    /// to ping skip hota hai aur pong nahi ata — woh khamoshi
    /// mara rabta nahi hai. Send khud apni size-wali hadd par
    /// timeout hota hai, is liye yahan intezar mehfooz hai.
    /// </summary>
    public static bool ShouldAbortForSilence(
        DateTimeOffset now, DateTimeOffset lastInbound,
        DateTimeOffset lastOutboundProgress, bool sendInProgress) =>
        ShouldAbortForSilence(now, lastInbound,
            lastOutboundProgress, sendInProgress,
            unackedBytes: 0, unackedSince: null,
            commandExecuting: false);

    /// <summary>
    /// v0.10.0 asal jad: bari screenshot/result bhejne ke baad
    /// ping usi socket par result ke PEECHE queue hota hai —
    /// relay pong tab tak nahi bhej sakta jab tak poori bari
    /// message parh/process na kar le. SendAsync local buffer
    /// mein khatam ho jata hai, sendInProgress false, aur 1.5s
    /// khamoshi par heartbeat zinda socket kaat deta tha.
    /// Reconnect par wahi unacked result dobara, phir wahi kaat
    /// — Reports/Excel scroll beech offline, status jawab nahi.
    /// Fix: ack ka intezar karti bari result ko size ke hisaab
    /// se grace do; command chal raha ho (screenshot encode se
    /// CPU busy, pong dair se) to bhi na kaato. Grace khatam
    /// ho aur phir bhi khamoshi ho to mara rabta kaato —
    /// reconnect 5s lock ke andar rehta hai.
    /// </summary>
    public static int AckGraceMs(long unackedBytes) =>
        unackedBytes <= 0 ? 0
        : (int)Math.Min(30_000,
            2_000 + unackedBytes / 1024 * 20);

    public static bool ShouldAbortForSilence(
        DateTimeOffset now, DateTimeOffset lastInbound,
        DateTimeOffset lastOutboundProgress, bool sendInProgress,
        long unackedBytes, DateTimeOffset? unackedSince,
        bool commandExecuting)
    {
        // v0.11.0 jad: ping har 500ms outbound update karta
        // tha, is liye max(in,out) kabhi purana hota hi nahi
        // tha aur half-open rabta 90s-8min pakra nahi jata
        // tha. Ab khamoshi sirf INBOUND se naapi jati hai;
        // bari send/unacked ack-grace neeche mehfooz hai.
        _ = lastOutboundProgress;
        _ = commandExecuting;
        if (sendInProgress) return false;
        if (unackedBytes > 0 && unackedSince is not null &&
            now - unackedSince.Value <
                TimeSpan.FromMilliseconds(AckGraceMs(unackedBytes)))
            return false;
        return now - lastInbound >
            TimeSpan.FromMilliseconds(SilenceAbortMs);
    }

    /// <summary>Fast lane: sirf parhne walay halke command jo
    /// lambi GUI/screenshot command ke peeche queue mein nahi
    /// rukne chahiyein (status 3 dafa jawab na milna yahi tha).
    /// Baqi sab serial lane mein tartib se, duplicate nahi.</summary>
    public static bool IsFastLane(string? commandType) =>
        commandType is "status.ping" or "care.status"
            or "permission.status" or "ui.digest"
            or "ui.find" or "pc.search";

    /// <summary>Offline report line (Roman Urdu): kab toota, kyun,
    /// kitni der mein dobara koshish, kaam mehfooz hai ya nahi.</summary>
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
}
