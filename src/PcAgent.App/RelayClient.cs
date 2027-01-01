using System.Net.NetworkInformation;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Outbound WSS relay client (PROTOCOL.md sections 5+7):
/// - first message: {type:"claim", code, deviceId, deviceName, appVersion}
///   -> {type:"claim_ok", pairingId, deviceId, deviceToken} (store token DPAPI)
///   or {type:"auth", deviceId, deviceToken, appVersion,
///   deviceName} -> {type:"auth_ok", deviceId, appVersion}
///   (v0.14.0: auth par asal version bhejo taake relay devices
///   list pairing wali purani version par atki na rahe)
/// - errors: {type:"error", code, message}, close 4003 on failed first message
/// - heartbeat {type:"ping", seq} every 500 ms, relay {type:"pong", seq};
///   pong par RTT naapa jata hai (last/avg/max).
/// - v0.11.1 MAKE-BEFORE-BREAK (jad: 1.5s khamoshi par heartbeat
///   zinda socket kaat deta tha, 4719 offline lines): 2s khamoshi
///   par degraded + urgent probe + parallel replacement, purana
///   socket zinda; replacement auth_ok par swap, purana jawab
///   pehle aye to replacement band; sirf 6s khamoshi + replacement
///   fail par offline declare. Ek waqt ek replacement.
/// - result {type:"result_ack"} milne tak sambhala jata hai; rabta
///   beech mein toote to reconnect/swap par dobara bheja jata hai.
///   Duplicate command par command_ack + Dispatcher cached result.
/// - relay->device: {type:"command", envelope}, {type:"pairing_payload", payload}
/// - device->relay: {type:"result", envelope},
///   {type:"hello", envelope, helloSignature},
///   {type:"login_status", loggedIn, fresh, maskedEmail, expiresAt,
///   freshUntil} (fresh expiry session expiry se alag)
///   (password/hash kabhi nahi)
/// - relay.offline log sirf asal online->offline transition par;
///   degraded/RTT/supervisor halki throttled lines, security
///   record har flap par nahi.
/// Sends 64 KiB frames; oversize payload drop + log, socket nahi
/// marta. Message cap 12 MiB.
/// </summary>
public sealed class RelayClient : IDisposable
{
    private readonly AgentHost _host;
    // Send lock har socket ka apna: purani socket par atki bari
    // send nayi connection ki auth ko na roke. Frame takrao sirf
    // ek hi socket ke andar hota hai.
    private readonly System.Runtime.CompilerServices
        .ConditionalWeakTable<ClientWebSocket, SemaphoreSlim>
        _sendLocks = new();
    private readonly object _connLock = new();
    private CancellationTokenSource? _cts;
    private ClientWebSocket? _socket; // primary socket (SendCurrent)
    private ConnState? _primary;
    private ConnState? _replacement; // ek waqt mein sirf ek
    private string? _pendingClaimCode;
    private bool _everAuthed;
    private int _generation;
    private int _queuedCommands;
    private int _sendInProgress;
    private DateTimeOffset? _offlineSince;
    private string _offlineReason = "";
    private int _attempt;
    private bool _eventsHooked;
    // Asal state transition par hi offline/online log: flap par
    // har koshish ki line + security record nahi banta.
    private bool _reportedOnline;
    private bool _reportedOfflineOnce;
    private DateTimeOffset _lastDegradedLog = DateTimeOffset.MinValue;
    private DateTimeOffset _lastRttLog = DateTimeOffset.MinValue;
    private DateTimeOffset _lastSupervisorLog =
        DateTimeOffset.MinValue;
    private DateTimeOffset _lastSwapLog = DateTimeOffset.MinValue;
    private DateTimeOffset _lastReplacementEnded =
        DateTimeOffset.MinValue;
    private int _supervisorRestarts;
    // Auth reject ki security line sirf pehli dafa (kamyab auth
    // par reset): lamba backoff ke bawajood har 30s wahi record
    // spam tha.
    private bool _authRejectLogged;
    // Pong RTT stats (ms): last/avg/max, log/status ke liye.
    private long _rttLastMs = -1;
    private long _rttSumMs;
    private long _rttCount;
    private long _rttMaxMs;
    // Ack na mila result: commandId -> (envelopeJson, bhejne ka waqt).
    private readonly System.Collections.Concurrent.ConcurrentDictionary<
        string, (string Json, DateTimeOffset At)> _unackedResults = new();
    private int _executingCommands;

    public bool IsConnected { get; private set; }
    public string StatusText { get; private set; } = "Relay band hai (off)";
    public event Action? StatusChanged;

    /// <summary>Pong RTT ka khulasa (status/log ke liye).</summary>
    public string RttStatsText
    {
        get
        {
            var count = Interlocked.Read(ref _rttCount);
            if (count == 0) return "pong jawab abhi naapa nahi gaya";
            var avg = Interlocked.Read(ref _rttSumMs) / count;
            return $"pong jawab aakhri {Interlocked.Read(ref _rttLastMs)}ms, " +
                   $"ausat {avg}ms, sab se zyada " +
                   $"{Interlocked.Read(ref _rttMaxMs)}ms ({count} pong)";
        }
    }

    public RelayClient(AgentHost host) => _host = host;

    private void SetStatus(bool connected, string text)
    {
        IsConnected = connected;
        StatusText = text;
        try { StatusChanged?.Invoke(); } catch { }
    }

    // Purani connection nayi ki halat na bigaade (laal atka chip).
    private void SetStatusGen(int generation, bool connected,
        string text)
    {
        if (generation == Volatile.Read(ref _generation))
            SetStatus(connected, text);
    }

