using System.Net.NetworkInformation;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Outbound WSS relay client (PROTOCOL.md sections 5+7, relay team alignment):
/// - first message: {type:"claim", code, deviceId, deviceName, appVersion}
///   -> {type:"claim_ok", pairingId, deviceId, deviceToken} (store token DPAPI)
///   or {type:"auth", deviceId, deviceToken} -> {type:"auth_ok", deviceId}
/// - errors: {type:"error", code, message}, close 4003 on failed first message
/// - heartbeat {type:"ping"} every 500 ms, relay {type:"pong"}
///   jawab deta hai; 1.5 s tak koi jawab/message na aye to mara
///   samajh kar khud band + reconnect (v0.6.2: pehle pong hi nahi
///   ata tha, app online samajhti rehti thi, relay offline)
/// - result {type:"result_ack"} milne tak sambhala jata hai; rabta
///   beech mein toote to reconnect par dobara bheja jata hai
/// - relay->device: {type:"command", envelope}, {type:"pairing_payload", payload}
/// - device->relay: {type:"result", envelope},
///   {type:"hello", envelope, helloSignature} (hello envelope kind "result"),
///   {type:"login_status", loggedIn, fresh, maskedEmail, expiresAt (epoch ms)}
///   (connect, login, logout aur STOP par; password/hash kabhi nahi —
///   login sirf is PC par app UI se hota hai)
/// Auto-reconnect fast: 100 -> 250ms backoff (offline 5s lock),
/// reset after a healthy
/// connection. Sends are fragmented into 64 KiB frames; an oversize
/// payload is dropped with a log entry instead of killing the socket.
/// Message cap 12 MiB.
/// </summary>
public sealed class RelayClient : IDisposable
{
    private readonly AgentHost _host;
    // Send lock har socket ka apna: purani socket par atki bari
    // send nayi connection ki auth ko na roke (5s lock). Frame
    // takrao sirf ek hi socket ke andar hota hai.
    private readonly System.Runtime.CompilerServices
        .ConditionalWeakTable<ClientWebSocket, SemaphoreSlim>
        _sendLocks = new();
    private CancellationTokenSource? _cts;
    private ClientWebSocket? _socket;
    private string? _pendingClaimCode;
    private bool _everAuthed;
    private int _generation;
    private int _queuedCommands;
    private long _lastInboundTicks;
    // v0.9.7: bari result bhejte waqt ping skip, pong nahi ata —
    // heartbeat us khamoshi par socket kaat deta tha. Outbound
    // progress bhi zinda honay ka saboot hai.
    private long _lastOutboundTicks;
    private int _sendInProgress;
    private DateTimeOffset? _offlineSince;
    private string _offlineReason = "";
    private int _attempt;
    private bool _eventsHooked;
    // Ack na mila result: commandId -> (envelopeJson, bhejne ka waqt).
    // Screenshot jaisi bari reply flap mein zaya na ho.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<
        string, (string Json, DateTimeOffset At)> _unackedResults = new();
    private int _executingCommands;

    public bool IsConnected { get; private set; }
    public string StatusText { get; private set; } = "Relay band hai (off)";
    public event Action? StatusChanged;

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

    private bool IsCurrent(int generation) =>
        generation == Volatile.Read(ref _generation);

