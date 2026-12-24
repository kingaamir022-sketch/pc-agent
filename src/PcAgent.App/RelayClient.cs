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
/// - heartbeat {type:"ping"} every 10 s + WS protocol keepalive 10 s
///   (30 s was too slow live: NAT/relay dropped the idle socket)
/// - relay->device: {type:"command", envelope}, {type:"pairing_payload", payload},
///   {type:"otp_sent"}, {type:"otp_session", session}, {type:"otp_error"},
///   {type:"otp_session_revoked"}
/// - device->relay: {type:"result", envelope},
///   {type:"hello", envelope, helloSignature} (hello envelope kind "result"),
///   {type:"otp_email_register", email} (set locally in app only),
///   {type:"otp_request"}, {type:"otp_verify", code} (app UI only),
///   {type:"otp_session_revoke"}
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
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    /// <summary>Claim a pairing code the user typed (relay flow).</summary>
    public void ClaimWithCode(string code)
    {
        _pendingClaimCode = PairingCrypto.NormalizeCode(code);
        Start();
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _socket?.Abort(); } catch { }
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

    private async Task RunLoopAsync(CancellationToken ct)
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
            try
            {
                await ConnectOnceAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                SetStatus(false, "Relay connect fail: " + ex.Message);
            }
            if (ct.IsCancellationRequested) break;
            // A failed claim must not retry the same burned code forever.
            if (_pendingClaimCode is not null && _host.IsPaired) _pendingClaimCode = null;
            bool healthy = (_everAuthed && !authedBefore)
                || DateTimeOffset.UtcNow - started > TimeSpan.FromSeconds(20);
            if (healthy) backoffMs = 250;
            try { await Task.Delay(backoffMs, ct); }
            catch (OperationCanceledException) { break; }
            backoffMs = Math.Min(10_000, backoffMs * 2);
        }
        SetStatus(false, "Relay band hai (off)");
    }

    private async Task ConnectOnceAsync(CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        // Protocol-level ping keeps NAT/relay from dropping an idle socket.
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
        _socket = socket;
        SetStatus(false, "Relay se connect ho raha hai...");
        await socket.ConnectAsync(RelayWsUri(), ct);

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
            return; // nothing to authenticate with yet
        }

        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ = HeartbeatAsync(socket, heartbeatCts.Token);
        try
        {
            await ReceiveLoopAsync(socket, ct);
        }
        finally
        {
            heartbeatCts.Cancel();
            SetStatus(false, "Relay disconnect ho gaya, dobara try hoga");
        }
    }

    private async Task HeartbeatAsync(ClientWebSocket socket, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                await SendJsonAsync(socket, new { type = "ping" }, ct);
            }
        }
        catch { /* receive loop reports the disconnect */ }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken ct)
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
                    return;
                ms.Write(buffer, 0, result.Count);
                if (ms.Length > EnvelopeCrypto.MaxEnvelopeBytes)
                {
                    _host.Security.AuthFailure(null, "Relay se 12 MiB se bara message aya, reject.");
                    return;
                }
            } while (!result.EndOfMessage);

            var text = Encoding.UTF8.GetString(ms.ToArray());
            await HandleMessageAsync(socket, text, ct);
        }
    }

    private async Task HandleMessageAsync(ClientWebSocket socket, string text, CancellationToken ct)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(text).RootElement.Clone(); }
        catch { return; }
        var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        switch (type)
        {
            case "claim_ok":
            {
                var token = root.TryGetProperty("deviceToken", out var dt)
                    ? dt.GetString() : null;
                if (!string.IsNullOrEmpty(token)) _host.StoreDeviceToken(token);
                _everAuthed = true;
                _pendingClaimCode = null;
                SetStatus(true, "Relay connected — pairing payload ka intezar hai");
                RegisterOtpEmail();
                break;
            }
            case "auth_ok":
                _everAuthed = true;
                SetStatus(true, "Relay connected — online hai");
                RegisterOtpEmail();
                break;
            case "otp_sent":
            {
                var masked = root.TryGetProperty("maskedEmail", out var me)
                    ? me.GetString() : "";
                _host.OnRelayOtpMessage(
                    $"OTP email ({masked}) par bhej diya hai. Code app ki OTP " +
                    "screen mein likhein — chat mein kabhi nahi.", isError: false);
                break;
            }
            case "otp_session":
            {
                if (root.TryGetProperty("session", out var sess) &&
                    sess.ValueKind == JsonValueKind.Object)
                {
                    DateTimeOffset ParseMs(string name) =>
                        sess.TryGetProperty(name, out var v) &&
                        v.ValueKind == JsonValueKind.Number
                            ? DateTimeOffset.FromUnixTimeMilliseconds(v.GetInt64())
                            : DateTimeOffset.UtcNow;
                    var masked = sess.TryGetProperty("maskedEmail", out var me2)
                        ? me2.GetString() ?? "" : "";
                    _host.ApplyRelayOtpSession(null,
                        ParseMs("verifiedAtMs") == DateTimeOffset.UnixEpoch
                            ? DateTimeOffset.UtcNow : ParseMs("verifiedAtMs"),
                        ParseMs("expiresAtMs"), ParseMs("freshUntilMs"), masked);
                }
                break;
            }
            case "otp_error":
            {
                var message = root.TryGetProperty("message", out var om)
                    ? om.GetString() ?? "OTP error." : "OTP error.";
                _host.OnRelayOtpMessage(message, isError: true);
                break;
            }
            case "otp_session_revoked":
                // Explicit revoke = logout: pause running tasks.
                _host.Tasks.PauseActive("session_revoked");
                _host.OtpSession.Revoke();
                _host.OnRelayOtpMessage(
                    "OTP session band kar diya gaya hai.", isError: false);
                break;
            case "otp_email_register":
                // Relay acknowledgement; nothing to do.
                break;
            case "pairing_payload":
            {
                if (!root.TryGetProperty("payload", out var payloadEl)) break;
                var wire = payloadEl.Deserialize<PairingPayloadWire>(JsonUtil.Options);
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
                                await SendJsonAsync(socket, new
                                {
                                    type = "result",
                                    envelope = JsonDocument.Parse(resultJson).RootElement,
                                }, ct);
                            }
                        }
                        catch { /* socket loss is reported by the receive loop */ }
                    }, ct);
                }
                break;
            }
            case "error":
            {
                var code = root.TryGetProperty("code", out var c) ? c.GetString() : "?";
                var message = root.TryGetProperty("message", out var m) ? m.GetString() : "";
                _host.Security.AuthFailure(null,
                    $"Relay error {code}: {message}");
                SetStatus(false, $"Relay error ({code}): {message}");
                break;
            }
            // "pong" is not expected; anything else is ignored.
        }
    }

    // ---- OTP session (app UI only; code never travels via chat) ----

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

    /// <summary>Register the locally-set OTP email with the relay.</summary>
    public void RegisterOtpEmail() =>
        SendCurrent(new { type = "otp_email_register", email = _host.Settings.OtpEmail });

    public void RequestOtp() => SendCurrent(new { type = "otp_request" });

    /// <summary>Called only from the app OTP screen with the emailed code.</summary>
    public void VerifyOtp(string code) =>
        SendCurrent(new { type = "otp_verify", code = (code ?? "").Trim() });

    public void RevokeOtpSession() =>
        SendCurrent(new { type = "otp_session_revoke" });

    private async Task SendJsonAsync(ClientWebSocket socket, object payload, CancellationToken ct)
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
        await _sendLock.WaitAsync(ct);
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
                    WebSocketMessageType.Text, last, ct);
            }
            if (bytes.Length == 0)
                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
        }
        finally { _sendLock.Release(); }
    }

    public void Dispose() => Stop();
}
