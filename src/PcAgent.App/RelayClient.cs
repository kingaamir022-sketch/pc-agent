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
/// - heartbeat {type:"ping"} every 5 s, relay {type:"pong"} jawab
///   deta hai; 20 s tak koi jawab/message na aye to rabta mara hua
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
/// Auto-reconnect fast: 0.25s -> 10s backoff, reset after a healthy
/// connection. Sends are fragmented into 64 KiB frames; an oversize
/// payload is dropped with a log entry instead of killing the socket.
/// Message cap 12 MiB.
/// </summary>
public sealed class RelayClient : IDisposable
{
    private readonly AgentHost _host;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private CancellationTokenSource? _cts;
    private ClientWebSocket? _socket;
    private string? _pendingClaimCode;
    private bool _everAuthed;
    private int _generation;
    private int _queuedCommands;
    private long _lastInboundTicks;
    // Ack na mila result: commandId -> (envelopeJson, bhejne ka waqt).
    // Screenshot jaisi bari reply flap mein zaya na ho.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<
        string, (string Json, DateTimeOffset At)> _unackedResults = new();
    private Task _commandChain = Task.CompletedTask;
    private readonly object _commandChainLock = new();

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
        var generation = Interlocked.Increment(ref _generation);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => RunLoopAsync(token, generation));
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

    private async Task RunLoopAsync(CancellationToken ct,
        int generation)
    {
        // Fast reconnect: live, the socket flapped and a 1s->60s backoff
        // made every command feel slow (device_offline, retry seconds
        // later). Start at 250 ms, cap at 10 s, reset after a connection
        // that authenticated or lived a while.
        int backoffMs = 250;
        while (!ct.IsCancellationRequested)
        {
            var started = DateTimeOffset.UtcNow;
            bool authedBefore = _everAuthed;
            int? closeCode = null;
            try
            {
                closeCode = await ConnectOnceAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (generation == Volatile.Read(ref _generation))
                    SetStatus(false,
                        "Relay connect fail: " + ex.Message);
            }
            if (ct.IsCancellationRequested) break;
            if (_pendingClaimCode is not null && _host.IsPaired)
                _pendingClaimCode = null;
            // Backoff sirf tab reset jab rabta auth ke saath dair
            // chala ho; har 21s par tootne wala rabta 250ms par
            // hamesha takrata rehta tha (auth rate-limit bhi).
            bool healthy = _everAuthed
                && DateTimeOffset.UtcNow - started > TimeSpan.FromSeconds(60);
            if (healthy) backoffMs = 250;
            // 4000 = doosri copy ne jagah le li: foran wapas takrane
            // ki bajaye thoda ruko, warna do copyan ek doosri ko
            // kaat-ti rehti hain aur device flap karta rehta hai.
            int waitMs = closeCode == 4000 ? 20_000 : backoffMs;
            try { await Task.Delay(waitMs, ct); }
            catch (OperationCanceledException) { break; }
            backoffMs = Math.Min(10_000, backoffMs * 2);
        }
        if (generation == Volatile.Read(ref _generation))
            SetStatus(false, "Relay band hai (off)");
    }

    private async Task<int?> ConnectOnceAsync(CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        // Protocol-level ping keeps NAT/relay from dropping an idle socket.
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
        _socket = socket;
        SetStatus(false, "Relay se connect ho raha hai...");
        // Band internet/blackhole par hamesha atka na rahe:
        // connect ki 15 second hadd, phir backoff/reconnect.
        using (var connectCts =
            CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(TimeSpan.FromSeconds(15));
            await socket.ConnectAsync(RelayWsUri(), connectCts.Token);
        }

        if (_pendingClaimCode is not null)
        {
            await SendJsonAsync(socket, new
            {
                type = "claim",
                code = PairingSession.FormatCode(_pendingClaimCode),
                deviceId = _host.DeviceId,
                deviceName = _host.Settings.DeviceName,
                appVersion = AppVersion.Current,
            }, ct);
        }
        else if (_host.DeviceToken is not null)
        {
            await SendJsonAsync(socket, new
            {
                type = "auth",
                deviceId = _host.DeviceId,
                deviceToken = _host.DeviceToken,
            }, ct);
        }
        else
        {
            SetStatus(false, "Pairing code ka intezar hai");
            return null; // nothing to authenticate with yet
        }

        Interlocked.Exchange(ref _lastInboundTicks,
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
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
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
            return await ReceiveLoopAsync(socket, conn, ct);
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
            SetStatus(false, "Relay disconnect ho gaya, dobara try hoga");
        }
    }

    private sealed class ConnState { public volatile bool Authed; }

    private async Task HeartbeatAsync(ClientWebSocket socket, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                // Pong/message 20s se nahi aya: rabta mara hua hai
                // (half-open). Khud band karo taake reconnect ho —
                // warna app online, relay offline, command fail.
                var last = new DateTimeOffset(
                    Interlocked.Read(ref _lastInboundTicks), TimeSpan.Zero);
                if (DateTimeOffset.UtcNow - last > TimeSpan.FromSeconds(20))
                {
                    try { socket.Abort(); } catch { }
                    return;
                }
                // Ping bari result-send ke peeche queue na ho: lock
                // busy ho to is dafa chhor do, agla ping 5s baad hai.
                await SendJsonAsync(socket, new { type = "ping" }, ct,
                    tryOnly: true);
            }
        }
        catch { /* receive loop reports the disconnect */ }
    }

    private async Task<int?> ReceiveLoopAsync(ClientWebSocket socket,
        ConnState conn, CancellationToken ct)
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
            await HandleMessageAsync(socket, conn, text, ct);
        }
        return null;
    }

    private async Task HandleMessageAsync(ClientWebSocket socket, ConnState conn, string text, CancellationToken ct)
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
                SetStatus(true, "Relay connected — pairing payload ka intezar hai");
                _host.SendLoginStatusToRelay();
                break;
            }
            case "auth_ok":
                _everAuthed = true;
                conn.Authed = true;
                SetStatus(true, "Relay connected — online hai");
                _host.SendLoginStatusToRelay();
                _ = ResendUnackedAsync(socket, ct);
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
                    SetStatus(true, "Pair ho gaya — relay online hai");
                }
                break;
            }
            case "command":
            {
                if (!root.TryGetProperty("envelope", out var envEl)) break;
                var envelopeText = envEl.GetRawText();
                // Do not block the receive loop on a long command (that
                // starved heartbeats and flapped the socket live). Queue
                // commands in order on a chain; receive/ping keep flowing.
                if (Interlocked.Increment(ref _queuedCommands) > 32)
                {
                    Interlocked.Decrement(ref _queuedCommands);
                    _host.Security.AuthFailure(null,
                        "Relay command queue bhar gayi, naya command " +
                        "chhor diya (dobara bhejein).");
                    break;
                }
                lock (_commandChainLock)
                {
                    var previous = _commandChain;
                    _commandChain = Task.Run(async () =>
                    {
                        try { await previous; } catch { }
                        try
                        {
                            var resultJson = await _host.HandleEnvelopeJsonAsync(
                                envelopeText, sourceIp: null, ct);
                            if (resultJson is not null)
                            {
                                // Ack milne tak sambhalo: rabta beech
                                // mein toote to reconnect par dobara
                                // jayega (screenshot zaya nahi).
                                var resultId = EnvelopeId(resultJson);
                                if (resultId is not null)
                                {
                                    _unackedResults[resultId] =
                                        (resultJson, DateTimeOffset.UtcNow);
                                    PruneUnacked();
                                }
                                await SendJsonAsync(socket, new
                                {
                                    type = "result",
                                    envelope = JsonDocument.Parse(resultJson).RootElement,
                                }, ct);
                            }
                        }
                        catch (Exception ex)
                        {
                            // Result na jaye to log lazmi: khamoshi
                            // se amal dobara honay ka khatra hai.
                            _host.Security.Record("result_send_failed",
                                "medium", null, null,
                                "Command ka result relay ko nahi gaya: " +
                                ex.GetType().Name);
                        }
                        finally
                        {
                            Interlocked.Decrement(
                                ref _queuedCommands);
                        }
                    }, ct);
                }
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
                SetStatus(false, $"Relay error ({code}): {message}");
                break;
            }
            // "pong" is not expected; anything else is ignored.
        }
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

    private async Task ResendUnackedAsync(ClientWebSocket socket,
        CancellationToken ct)
    {
        PruneUnacked();
        foreach (var kv in _unackedResults.OrderBy(kv => kv.Value.At))
        {
            try
            {
                await SendJsonAsync(socket, new
                {
                    type = "result",
                    envelope = JsonDocument.Parse(kv.Value.Json).RootElement,
                }, ct);
            }
            catch { return; } // rabta phir gaya, agli dafa phir try
        }
    }

    private async Task SendJsonAsync(ClientWebSocket socket, object payload,
        CancellationToken ct, bool tryOnly = false)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonUtil.Options));
        if (bytes.Length > EnvelopeCrypto.MaxEnvelopeBytes)
        {
            // Never let one oversize result kill the socket: drop + log.
            _host.Security.AuthFailure(null,
                $"Relay par {bytes.Length} bytes ka message cap se bara tha, " +
                "socket bachane ke liye drop kar diya.");
            return;
        }
        using var sendCts =
            CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Bari reply (screenshot) ko size ke hisaab se waqt do:
        // pehle har send ki 20s hadd thi, slow uplink par bari
        // reply beech mein kat kar poora socket gira deti thi.
        var timeoutSec = Math.Min(120,
            20 + bytes.Length / (64 * 1024) * 2);
        sendCts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        if (tryOnly)
        {
            if (!await _sendLock.WaitAsync(0, sendCts.Token)) return;
        }
        else
        {
            await _sendLock.WaitAsync(sendCts.Token);
        }
        try
        {
            // Fragment large messages into 64 KiB frames: one giant frame
            // was dropped/flapped by the path live (screenshot result).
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
                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, sendCts.Token);
        }
        catch (OperationCanceledException)
            when (!ct.IsCancellationRequested)
        {
            // Send phans gaya: socket band, reconnect hoga —
            // send-lock hamesha band nahi rahega.
            try { socket.Abort(); } catch { }
            throw new TimeoutException(
                "Relay ko bhejna waqt par mukammal nahi hua.");
        }
        finally { _sendLock.Release(); }
    }

    private static string? Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    public void Dispose() => Stop();
}