    // Offline/online report dono log mein: kab toota/kab jura/
    // kahan ruka/kahan se jaari.
    private void LogRelay(string type, bool ok, string label)
    {
        try
        {
            _host.ActivityLog.Append(Guid.NewGuid().ToString("N"),
                type, ok, ok ? null : "relay_offline", 0,
                category: "relay", origin: "local", label: label);
        }
        catch { }
        try
        {
            _host.Security.Record(type, ok ? "info" : "medium",
                null, null, label);
        }
        catch { }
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
                        "jurnay ki koshish ho rahi hai.");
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
                            "dobara jurnay ki koshish ho rahi hai.");
                        try { _socket?.Abort(); } catch { }
                        if (!IsConnected) Start();
                    }
                };
        }
        catch { }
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
        try { _socket?.Abort(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _socket = null;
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

    // Supervisor: loop umeed ke khilaf ruk jaye to report karke
    // khud dobara shuru; app offline atki na rahe. Sirf Stop ya
    // generation badalna rokta hai.
    private async Task SuperviseAsync(CancellationToken ct,
        int generation)
    {
        while (!ct.IsCancellationRequested && IsCurrent(generation))
        {
            try { await RunLoopAsync(ct, generation); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                LogRelay("relay.offline", false,
                    "Relay loop ruk gaya (" + ex.GetType().Name +
                    ") — khud dobara shuru ho raha hai, kaam " +
                    "mehfooz hai.");
            }
            if (ct.IsCancellationRequested ||
                !IsCurrent(generation)) break;
            try { await Task.Delay(
                RelayReconnect.SupervisorRestartMs, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunLoopAsync(CancellationToken ct,
        int generation)
    {
        // Fast reconnect backoff RelayReconnect policy se:
        // 100ms -> 250ms (5s offline lock), sehatmand par reset.
        int backoffMs = RelayReconnect.FirstBackoffMs;
        while (!ct.IsCancellationRequested)
        {
            var started = DateTimeOffset.UtcNow;
            int? closeCode = null;
            string failReason = "";
            try
            {
                closeCode = await ConnectOnceAsync(ct, generation);
                failReason = closeCode is null
                    ? "rabta band ho gaya"
                    : $"relay ne band kiya (code {closeCode})";
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                failReason = ex.Message;
                SetStatusGen(generation, false,
                    "Relay connect fail: " + ex.Message);
            }
            if (ct.IsCancellationRequested) break;
            if (_pendingClaimCode is not null && _host.IsPaired)
                _pendingClaimCode = null;
            bool healthy = _everAuthed
                && DateTimeOffset.UtcNow - started >
                    TimeSpan.FromSeconds(
                        RelayReconnect.HealthyResetSeconds);
            bool waitingPairing = !_host.IsPaired &&
                _pendingClaimCode is null;
            int waitMs = RelayReconnect.WaitMs(backoffMs, closeCode);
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
                if (_attempt == 1 || _attempt % 10 == 0)
                    LogRelay("relay.offline", false, report);
            }
            try { await Task.Delay(waitMs, ct); }
            catch (OperationCanceledException) { break; }
            backoffMs = RelayReconnect.NextBackoffMs(
                backoffMs, healthy);
        }
        SetStatusGen(generation, false, "Relay band hai (off)");
    }

    private async Task<int?> ConnectOnceAsync(CancellationToken ct,
        int generation)
    {
        using var socket = new ClientWebSocket();
        // Protocol-level ping keeps NAT/relay from dropping an idle socket.
        socket.Options.KeepAliveInterval =
            TimeSpan.FromSeconds(1);
        if (IsCurrent(generation)) _socket = socket;
        SetStatusGen(generation, false,
            "Relay se connect ho raha hai...");
        // Band internet/blackhole par atka na rahe: connect ki
        // 1.5 second hadd (5s offline lock), phir reconnect.
        using (var connectCts =
            CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(TimeSpan.FromMilliseconds(
                RelayReconnect.ConnectTimeoutMs));
            await socket.ConnectAsync(RelayWsUri(), connectCts.Token);
        }

        // v0.11.0: auth/claim send bhi deadline ke andar (blackhole
        // mein 20s atakna khatam); jawab ki hadd neeche watcher mein.
        using var authSendCts =
            CancellationTokenSource.CreateLinkedTokenSource(ct);
        authSendCts.CancelAfter(TimeSpan.FromSeconds(1));
        if (_pendingClaimCode is not null)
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
        else if (_host.DeviceToken is not null)
        {
            await SendJsonAsync(socket, new
            {
                type = "auth",
                deviceId = _host.DeviceId,
                deviceToken = _host.DeviceToken,
            }, authSendCts.Token);
        }
        else
        {
            SetStatusGen(generation, false,
                "Pairing code ka intezar hai");
            return null; // nothing to authenticate with yet
        }

        Interlocked.Exchange(ref _lastInboundTicks,
            DateTimeOffset.UtcNow.UtcTicks);
        Interlocked.Exchange(ref _lastOutboundTicks,
            DateTimeOffset.UtcNow.UtcTicks);
        var conn = new ConnState();
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ = HeartbeatAsync(socket, heartbeatCts.Token);
        // Auth jawab ki hadd: relay auth_ok/claim_ok na bheje to
        // socket band karke reconnect, hamesha intezar nahi.
        // Halat isi connection ki hai, global nahi (purani connection
        // ka watcher nayi ko na kaate).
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
            return await ReceiveLoopAsync(socket, conn, ct, generation);
        }
        finally
        {
            // Claim bheja gaya tha magar pairing mukammal nahi
            // hui (relay band/error): code jal gaya, wahi code
            // har reconnect par dobara try nahi hoga.
            if (_pendingClaimCode is not null && !_host.IsPaired)
                _pendingClaimCode = null;
            heartbeatCts.Cancel();
            if (ReferenceEquals(_socket, socket)) _socket = null;
            SetStatusGen(generation, false,
                "Relay disconnect ho gaya, dobara try hoga");
        }
    }

    private sealed class ConnState { public volatile bool Authed; }

    private async Task HeartbeatAsync(ClientWebSocket socket, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(
                    RelayReconnect.PingIntervalMs), ct);
                // Pong/message 1.5s se nahi aya: rabta mara hua hai
                // (half-open). Khud band karo taake reconnect ho —
                // warna app online, relay offline, command fail.
                var lastIn = new DateTimeOffset(
                    Interlocked.Read(ref _lastInboundTicks),
                    TimeSpan.Zero);
                var lastOut = new DateTimeOffset(
                    Interlocked.Read(ref _lastOutboundTicks),
                    TimeSpan.Zero);
                // Bari result ja rahi ho to ping skip + pong nahi
                // ata: woh khamoshi mara rabta nahi (v0.9.7 asal
                // wajah). Kaato sirf dono taraf khamoshi par.
                long unackedBytes = 0;
                DateTimeOffset? unackedSince = null;
                foreach (var kv in _unackedResults)
                {
                    unackedBytes += kv.Value.Json.Length;
                    if (unackedSince is null ||
                        kv.Value.At < unackedSince)
                        unackedSince = kv.Value.At;
                }
                if (RelayReconnect.ShouldAbortForSilence(
                        DateTimeOffset.UtcNow, lastIn, lastOut,
                        Volatile.Read(ref _sendInProgress) > 0,
                        unackedBytes, unackedSince,
                        Volatile.Read(ref _executingCommands) > 0))
                {
                    LogRelay("relay.offline", false,
                        "Relay se 1.5 second koi jawab nahi aya — " +
                        "mara rabta kaat kar khud dobara jur raha " +
                        "hai, kaam mehfooz hai.");
                    try { socket.Abort(); } catch { }
                    return;
                }
                // Ping bari result-send ke peeche queue na ho: lock
                // busy ho to is dafa chhor do, agla ping 500ms baad hai.
                await SendJsonAsync(socket, new { type = "ping" }, ct,
                    tryOnly: true);
            }
        }
        catch { /* receive loop reports the disconnect */ }
    }

    private async Task<int?> ReceiveLoopAsync(ClientWebSocket socket,
        ConnState conn, CancellationToken ct, int generation)
    {
        var buffer = new byte[64 * 1024];
        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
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

            Interlocked.Exchange(ref _lastInboundTicks,
                DateTimeOffset.UtcNow.UtcTicks);
            var text = Encoding.UTF8.GetString(ms.ToArray());
            await HandleMessageAsync(socket, conn, text, ct, generation);
        }
        return null;
    }

    private async Task HandleMessageAsync(ClientWebSocket socket, ConnState conn, string text, CancellationToken ct, int generation)
    {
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
                conn.Authed = true;
                _pendingClaimCode = null;
                SetStatusGen(generation, true,
                    "Relay connected — pairing payload ka intezar hai");
                NoteOnline(generation, resent: 0);
                _host.SendLoginStatusToRelay();
                break;
            }
            case "auth_ok":
                _everAuthed = true;
                conn.Authed = true;
                SetStatusGen(generation, true,
                    "Relay connected — online hai");
                _host.SendLoginStatusToRelay();
                _ = Task.Run(async () =>
                {
                    int resent = await ResendUnackedAsync(
                        socket, ct);
                    NoteOnline(generation, resent);
                }, ct);
                break;
            case "pong":
                break; // rabta zinda hai, lastInbound upar update ho gaya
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
                    SetStatusGen(generation, true,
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
                // Do not block the receive loop on a long command (that
                // starved heartbeats and flapped the socket live). Queue
                // commands in order on a chain; receive/ping keep flowing.
                if (Interlocked.Increment(ref _queuedCommands) > 32)
                {
                    Interlocked.Decrement(ref _queuedCommands);
                    _host.Security.AuthFailure(null,
                        "Relay command queue bhar gayi, naya command " +
                        "chhor diya (dobara bhejein).");
                    // Khamosh drop nahi: relay ko saaf ack false.
                    SendCurrent(new
                    {
                        type = "command_ack",
                        commandId = ackCommandId,
                        accepted = false,
                    });
                    break;
                }
                // v0.11.0 command_ack: relay ko foran pata chale command
                // asal mein pohancha (enqueue = delivered jhoot khatam).
                SendCurrent(new
                {
                    type = "command_ack",
                    commandId = ackCommandId,
                    accepted = true,
                });
                // v0.10.0: chain khatam — har command apni task;
                // serial/fast lane EnvelopeProcessor mein hai,
                // status lambi GUI command ke peeche nahi rukta.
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
                            if (live is not null &&
                                live.State == WebSocketState.Open)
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
                // Relay ne mana kiya: claim code jal gaya, dobara
                // wahi code try nahi hoga.
                _pendingClaimCode = null;
                _host.Security.AuthFailure(null,
                    $"Relay error {code}: {message}");
                SetStatusGen(generation, false,
                    $"Relay error ({code}): {message}");
                // v0.11.0: post-auth error par socket zinda rakh kar
                // hamesha offline chip nahi — band karke reconnect.
                // Magar purana relay command_ack ko unknown kahe to
                // loop nahi: woh error nazar-andaz (relay deploy baad
                // mein ack chalega).
                if (code != "unknown_message_type" &&
                    code != "already_authenticated")
                {
                    try { _socket?.Abort(); } catch { }
                }
                break;
            }
            // "pong" is not expected; anything else is ignored.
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

    // ---- login halat (sirf status; password/hash kabhi nahi) ----

    private void SendCurrent(object payload)
    {
        var socket = _socket;
        if (socket is null || socket.State != WebSocketState.Open) return;
        _ = Task.Run(async () =>
        {
            try { await SendJsonAsync(socket, payload, CancellationToken.None); }
            catch { /* receive loop reports the disconnect */ }
        });
    }

    /// <summary>Login halat relay ko bhejo: connect/login/logout/STOP par.
    /// Sirf loggedIn/fresh/masked email/expiry — password ya hash kabhi nahi.</summary>
    public void SendLoginStatus(bool loggedIn, bool fresh,
        string maskedEmail, long expiresAtMs) =>
        SendCurrent(new
        {
            type = "login_status",
            loggedIn,
            fresh,
            maskedEmail = maskedEmail ?? "",
            expiresAt = expiresAtMs > 0 ? expiresAtMs : (long?)null,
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
        // Hadd: sab se purane hatao, memory bandhi rahe.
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

    private async Task SendJsonAsync(ClientWebSocket socket, object payload,
        CancellationToken ct, bool tryOnly = false)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonUtil.Options));
        if (bytes.Length > EnvelopeCrypto.MaxEnvelopeBytes)
        {
            _host.Security.AuthFailure(null,
                $"Relay par {bytes.Length} bytes ka message cap se bara tha, " +
                "socket bachane ke liye drop kar diya.");
            return;
        }
        // Lock intezar send timeout mein nahi gina jata (v0.9.7):
        // bari send ke peeche khara message pehle timeout par
        // poora socket abort kar deta tha. Intezar timeout par
        // socket nahi kaat-te, message mehfooz rehta hai.
        var sendLock = _sendLocks.GetValue(socket,
            _ => new SemaphoreSlim(1, 1));
        if (tryOnly)
        {
            if (!await sendLock.WaitAsync(0, ct)) return;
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
                    Interlocked.Exchange(ref _lastOutboundTicks,
                        DateTimeOffset.UtcNow.UtcTicks);
                }
                if (bytes.Length == 0)
                    await socket.SendAsync(bytes,
                        WebSocketMessageType.Text, true, sendCts.Token);
            }
            catch (OperationCanceledException)
                when (!ct.IsCancellationRequested)
            {
                LogRelay("relay.offline", false,
                    "Relay ko bhejna waqt par mukammal nahi hua — " +
                    "rabta kaat kar khud dobara jur raha hai, " +
                    "result mehfooz hai aur dobara bheja jayega.");
                try { socket.Abort(); } catch { }
                throw new TimeoutException(
                    "Relay ko bhejna waqt par mukammal nahi hua.");
            }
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