    // Sirf primary connection status badalti hai: replacement
    // (parallel koshish) aur superseded purani connection
    // online halat par offline/connecting nahi likhti.
    private void SetStatusConn(ConnState conn, bool connected,
        string text)
    {
        lock (_connLock)
        {
            if (!ReferenceEquals(_primary, conn) || conn.Superseded)
                return;
        }
        SetStatusGen(conn.Generation, connected, text);
    }

    private bool IsCurrent(int generation) =>
        generation == Volatile.Read(ref _generation);

    private bool IsPrimary(ConnState conn)
    {
        lock (_connLock) return ReferenceEquals(_primary, conn);
    }

    // Offline/online report dono log mein, magar sirf asal
    // transition par (caller guard karta hai). Degraded/RTT/
    // supervisor halki lines security record ke baghair.
    private void LogRelay(string type, bool ok, string label,
        bool security = true)
    {
        try
        {
            _host.ActivityLog.Append(Guid.NewGuid().ToString("N"),
                type, ok, ok ? null : "relay_offline", 0,
                category: "relay", origin: "local", label: label);
        }
        catch { }
        if (!security) return;
        try
        {
            _host.Security.Record(type, ok ? "info" : "medium",
                null, null, label);
        }
        catch { }
    }

    private void LogDegradedThrottled(string label)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastDegradedLog <
            TimeSpan.FromMilliseconds(
                RelayReconnect.DegradedLogThrottleMs))
            return;
        _lastDegradedLog = now;
        LogRelay("relay.degraded", true, label, security: false);
    }

    // Sleep/network wapas: backoff intezar khatam, foran koshish.
    private void HookWakeEvents()
    {
        if (_eventsHooked) return;
        _eventsHooked = true;
        try
        {
            NetworkChange.NetworkAvailabilityChanged += (_, e) =>
            {
                if (e.IsAvailable && !IsConnected &&
                    _cts is not null)
                {
                    LogRelay("relay.wake", true,
                        "Network wapas aya — relay se foran dobara " +
                        "jurnay ki koshish ho rahi hai.",
                        security: false);
                    Start();
                }
            };
        }
        catch { }
        try
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged +=
                (_, e) =>
                {
                    if (e.Mode ==
                            Microsoft.Win32.PowerModes.Resume &&
                        _cts is not null)
                    {
                        LogRelay("relay.wake", true,
                            "PC sleep se jaga — relay se foran " +
                            "dobara jurnay ki koshish ho rahi hai.",
                            security: false);
                        // Sleep ke baad dono socket mashkook hain:
                        // kaato, loop khud dobara juray ga. PC ki
                        // sleep setting nahi badli jati.
                        AbortAllSockets();
                        if (!IsConnected) Start();
                    }
                };
        }
        catch { }
    }

    private void AbortAllSockets()
    {
        ConnState? primary, replacement;
        lock (_connLock)
        {
            primary = _primary;
            replacement = _replacement;
        }
        try { primary?.Socket?.Abort(); } catch { }
        try { replacement?.Socket?.Abort(); } catch { }
        try { _socket?.Abort(); } catch { }
    }

    /// <summary>Start (or restart) the connection loop. Uses stored deviceToken if paired.</summary>
    public void Start()
    {
        Stop();
        if (string.IsNullOrWhiteSpace(_host.Settings.RelayUrl))
        {
            SetStatus(false, "Relay URL set nahi hai");
            return;
        }
        try { _ = RelayWsUri(); }
        catch
        {
            SetStatus(false,
                "Relay URL ghalat hai, Settings mein theek karein");
            return;
        }
        HookWakeEvents();
        var generation = Interlocked.Increment(ref _generation);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => SuperviseAsync(token, generation));
    }

    /// <summary>Claim a pairing code the user typed (relay flow).</summary>
    public void ClaimWithCode(string code)
    {
        _pendingClaimCode = PairingCrypto.NormalizeCode(code);
        Start();
    }

    public void Stop()
    {
        Interlocked.Increment(ref _generation);
        try { _cts?.Cancel(); } catch { }
        AbortAllSockets();
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        lock (_connLock)
        {
            _primary = null;
            _replacement = null;
        }
        _socket = null;
        _reportedOnline = false;
        _reportedOfflineOnce = false;
        SetStatus(false, "Relay band hai (off)");
    }

    private Uri RelayWsUri()
    {
        var url = _host.Settings.RelayUrl.Trim().TrimEnd('/');
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = "wss://" + url[8..];
        else if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            url = "ws://" + url[7..];
        return new Uri(url + "/device/ws");
    }

    // Supervisor (watchdog): relay loop umeed ke khilaf ruk
    // jaye — exception ho ya bina wajah return — to khud
    // restart. Sirf Stop ya generation badalna rokta hai.
    // Log throttled, har flap par security record nahi.
    private async Task SuperviseAsync(CancellationToken ct,
        int generation)
    {
        while (RelayReconnect.ShouldRestartSupervisor(
                   ct.IsCancellationRequested,
                   IsCurrent(generation)))
        {
            string? died = null;
            try { await RunLoopAsync(ct, generation); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { died = ex.GetType().Name; }
            if (!RelayReconnect.ShouldRestartSupervisor(
                    ct.IsCancellationRequested,
                    IsCurrent(generation)))
                break;
            _supervisorRestarts++;
            var now = DateTimeOffset.UtcNow;
            if (now - _lastSupervisorLog >=
                TimeSpan.FromMilliseconds(
                    RelayReconnect.SupervisorLogThrottleMs))
            {
                _lastSupervisorLog = now;
                LogRelay("relay.supervisor", true,
                    "Relay loop ruk gaya tha (" +
                    (died ?? "bina wajah return") +
                    ") — supervisor ne khud dobara shuru kar diya " +
                    $"(kul {_supervisorRestarts} dafa), kaam " +
                    "mehfooz hai.", security: false);
            }
            try
            {
                await Task.Delay(
                    RelayReconnect.SupervisorRestartMs, ct);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunLoopAsync(CancellationToken ct,
        int generation)
    {
        int backoffMs = RelayReconnect.FirstBackoffMs;
        while (!ct.IsCancellationRequested)
        {
            // Replacement swap ho chuka ho to wohi primary hai:
            // offline report/wait bilkul nahi, seedha adopt karo.
            var adopted = TakePromotedReplacement();
            ConnState conn;
            if (adopted is not null)
            {
                conn = adopted;
                backoffMs = RelayReconnect.FirstBackoffMs;
            }
            else
            {
                // Purana primary gaya magar replacement abhi
                // koshish mein hai: usay mauqa do, teesri
                // connection takrao na kare (ek waqt ek
                // replacement). Fail ho to neeche fresh connect.
                var promoted = await WaitForReplacementAsync(ct);
                if (promoted is not null)
                {
                    conn = promoted;
                    backoffMs = RelayReconnect.FirstBackoffMs;
                }
                else
                {
                    conn = new ConnState(generation,
                        isReplacement: false);
                    lock (_connLock) _primary = conn;
                }
            }
            var started = DateTimeOffset.UtcNow;
            int? closeCode = null;
            string failReason = "";
            try
            {
                closeCode = conn.AdoptedTask is not null
                    ? await conn.AdoptedTask
                    : await ConnectOnceAsync(conn, ct);
                failReason = conn.OfflineReason ??
                    (closeCode is null
                        ? "rabta band ho gaya"
                        : $"relay ne band kiya (code {closeCode})");
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                failReason = conn.OfflineReason ?? ex.Message;
                SetStatusConn(conn, false,
                    "Relay connect fail: " + ex.Message);
            }
            if (ct.IsCancellationRequested) break;
            // Swap ho gaya tha: purana conn superseded hai, naya
            // primary online hai — yah offline transition NAHI.
            if (conn.Superseded || HasPromotedReplacement())
                continue;
            if (_pendingClaimCode is not null && _host.IsPaired)
                _pendingClaimCode = null;
            bool healthy = _everAuthed
                && DateTimeOffset.UtcNow - started >
                    TimeSpan.FromSeconds(
                        RelayReconnect.HealthyResetSeconds);
            bool waitingPairing = !_host.IsPaired &&
                _pendingClaimCode is null;
            // Token ghayb / auth reject khud theek nahi hota:
            // lamba backoff (30s), 100-250ms par relay spam nahi.
            // Pairing code likhne par ClaimWithCode -> Start()
            // foran dobara chalata hai.
            int waitMs = RelayReconnect.WaitMs(backoffMs, closeCode,
                conn.AuthRejected || conn.TokenMissing);
            if (!waitingPairing && IsCurrent(generation))
            {
                _attempt++;
                _offlineSince ??= DateTimeOffset.UtcNow;
                _offlineReason = failReason;
                var report = RelayReconnect.OfflineReport(
                    failReason, _attempt, waitMs,
                    _unackedResults.Count,
                    Volatile.Read(ref _queuedCommands));
                SetStatusGen(generation, false, report);
                // Log + security record sirf asal transition
                // par: online se offline, ya pehli dafa offline.
                // Baqi koshishein sirf status text badalti hain.
                if (_reportedOnline || !_reportedOfflineOnce)
                {
                    LogRelay("relay.offline", false, report);
                    _reportedOfflineOnce = true;
                }
                _reportedOnline = false;
            }
            try { await Task.Delay(waitMs, ct); }
            catch (OperationCanceledException) { break; }
            backoffMs = RelayReconnect.NextBackoffMs(
                backoffMs, healthy);
        }
        SetStatusGen(generation, false, "Relay band hai (off)");
    }

    // Promoted replacement (auth_ok par primary ban chuki, magar
    // RunLoop ne abhi adopt nahi kiya) — us ka receive task hi
    // ab primary connection hai.
    private ConnState? TakePromotedReplacement()
    {
        lock (_connLock)
        {
            var p = _primary;
            if (p is { Authed: true, AdoptedTask: not null } &&
                !p.Superseded &&
                p.Socket is { State: WebSocketState.Open })
                return p;
            return null;
        }
    }

    private bool HasPromotedReplacement() =>
        TakePromotedReplacement() is not null;

    // Replacement koshish mein ho to us ke natijay ka intezar
    // (connect+auth hadd se bandha hua hai). Promote ho jaye to
    // wohi conn wapas, fail ho to null (fresh connect hoga).
    private async Task<ConnState?> WaitForReplacementAsync(
        CancellationToken ct)
    {
        ConnState? replacement;
        lock (_connLock) replacement = _replacement;
        if (replacement?.RunTask is null) return null;
        var deadline = DateTimeOffset.UtcNow +
            TimeSpan.FromMilliseconds(
                RelayReconnect.ConnectTimeoutMs +
                RelayReconnect.AuthTimeoutMs + 1_000);
        while (DateTimeOffset.UtcNow < deadline &&
               !ct.IsCancellationRequested)
        {
            var promoted = TakePromotedReplacement();
            if (promoted is not null) return promoted;
            if (replacement.RunTask.IsCompleted) break;
            try { await Task.Delay(50, ct); }
            catch (OperationCanceledException) { break; }
        }
        return TakePromotedReplacement();
    }

    private sealed class ConnState
    {
        public ConnState(int generation, bool isReplacement)
        {
            Generation = generation;
            IsReplacement = isReplacement;
            LastInboundTicks = DateTimeOffset.UtcNow.UtcTicks;
        }
        public int Generation { get; }
        public bool IsReplacement { get; }
        public ClientWebSocket? Socket;
        public volatile bool Authed;
        // Swap ke baad purana, ya purana jawab aa janay par
        // replacement: is ki bandish offline nahi hai.
        public volatile bool Superseded;
        public volatile bool Degraded;
        // Auth reject / token ghayb: RunLoop lamba backoff lega.
        public volatile bool AuthRejected;
        public volatile bool TokenMissing;
        public string? OfflineReason;
        public long LastInboundTicks;
        public long PingSeq;
        public readonly System.Collections.Concurrent
            .ConcurrentDictionary<long, long> PingSentTicks = new();
        public CancellationToken LoopCt; // loop ka token (heartbeat ka nahi:
                                         // primary mare to replacement na mare)
        public Task<int?>? RunTask;      // replacement ka task
        public Task<int?>? AdoptedTask;  // promote ke baad RunLoop adopt kare
        public DateTimeOffset LastInbound => new(
            Interlocked.Read(ref LastInboundTicks), TimeSpan.Zero);
        public void TouchInbound() => Interlocked.Exchange(
            ref LastInboundTicks, DateTimeOffset.UtcNow.UtcTicks);
    }

    private async Task<int?> ConnectOnceAsync(ConnState conn,
        CancellationToken ct)
    {
        conn.LoopCt = ct;
        // Token ghayb aur claim code bhi nahi: relay se connect
        // karne ka koi faida nahi (auth ho hi nahi sakta). Pehle
        // har 100-250ms socket khul-band hota tha. Ab lamba
        // backoff, status mein saaf wajah; pairing code likhte
        // hi ClaimWithCode foran dobara chalata hai.
        bool willClaim = !conn.IsReplacement &&
            _pendingClaimCode is not null;
        if (!willClaim &&
            string.IsNullOrEmpty(_host.DeviceToken))
        {
            conn.TokenMissing = true;
            conn.OfflineReason = _host.IsPaired
                ? "device token ghayb hai, pairing dobara karni hogi"
                : "pairing code ka intezar hai";
            SetStatusConn(conn, false, _host.IsPaired
                ? "Device token ghayb hai — app mein pairing code " +
                  "se dobara pair karein"
                : "Pairing code ka intezar hai");
            return null;
        }
        using var socket = new ClientWebSocket();
        conn.Socket = socket;
        // Protocol-level ping keeps NAT/relay from dropping an idle socket.
        socket.Options.KeepAliveInterval =
            TimeSpan.FromSeconds(1);
        if (IsPrimary(conn)) _socket = socket;
        SetStatusConn(conn, false,
            "Relay se connect ho raha hai...");
        using (var connectCts =
            CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(TimeSpan.FromMilliseconds(
                RelayReconnect.ConnectTimeoutMs));
            await socket.ConnectAsync(RelayWsUri(), connectCts.Token);
        }

        using var authSendCts =
            CancellationTokenSource.CreateLinkedTokenSource(ct);
        authSendCts.CancelAfter(TimeSpan.FromSeconds(1));
        if (!conn.IsReplacement && _pendingClaimCode is not null)
        {
            await SendJsonAsync(socket, new
            {
                type = "claim",
                code = PairingSession.FormatCode(_pendingClaimCode),
                deviceId = _host.DeviceId,
                deviceName = _host.Settings.DeviceName,
                appVersion = AppVersion.Current,
            }, authSendCts.Token);
        }
        else if (!string.IsNullOrEmpty(_host.DeviceToken))
        {
            await SendJsonAsync(socket, new
            {
                type = "auth",
                deviceId = _host.DeviceId,
                deviceToken = _host.DeviceToken,
                // v0.14.0: har reconnect par asal version +
                // naam — relay devices list taaza rahegi,
                // pairing wali 0.1.0 par atki nahi rahegi.
                appVersion = AppVersion.Current,
                deviceName = _host.Settings.DeviceName,
            }, authSendCts.Token);
        }
        else
        {
            conn.TokenMissing = true;
            SetStatusConn(conn, false,
                "Pairing code ka intezar hai");
            return null; // nothing to authenticate with yet
        }

        conn.TouchInbound();
        using var heartbeatCts =
            CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ = SuperviseHeartbeatAsync(conn, heartbeatCts.Token);
        // Auth jawab ki hadd: auth_ok/claim_ok na aye to yah
        // connection band (replacement fail ho to purana zinda
        // rehta hai; primary fail ho to reconnect).
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(
                    RelayReconnect.AuthTimeoutMs), ct);
                if (!conn.Authed && socket.State ==
                        WebSocketState.Open)
                {
                    try { socket.Abort(); } catch { }
                }
            }
            catch { }
        }, ct);
        try
        {
            return await ReceiveLoopAsync(conn, ct);
        }
        finally
        {
            if (!conn.IsReplacement &&
                _pendingClaimCode is not null && !_host.IsPaired)
                _pendingClaimCode = null;
            heartbeatCts.Cancel();
            lock (_connLock)
            {
                if (ReferenceEquals(_replacement, conn))
                    _replacement = null;
                // Primary khatam (socket band): jagah khali.
                // Superseded purana primary yahan nahi hota,
                // _primary naya conn hai, woh saaf nahi hota.
                if (ReferenceEquals(_primary, conn) &&
                    socket.State != WebSocketState.Open)
                    _primary = null;
            }
            if (ReferenceEquals(_socket, socket) &&
                !HasPromotedReplacement())
                _socket = null;
            if (!conn.Superseded)
                SetStatusConn(conn, false,
                    "Relay disconnect ho gaya, dobara try hoga");
        }
    }

    // Heartbeat task mar jaye to supervisor khud dobara shuru
    // kare (socket zinda ho tab tak); probe kabhi khamoshi se
    // band na ho.
    private async Task SuperviseHeartbeatAsync(ConnState conn,
        CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && !conn.Superseded &&
               conn.Socket is { State: WebSocketState.Open })
        {
            try { await HeartbeatAsync(conn, ct); }
            catch (OperationCanceledException) { break; }
            catch { /* neeche restart */ }
            if (ct.IsCancellationRequested || conn.Superseded ||
                conn.Socket is not { State: WebSocketState.Open })
                break;
            try
            {
                await Task.Delay(
                    RelayReconnect.SupervisorRestartMs, ct);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task HeartbeatAsync(ConnState conn,
        CancellationToken ct)
    {
        var socket = conn.Socket!;
        while (!ct.IsCancellationRequested && !conn.Superseded &&
               socket.State == WebSocketState.Open)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(
                RelayReconnect.PingIntervalMs), ct);
            try
            {
                await HeartbeatTickAsync(conn, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // Ek tick ki galti heartbeat na mare: agla tick
                // 500ms baad phir probe karega.
            }
        }
    }

    private async Task HeartbeatTickAsync(ConnState conn,
        CancellationToken ct)
    {
        var socket = conn.Socket!;
        if (socket.State != WebSocketState.Open) return;
        var now = DateTimeOffset.UtcNow;
        long unackedBytes = 0;
        DateTimeOffset? unackedSince = null;
        foreach (var kv in _unackedResults)
        {
            unackedBytes += kv.Value.Json.Length;
            if (unackedSince is null || kv.Value.At < unackedSince)
                unackedSince = kv.Value.At;
        }
        bool sendInProgress =
            Volatile.Read(ref _sendInProgress) > 0;

        // Probe/abort policy sirf authed primary par hai.
        // Replacement apni connect/auth hadd se bandhi hai.
        if (conn.Authed && IsPrimary(conn))
        {
            bool replacementInFlight;
            lock (_connLock)
                replacementInFlight = _replacement is not null;
            if (RelayReconnect.ShouldAbortForSilence(
                    now, conn.LastInbound, now, sendInProgress,
                    unackedBytes, unackedSince,
                    Volatile.Read(ref _executingCommands) > 0,
                    replacementInFlight))
            {
                // 6s musalsal khamoshi + replacement fail:
                // ab asal offline hai. Log RunLoop transition
                // par karega, yahan sirf wajah + abort.
                conn.OfflineReason =
                    "6 second koi jawab nahi aya aur parallel " +
                    "naya rabta bhi nahi jura";
                try { socket.Abort(); } catch { }
                return;
            }
            if (RelayReconnect.ShouldProbeForSilence(
                    now, conn.LastInbound, sendInProgress,
                    unackedBytes, unackedSince))
            {
                if (!conn.Degraded)
                {
                    conn.Degraded = true;
                    LogDegradedThrottled(
                        RelayReconnect.DegradedReport(
                            now - conn.LastInbound,
                            Interlocked.Read(ref _rttLastMs) > 0
                                ? Interlocked.Read(ref _rttLastMs)
                                : null));
                }
                // Urgent probe ping foran, phir parallel
                // replacement (purana socket zinda rakho).
                await SendPingAsync(conn, ct);
                StartReplacement(conn, conn.LoopCt);
                return;
            }
        }
        await SendPingAsync(conn, ct);
    }

    private async Task SendPingAsync(ConnState conn,
        CancellationToken ct)
    {
        var socket = conn.Socket;
        if (socket is not { State: WebSocketState.Open }) return;
        long seq = Interlocked.Increment(ref conn.PingSeq);
        conn.PingSentTicks[seq] = DateTimeOffset.UtcNow.UtcTicks;
        // Purane seq saaf: pong kabhi na aye to map na barhe.
        if (conn.PingSentTicks.Count > 64)
        {
            var cutoff = DateTimeOffset.UtcNow -
                TimeSpan.FromSeconds(30);
            foreach (var kv in conn.PingSentTicks)
                if (kv.Value < cutoff.UtcTicks)
                    conn.PingSentTicks.TryRemove(kv.Key, out _);
        }
        // Ping bari result-send ke peeche queue na ho: lock busy
        // ho to is dafa chhor do, agla ping 500ms baad hai.
        bool sent = await SendJsonAsync(socket,
            new { type = "ping", seq }, ct, tryOnly: true);
        if (!sent) conn.PingSentTicks.TryRemove(seq, out _);
    }

    // MAKE-BEFORE-BREAK: purana primary zinda, replacement
    // parallel. Ek waqt ek hi; claim ke doran replacement nahi
    // (pairing code ek dafa ka hai).
    private void StartReplacement(ConnState primary,
        CancellationToken ct)
    {
        ConnState replacement;
        lock (_connLock)
        {
            if (_replacement is not null) return;
            if (!ReferenceEquals(_primary, primary) ||
                primary.Superseded)
                return;
            if (_pendingClaimCode is not null ||
                string.IsNullOrEmpty(_host.DeviceToken))
                return;
            // Purana jawab aa gaya ho to replacement nahi, aur
            // fail replacement ke foran baad doosri nahi (1s
            // waqfa, auth takrao/spam band; ek waqt ek hi hai).
            if (DateTimeOffset.UtcNow - primary.LastInbound <=
                TimeSpan.FromMilliseconds(
                    RelayReconnect.ProbeAfterMs))
                return;
            if (DateTimeOffset.UtcNow - _lastReplacementEnded <
                TimeSpan.FromSeconds(1))
                return;
            // Replacement itni dair se shuru na ho ke us ka
            // natija 6s offline hadd ke baad aye: aakhri shuruaat
            // 6s - (connect 1.5s + auth 1s) = 3.5s khamoshi par.
            // Us ke baad primary 6s par honest offline hoga aur
            // aam reconnect chalega (relay stale 10s hai, is
            // doran controller ko jhooti offline nahi dikhti).
            if (DateTimeOffset.UtcNow - primary.LastInbound >
                TimeSpan.FromMilliseconds(
                    RelayReconnect.SilenceAbortMs -
                    RelayReconnect.ConnectTimeoutMs -
                    RelayReconnect.AuthTimeoutMs))
                return;
            replacement = new ConnState(primary.Generation,
                isReplacement: true);
            _replacement = replacement;
        }
        replacement.RunTask = Task.Run(async () =>
        {
            try
            {
                return await ConnectOnceAsync(replacement, ct);
            }
            catch (OperationCanceledException) { return null; }
            catch
            {
                // Replacement fail: purana socket abhi bhi zinda
                // hai; 6s hadd par primary khud faisla karega,
                // us se pehle heartbeat nayi replacement bhi
                // shuru kar sakta hai (ek waqt ek).
                return null;
            }
            finally
            {
                _lastReplacementEnded = DateTimeOffset.UtcNow;
                lock (_connLock)
                {
                    if (ReferenceEquals(_replacement, replacement))
                        _replacement = null;
                }
            }
        }, ct);
    }

    // Replacement auth_ok: swap. Purana abort, naya primary,
    // offline transition bilkul nahi.
    private bool PromoteReplacement(ConnState conn)
    {
        ConnState? old;
        lock (_connLock)
        {
            if (!ReferenceEquals(_replacement, conn) ||
                conn.Superseded)
                return false;
            old = _primary;
            _primary = conn;
            _replacement = null;
            conn.AdoptedTask = conn.RunTask;
            _socket = conn.Socket;
        }
        if (old is not null && !ReferenceEquals(old, conn))
        {
            old.Superseded = true;
            try { old.Socket?.Abort(); } catch { }
        }
        var now = DateTimeOffset.UtcNow;
        if (now - _lastSwapLog >= TimeSpan.FromMilliseconds(
                RelayReconnect.DegradedLogThrottleMs))
        {
            _lastSwapLog = now;
            LogRelay("relay.swap", true,
                "Relay ka naya rabta parallel jur gaya aur " +
                "purane ki jagah le li — offline hue baghair " +
                "swap ho gaya, " + RttStatsText + ".",
                security: false);
        }
        return true;
    }

    // Purana primary jawab de de (pong/command kuch bhi) to
    // replacement ki zarurat khatam: usay band karo, purana
    // jaari rakho.
    private void CancelReplacementPrimaryAlive(ConnState primary)
    {
        ConnState? replacement;
        lock (_connLock)
        {
            if (!ReferenceEquals(_primary, primary)) return;
            replacement = _replacement;
            if (replacement is null || replacement.Authed)
                return;
            replacement.Superseded = true;
            _replacement = null;
        }
        try { replacement.Socket?.Abort(); } catch { }
    }

    private async Task<int?> ReceiveLoopAsync(ConnState conn,
        CancellationToken ct)
    {
        var socket = conn.Socket!;
        var buffer = new byte[64 * 1024];
        while (socket.State == WebSocketState.Open &&
               !ct.IsCancellationRequested)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                    return (int?)result.CloseStatus;
                ms.Write(buffer, 0, result.Count);
                if (ms.Length > EnvelopeCrypto.MaxEnvelopeBytes)
                {
                    _host.Security.AuthFailure(null, "Relay se 12 MiB se bara message aya, reject.");
                    return null;
                }
            } while (!result.EndOfMessage);

            conn.TouchInbound();
            if (IsPrimary(conn) && conn.Degraded)
            {
                // Purana rabta zinda sabit ho gaya.
                conn.Degraded = false;
                CancelReplacementPrimaryAlive(conn);
            }
            var text = Encoding.UTF8.GetString(ms.ToArray());
            await HandleMessageAsync(conn, text, ct);
        }
        return null;
    }

    private async Task HandleMessageAsync(ConnState conn,
        string text, CancellationToken ct)
    {
        var socket = conn.Socket!;
        JsonElement root;
        try { root = JsonDocument.Parse(text).RootElement.Clone(); }
        catch { return; }
        var type = Str(root, "type");
        switch (type)
        {
            case "claim_ok":
            {
                var token = Str(root, "deviceToken");
                if (!string.IsNullOrEmpty(token)) _host.StoreDeviceToken(token);
                _everAuthed = true;
                _authRejectLogged = false;
                conn.Authed = true;
                _pendingClaimCode = null;
                _reportedOnline = true;
                SetStatusConn(conn, true,
                    "Relay connected — pairing payload ka intezar hai");
                NoteOnline(conn.Generation, resent: 0);
                _host.SendLoginStatusToRelay();
                break;
            }
            case "auth_ok":
            {
                _everAuthed = true;
                _authRejectLogged = false;
                conn.Authed = true;
                if (conn.IsReplacement &&
                    !PromoteReplacement(conn))
                {
                    // Purana pehle zinda sabit ho gaya tha,
                    // replacement haar gayi: band karo.
                    try { socket.Abort(); } catch { }
                    break;
                }
                _reportedOnline = true;
                SetStatusConn(conn, true,
                    "Relay connected — online hai");
                _host.SendLoginStatusToRelay();
                _ = Task.Run(async () =>
                {
                    int resent = await ResendUnackedAsync(
                        socket, ct);
                    NoteOnline(conn.Generation, resent);
                }, ct);
                break;
            }
            case "pong":
            {
                // Seq se RTT naapo; purana relay seq na bheje to
                // bhi rabta zinda hai (lastInbound update ho gaya).
                if (root.TryGetProperty("seq", out var seqEl) &&
                    seqEl.ValueKind == JsonValueKind.Number &&
                    seqEl.TryGetInt64(out var seq) &&
                    conn.PingSentTicks.TryRemove(seq,
                        out var sentTicks))
                {
                    long rttMs = Math.Max(0,
                        (DateTimeOffset.UtcNow.UtcTicks - sentTicks) /
                        TimeSpan.TicksPerMillisecond);
                    Interlocked.Exchange(ref _rttLastMs, rttMs);
                    Interlocked.Add(ref _rttSumMs, rttMs);
                    Interlocked.Increment(ref _rttCount);
                    long max;
                    while (rttMs > (max =
                               Interlocked.Read(ref _rttMaxMs)))
                        Interlocked.CompareExchange(
                            ref _rttMaxMs, rttMs, max);
                    var now = DateTimeOffset.UtcNow;
                    if (now - _lastRttLog >=
                        TimeSpan.FromMilliseconds(
                            RelayReconnect.RttLogIntervalMs))
                    {
                        _lastRttLog = now;
                        LogRelay("relay.rtt", true,
                            "Relay jawab ka waqt: " +
                            RttStatsText + ".",
                            security: false);
                    }
                }
                break;
            }
            case "result_ack":
            {
                var ackId = Str(root, "commandId");
                if (ackId is not null)
                    _unackedResults.TryRemove(ackId, out _);
                break;
            }
            case "pairing_payload":
            {
                if (!root.TryGetProperty("payload", out var payloadEl)) break;
                PairingPayloadWire? wire;
                try
                {
                    wire = payloadEl.Deserialize<PairingPayloadWire>(
                        JsonUtil.Options);
                }
                catch { break; }
                if (wire is null) break;
                var hello = _host.AcceptPairingPayload(wire, sourceIp: null);
                if (hello is not null)
                {
                    await SendJsonAsync(socket, new
                    {
                        type = "hello",
                        envelope = JsonDocument.Parse(hello.Value.EnvelopeJson).RootElement,
                        helloSignature = hello.Value.Signature,
                    }, ct);
                    SetStatusConn(conn, true,
                        "Pair ho gaya — relay online hai");
                }
                break;
            }
            case "command":
            {
                if (!root.TryGetProperty("envelope", out var envEl)) break;
                var envelopeText = envEl.GetRawText();
                var ackCommandId = envEl.TryGetProperty("id", out var idEl)
                    ? idEl.GetString() : null;
                // Do not block the receive loop on a long command.
                // Queue commands in order; receive/ping keep flowing.
                // Dono socket par wahi command aye (swap/redeliver)
                // to Dispatcher in-flight/cached result deta hai,
                // kaam dobara nahi hota.
                if (Interlocked.Increment(ref _queuedCommands) > 32)
                {
                    Interlocked.Decrement(ref _queuedCommands);
                    _host.Security.AuthFailure(null,
                        "Relay command queue bhar gayi, naya command " +
                        "chhor diya (dobara bhejein).");
                    SendTo(socket, new
                    {
                        type = "command_ack",
                        commandId = ackCommandId,
                        accepted = false,
                    });
                    break;
                }
                // command_ack usi socket par jis par command aya
                // (replacement par auth_ok se pehle bhi aa sakta
                // hai, relay attach par redeliver karta hai).
                SendTo(socket, new
                {
                    type = "command_ack",
                    commandId = ackCommandId,
                    accepted = true,
                });
                Interlocked.Increment(ref _executingCommands);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var resultJson = await _host.HandleEnvelopeJsonAsync(
                            envelopeText, sourceIp: null,
                            CancellationToken.None);
                        if (resultJson is not null)
                        {
                            var resultId = EnvelopeId(resultJson);
                            if (resultId is not null)
                            {
                                _unackedResults[resultId] =
                                    (resultJson, DateTimeOffset.UtcNow);
                                PruneUnacked();
                            }
                            var live = _socket;
                            if (live is null ||
                                live.State != WebSocketState.Open)
                                live = socket;
                            if (live.State == WebSocketState.Open)
                                await SendJsonAsync(live, new
                                {
                                    type = "result",
                                    envelope = JsonDocument.Parse(resultJson).RootElement,
                                }, CancellationToken.None);
                        }
                    }
                    catch (Exception ex)
                    {
                        _host.Security.Record("result_send_failed",
                            "medium", null, null,
                            "Command ka result relay ko nahi gaya: " +
                            ex.GetType().Name);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _queuedCommands);
                        Interlocked.Decrement(ref _executingCommands);
                    }
                });
                break;
            }
            case "error":
            {
                var code = Str(root, "code") ?? "?";
                var message = Str(root, "message") ?? "";
                // Benign error (unknown_message_type /
                // already_authenticated): socket zinda hai,
                // offline kehna jhoot hoga. Status online hi
                // rahega, security record bhi nahi, socket bhi
                // band nahi — sirf nazar-andaz.
                if (RelayReconnect.IsBenignRelayError(code))
                    break;
                if (!conn.IsReplacement)
                    _pendingClaimCode = null;
                bool authReject =
                    RelayReconnect.IsAuthRejectCode(code);
                if (authReject)
                {
                    // Token relay par qabool nahi: RunLoop lamba
                    // backoff lega, bar bar auth spam nahi hoga.
                    conn.AuthRejected = true;
                    conn.OfflineReason =
                        "relay ne auth reject kiya (" + code +
                        "), pairing dobara karni par sakti hai";
                }
                // Replacement ki galti par security record har
                // flap par nahi; primary ki galti record hoti
                // hai. Auth reject sirf pehli dafa (kamyab auth
                // par reset), warna har backoff par wahi line.
                if (!conn.IsReplacement &&
                    (!authReject || !_authRejectLogged))
                {
                    if (authReject) _authRejectLogged = true;
                    _host.Security.AuthFailure(null,
                        $"Relay error {code}: {message}");
                }
                SetStatusConn(conn, false, authReject
                    ? "Relay auth reject (" + code + ") — pairing " +
                      "dobara karein, khud 30 second baad phir " +
                      "koshish hogi"
                    : $"Relay error ({code}): {message}");
                // Post-auth error par sirf YAHI socket band:
                // replacement ki galti primary ko na mare.
                try { socket.Abort(); } catch { }
                break;
            }
        }
    }

    private void NoteOnline(int generation, int resent)
    {
        if (!IsCurrent(generation)) return;
        var since = _offlineSince;
        _offlineSince = null;
        _attempt = 0;
        if (since is null) return;
        LogRelay("relay.online", true,
            RelayReconnect.OnlineReport(
                DateTimeOffset.UtcNow - since.Value, resent) +
            (_offlineReason.Length > 0
                ? $" Tootne ki wajah thi: {_offlineReason}."
                : ""));
        _offlineReason = "";
    }

    private void SendTo(ClientWebSocket socket, object payload)
    {
        if (socket.State != WebSocketState.Open) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await SendJsonAsync(socket, payload,
                    CancellationToken.None);
            }
            catch { /* receive loop reports the disconnect */ }
        });
    }

    private void SendCurrent(object payload)
    {
        var socket = _socket;
        if (socket is not null) SendTo(socket, payload);
    }

    /// <summary>Login halat relay ko bhejo: connect/login/logout/STOP
    /// aur sliding renewal par. Sirf loggedIn/fresh/masked email/
    /// session expiry/fresh expiry — password ya hash kabhi nahi.
    /// Fresh expiry alag hai: renewal par expiresAt barhta hai,
    /// freshUntil nahi.</summary>
    public void SendLoginStatus(bool loggedIn, bool fresh,
        string maskedEmail, long expiresAtMs, long freshUntilMs) =>
        SendCurrent(new
        {
            type = "login_status",
            loggedIn,
            fresh,
            maskedEmail = maskedEmail ?? "",
            expiresAt = expiresAtMs > 0 ? expiresAtMs : (long?)null,
            freshUntil = freshUntilMs > 0 ? freshUntilMs : (long?)null,
        });

    private static string? EnvelopeId(string envelopeJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(envelopeJson);
            return doc.RootElement.TryGetProperty("id", out var id)
                ? id.GetString() : null;
        }
        catch { return null; }
    }

    private void PruneUnacked()
    {
        var cutoff = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(10);
        foreach (var kv in _unackedResults)
            if (kv.Value.At < cutoff)
                _unackedResults.TryRemove(kv.Key, out _);
        while (_unackedResults.Count > 20)
        {
            var oldest = _unackedResults
                .OrderBy(kv => kv.Value.At).First().Key;
            _unackedResults.TryRemove(oldest, out _);
        }
    }

    private async Task<int> ResendUnackedAsync(
        ClientWebSocket socket, CancellationToken ct)
    {
        PruneUnacked();
        int sent = 0;
        foreach (var kv in _unackedResults.OrderBy(kv => kv.Value.At))
        {
            try
            {
                await SendJsonAsync(socket, new
                {
                    type = "result",
                    envelope = JsonDocument.Parse(kv.Value.Json).RootElement,
                }, ct);
                sent++;
            }
            catch { break; }
        }
        return sent;
    }

    // Wapas: message gaya ya nahi (tryOnly par lock busy ho to
    // false, ping seq saaf karne ke liye).
    private async Task<bool> SendJsonAsync(ClientWebSocket socket,
        object payload, CancellationToken ct, bool tryOnly = false)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonUtil.Options));
        if (bytes.Length > EnvelopeCrypto.MaxEnvelopeBytes)
        {
            _host.Security.AuthFailure(null,
                $"Relay par {bytes.Length} bytes ka message cap se bara tha, " +
                "socket bachane ke liye drop kar diya.");
            return false;
        }
        // Lock intezar send timeout mein nahi gina jata: bari
        // send ke peeche khara message timeout par socket abort
        // nahi karta, message mehfooz rehta hai.
        var sendLock = _sendLocks.GetValue(socket,
            _ => new SemaphoreSlim(1, 1));
        if (tryOnly)
        {
            if (!await sendLock.WaitAsync(0, ct)) return false;
        }
        else if (!await sendLock.WaitAsync(
                     TimeSpan.FromSeconds(130), ct))
        {
            throw new TimeoutException(
                "Relay send queue bhari hai; message mehfooz hai, " +
                "dobara bheja jayega.");
        }
        Interlocked.Increment(ref _sendInProgress);
        try
        {
            using var sendCts =
                CancellationTokenSource.CreateLinkedTokenSource(ct);
            var timeoutSec = Math.Min(120,
                20 + bytes.Length / (64 * 1024) * 2);
            sendCts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
            try
            {
                const int chunk = 64 * 1024;
                for (int offset = 0; offset < bytes.Length; offset += chunk)
                {
                    int count = Math.Min(chunk, bytes.Length - offset);
                    bool last = offset + count >= bytes.Length;
                    await socket.SendAsync(
                        new ArraySegment<byte>(bytes, offset, count),
                        WebSocketMessageType.Text, last, sendCts.Token);
                }
                if (bytes.Length == 0)
                    await socket.SendAsync(bytes,
                        WebSocketMessageType.Text, true, sendCts.Token);
            }
            catch (OperationCanceledException)
                when (!ct.IsCancellationRequested)
            {
                // Offline log yahan nahi: RunLoop asal transition
                // par ek line likhega wajah ke saath.
                try { socket.Abort(); } catch { }
                throw new TimeoutException(
                    "Relay ko bhejna waqt par mukammal nahi hua.");
            }
            return true;
        }
        finally
        {
            Interlocked.Decrement(ref _sendInProgress);
            sendLock.Release();
        }
    }

    private static string? Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    public void Dispose() => Stop();
}
