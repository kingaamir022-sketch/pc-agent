using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Remote Help host client (team member ka laptop): relay se code
/// leta hai, help socket jorta hai, controller ka encrypted payload
/// khol kar consent screen ke liye tayyar karta hai, aur ijazat ke
/// baad encrypted command dispatcher ko deta hai. Control sirf
/// consent ke baad; band karna hamesha host ke haath mein hai.
/// </summary>
public sealed class RemoteHelpHostClient : IDisposable
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    private readonly AgentHost _host;
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _cts;
    private string? _code;
    private string? _sessionId;
    private string? _hostToken;
    private string _relayUrl = "";
    private int _generation;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public RemoteHelpHostClient(AgentHost host) => _host = host;

    /// <summary>Halat badli (page/banner refresh).</summary>
    public event Action? StateChanged;
    /// <summary>Controller join kar gaya aur payload khul gaya:
    /// ab consent screen dikhao.</summary>
    public event Action? ConsentRequested;

    public string StatusText { get; private set; } =
        "Remote Help band hai. Madad chahiye to code banayein.";

    public async Task<string> StartAsync(string relayUrl)
    {
        relayUrl = (relayUrl ?? "").Trim().TrimEnd('/');
        if (relayUrl.Length == 0)
            relayUrl = PcAgent.Core.AgentSettings.DefaultRelayUrl;
        if (_host.Stop.IsStopped)
            return "STOP mode ON hai. Pehle app se Dobara ON karein, " +
                   "phir code banayein.";
        await StopAsync("replaced_by_new_code", notifyRelay: true);
        _relayUrl = relayUrl;
        try
        {
            using var response = await Http.PostAsync(
                relayUrl + "/help",
                JsonBody(new
                {
                    hostDeviceId = _host.DeviceId,
                    hostName = _host.Settings.DeviceName,
                    appVersion = Core.AppVersion.Current,
                }));
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                return "Code nahi bana (relay jawab: " +
                       (int)response.StatusCode + "). Relay URL check " +
                       "karein aur internet dekhein.";
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            _sessionId = root.GetProperty("sessionId").GetString();
            _code = root.GetProperty("code").GetString();
            _hostToken = root.GetProperty("hostToken").GetString();
            var expires = DateTimeOffset.Parse(
                root.GetProperty("codeExpiresAt").GetString()!);
            _host.RemoteHelp.BeginWaiting(_sessionId!, _code!, expires);
            StatusText = "Code ban gaya hai. Yah code sirf usi shakhs " +
                         "ko dein jis par bharosa hai; us ke join " +
                         "karne par aap ki screen par ijazat mangi " +
                         "jayegi.";
            StateChanged?.Invoke();
            _cts = new CancellationTokenSource();
            var generation = ++_generation;
            _ = Task.Run(() => SocketLoopAsync(generation, _cts.Token));
            _ = Task.Run(() => ExpiryLoopAsync(_cts.Token));
            return StatusText;
        }
        catch (Exception ex)
        {
            StatusText = "Code nahi bana: " + ex.Message +
                         " Internet aur relay URL check karein.";
            StateChanged?.Invoke();
            return StatusText;
        }
    }

    private async Task SocketLoopAsync(int generation,
        CancellationToken ct)
    {
        try
        {
            _socket = new ClientWebSocket();
            var wsUrl = _relayUrl.StartsWith("https://",
                    StringComparison.OrdinalIgnoreCase)
                ? "wss://" + _relayUrl[8..]
                : "ws://" + _relayUrl.Replace("http://", "");
            await _socket.ConnectAsync(
                new Uri(wsUrl + "/device/ws"), ct);
            await SendJsonAsync(new
            {
                type = "help_auth",
                sessionId = _sessionId,
                hostToken = _hostToken,
            }, ct);
            _ = Task.Run(() => PingLoopAsync(ct), ct);
            var buffer = new byte[64 * 1024];
            while (!ct.IsCancellationRequested &&
                   _socket.State == WebSocketState.Open)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer, ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return;
                    message.Write(buffer, 0, result.Count);
                    if (message.Length > EnvelopeCrypto.MaxEnvelopeBytes)
                        return;
                } while (!result.EndOfMessage);
                await HandleMessageAsync(
                    Encoding.UTF8.GetString(message.ToArray()), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // Purani socket ka error naye session ko band na kare.
            if (generation == _generation &&
                _host.RemoteHelp.Session.State is
                RemoteHelpState.WaitingJoin or
                RemoteHelpState.ConsentPending or
                RemoteHelpState.Active)
            {
                StatusText = "Relay se rabta toot gaya: " + ex.Message +
                             " Session band kar diya gaya hai; naya " +
                             "code banayein.";
                _host.RemoteHelp.End("host_offline");
                StateChanged?.Invoke();
            }
        }
    }

    private async Task PingLoopAsync(CancellationToken ct)
    {
        long seq = 0;
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            try
            {
                await SendJsonAsync(
                    new { type = "ping", seq = ++seq }, ct);
            }
            catch { return; }
        }
    }

    private async Task ExpiryLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            var reason = _host.RemoteHelp.CheckExpiry();
            if (reason is null) continue;
            StatusText = reason switch
            {
                "code_expired" =>
                    "Code ka waqt khatam ho gaya. Naya code banayein.",
                "consent_expired" =>
                    "Ijazat ka waqt khatam ho gaya, session band hai.",
                "idle_timeout" =>
                    "Bohat der koi kaam nahi hua, session khud band " +
                    "ho gaya.",
                "session_timeout" =>
                    "Session ki zyada se zyada hadd khatam, session " +
                    "band hai.",
                _ => "Session band ho gaya: " + reason,
            };
            try
            {
                await SendJsonAsync(
                    new { type = "help_end", reason }, ct);
            }
            catch { }
            StateChanged?.Invoke();
            return;
        }
    }

    private Task HandleMessageAsync(string text,
        CancellationToken ct)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(text).RootElement.Clone(); }
        catch { return Task.CompletedTask; }
        var type = root.TryGetProperty("type", out var t)
            ? t.GetString() : null;
        switch (type)
        {
            case "help_join":
                StatusText = "Koi join kar raha hai; ijazat ki screen " +
                             "aa rahi hai. Naam aur tasdeeqi nishan " +
                             "check karke hi ijazat dein.";
                StateChanged?.Invoke();
                break;
            case "help_payload":
            {
                if (_code is null ||
                    !root.TryGetProperty("payload", out var payloadEl))
                    break;
                PairingPayloadWire? wire;
                try
                {
                    wire = payloadEl.Deserialize<PairingPayloadWire>(
                        JsonUtil.Options);
                }
                catch { break; }
                if (wire is null) break;
                var accepted = _host.RemoteHelp.AcceptPayload(
                    _code, wire, _host.Dispatcher, _host.DeviceId);
                if (accepted)
                {
                    StatusText = _host.RemoteHelp.Session
                        .ControllerName +
                        " ijazat mang raha hai. Screen par saaf " +
                        "likha hai woh kya kar sakega.";
                    ConsentRequested?.Invoke();
                }
                else
                {
                    StatusText = "Join ki koshish sahi nahi thi, " +
                                 "reject kar di gayi. Koi control " +
                                 "nahi mila.";
                }
                StateChanged?.Invoke();
                break;
            }
            case "help_command":
            {
                if (!root.TryGetProperty("envelope", out var envEl))
                    break;
                var envelopeText = envEl.GetRawText();
                // Receive loop na rukay: command alag chalao.
                _ = Task.Run(async () =>
                {
                    var resultJson = await _host.RemoteHelp
                        .HandleEnvelopeJsonAsync(envelopeText,
                            CancellationToken.None);
                    if (resultJson is not null)
                    {
                        try
                        {
                            await SendJsonAsync(new
                            {
                                type = "help_result",
                                envelope = JsonDocument.Parse(resultJson)
                                    .RootElement,
                            }, CancellationToken.None);
                        }
                        catch { /* rabta toota to session band hoga */ }
                    }
                    StateChanged?.Invoke();
                }, ct);
                break;
            }
            case "help_ended":
            {
                var reason = root.TryGetProperty("reason", out var r)
                    ? r.GetString() ?? "ended" : "ended";
                _host.RemoteHelp.End(reason);
                StatusText = "Session band ho gaya (" + reason + ").";
                StateChanged?.Invoke();
                break;
            }
            case "error":
            {
                var message = root.TryGetProperty("message", out var m)
                    ? m.GetString() : "relay error";
                StatusText = "Relay ne mana kiya: " + message;
                StateChanged?.Invoke();
                break;
            }
        }
        return Task.CompletedTask;
    }

    public async Task<bool> GrantConsentAsync()
    {
        if (!_host.RemoteHelp.GrantConsent()) return false;
        _code = null;
        StatusText = _host.RemoteHelp.Session.ControllerName +
                     " ko ijazat mil gayi hai. Upar banner nazar " +
                     "ayega; \"Band karo\" se kabhi bhi band kar " +
                     "sakte hain.";
        try
        {
            await SendJsonAsync(
                new { type = "help_consent", decision = "allow" },
                CancellationToken.None);
        }
        catch { }
        StateChanged?.Invoke();
        return true;
    }

    public async Task<bool> RejectConsentAsync()
    {
        if (!_host.RemoteHelp.RejectConsent()) return false;
        _code = null;
        StatusText = "Ijazat nahi di gayi. Koi control nahi mila, " +
                     "session band hai.";
        try
        {
            await SendJsonAsync(
                new { type = "help_consent", decision = "reject" },
                CancellationToken.None);
        }
        catch { }
        StateChanged?.Invoke();
        return true;
    }

    public async Task StopAsync(string reason = "host_stop",
        bool notifyRelay = true)
    {
        // Purane socket/expiry loop ke late error naye session ko
        // band na karein.
        _generation++;
        var wasLive = _host.RemoteHelp.Session.State is
            RemoteHelpState.WaitingJoin or
            RemoteHelpState.ConsentPending or RemoteHelpState.Active;
        _host.RemoteHelp.End(reason);
        _code = null;
        if (notifyRelay && _socket is { State: WebSocketState.Open })
        {
            try
            {
                await SendJsonAsync(new { type = "help_end", reason },
                    CancellationToken.None);
            }
            catch { }
        }
        try { _cts?.Cancel(); } catch { }
        try { _socket?.Abort(); } catch { }
        _socket?.Dispose();
        _socket = null;
        if (wasLive)
        {
            StatusText = "Remote Help band kar diya gaya hai. Ab " +
                         "koi aap ke laptop ko control nahi kar raha.";
            StateChanged?.Invoke();
        }
    }

    private async Task SendJsonAsync(object payload,
        CancellationToken ct)
    {
        var socket = _socket;
        if (socket is null || socket.State != WebSocketState.Open)
            throw new InvalidOperationException("help socket band hai");
        var bytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(payload, JsonUtil.Options));
        await _sendLock.WaitAsync(ct);
        try
        {
            await socket.SendAsync(bytes,
                WebSocketMessageType.Text, true, ct);
        }
        finally { _sendLock.Release(); }
    }

    internal static StringContent JsonBody(object body) => new(
        JsonSerializer.Serialize(body, JsonUtil.Options),
        Encoding.UTF8, "application/json");

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _socket?.Abort(); } catch { }
        _socket?.Dispose();
    }
}

/// <summary>
/// Remote Help controller client (Aamir ka PC): host ke code se
/// join, encrypted session secret bhejo, host ki ijazat ka intezar,
/// phir encrypted command. Ijazat se pehle command bhejna relay bhi
/// rokta hai aur host app bhi.
/// </summary>
public sealed class RemoteHelpControllerClient
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(40),
    };

    private string _relayUrl = "";
    private string? _sessionId;
    private string? _controllerToken;
    private string? _hostDeviceId;
    private byte[]? _secret;

    public string State { get; private set; } = "idle";
    public string HostName { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public string StatusText { get; private set; } =
        "Team member se code le kar yahan likhein.";
    public bool IsActive => State == "active";

    public async Task<string> JoinAsync(string relayUrl, string code,
        string controllerName, string controllerDeviceName)
    {
        _relayUrl = (relayUrl ?? "").Trim().TrimEnd('/');
        if (_relayUrl.Length == 0)
            _relayUrl = PcAgent.Core.AgentSettings.DefaultRelayUrl;
        if (!PairingSession.IsValidCode(code))
            return "Code sahi nahi lagta. Host se code dobara check " +
                   "karein (masalan ABCD-EFGH).";
        try
        {
            using var joinResponse = await Http.PostAsync(
                _relayUrl + "/help/join",
                RemoteHelpHostClient.JsonBody(new
                {
                    code = PairingSession.FormatCode(code),
                    controllerName,
                    controllerDeviceName,
                }));
            var joinBody = await joinResponse.Content
                .ReadAsStringAsync();
            if (!joinResponse.IsSuccessStatusCode)
                return "Join nahi hua: " + ErrorText(joinBody) +
                       " Code 10 minute valid aur ek dafa ka hota hai.";
            using var doc = JsonDocument.Parse(joinBody);
            var root = doc.RootElement;
            _sessionId = root.GetProperty("sessionId").GetString();
            _controllerToken =
                root.GetProperty("controllerToken").GetString();
            _hostDeviceId = root.GetProperty("hostDeviceId").GetString();
            HostName = root.TryGetProperty("hostName", out var hn)
                ? hn.GetString() ?? "" : "";
            _secret = RandomNumberGenerator.GetBytes(32);
            Fingerprint = RemoteHelpCrypto.Fingerprint(
                _secret, _sessionId!);
            var payload = RemoteHelpCrypto.EncryptPayload(code,
                new RemoteHelpPayloadData
                {
                    ControllerName = controllerName,
                    ControllerDeviceName = controllerDeviceName,
                    SessionId = _sessionId!,
                    SharedSecret = Convert.ToBase64String(_secret),
                });
            using var payloadRequest = new HttpRequestMessage(
                HttpMethod.Post,
                _relayUrl + "/help/" + _sessionId + "/payload")
            {
                Content = RemoteHelpHostClient.JsonBody(
                    new { payload }),
            };
            payloadRequest.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _controllerToken);
            using var payloadResponse =
                await Http.SendAsync(payloadRequest);
            if (!payloadResponse.IsSuccessStatusCode)
            {
                var text = await payloadResponse.Content
                    .ReadAsStringAsync();
                return "Host laptop tak payload nahi gaya: " +
                       ErrorText(text) +
                       " Host ko app khula rakhne ko kahein; naya " +
                       "code le kar dobara join karein.";
            }
            State = "consent_pending";
            StatusText = HostName + " ki screen par ijazat mangi gayi " +
                         "hai. Tasdeeqi nishan " + Fingerprint +
                         " phone par mila lein; host \"Ijazat do\" " +
                         "dabaye to control milega.";
            return StatusText;
        }
        catch (Exception ex)
        {
            return "Join nahi hua: " + ex.Message;
        }
    }

    public async Task<string> PollStateAsync()
    {
        if (_sessionId is null || _controllerToken is null)
            return StatusText;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                _relayUrl + "/help/" + _sessionId);
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _controllerToken);
            using var response = await Http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                StatusText = "Halat nahi mili: " + ErrorText(body);
                return StatusText;
            }
            using var doc = JsonDocument.Parse(body);
            State = doc.RootElement.GetProperty("state").GetString()
                    ?? State;
            StatusText = State switch
            {
                "active" => HostName + " ne ijazat de di hai. Ab " +
                            "screen dekh kar kaam karein; host ke " +
                            "laptop par banner nazar aa raha hoga.",
                "consent_pending" =>
                    "Host ki ijazat ka intezar hai. Tasdeeqi nishan " +
                    Fingerprint + " mila lein.",
                "rejected" =>
                    "Host ne ijazat nahi di. Koi control nahi mila.",
                "ended" => "Session band ho gaya hai.",
                "expired" =>
                    "Waqt khatam ho gaya. Host se naya code lein.",
                _ => "Halat: " + State,
            };
            return StatusText;
        }
        catch (Exception ex)
        {
            StatusText = "Halat check nahi hui: " + ex.Message;
            return StatusText;
        }
    }

    /// <summary>Encrypted command bhejo aur result lo. Sensitive/
    /// admin kaam par host apne laptop par ijazat dega; jawab mein
    /// approval_required aye to host se baat karein.</summary>
    public async Task<ResultObj> SendCommandAsync(string type,
        JsonObject? parameters = null, bool approved = false,
        int timeoutSec = 60)
    {
        if (_sessionId is null || _controllerToken is null ||
            _hostDeviceId is null || _secret is null)
            return ResultObj.Failure("", ErrorCodes.RemoteHelpNotActive,
                "Remote Help session nahi hai. Pehle join karein.");
        var commandId = Guid.NewGuid().ToString();
        var p = parameters ?? new JsonObject();
        p["helpSessionId"] = _sessionId;
        var command = new CommandObj
        {
            Id = commandId,
            Type = type,
            Params = JsonDocument.Parse(p.ToJsonString())
                .RootElement.Clone(),
            Approved = approved,
            Origin = CommandOrigins.RemoteHelp,
            TimeoutMs = Math.Clamp(timeoutSec, 1, 300) * 1000,
        };
        var envelope = EnvelopeCrypto.Encrypt("command", commandId,
            _hostDeviceId,
            JsonSerializer.Serialize(command, JsonUtil.Options),
            _secret, origin: CommandOrigins.RemoteHelp);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                _relayUrl + "/help/" + _sessionId + "/commands")
            {
                Content = RemoteHelpHostClient.JsonBody(new
                {
                    envelope = JsonDocument.Parse(
                        EnvelopeCrypto.Serialize(envelope)).RootElement,
                }),
            };
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _controllerToken);
            using var response = await Http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                return ResultObj.Failure(commandId,
                    ErrorCodes.RemoteHelpNotActive,
                    "Command nahi gaya: " + ErrorText(body));
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("envelope", out var envEl))
                return DecryptResult(envEl.GetRawText(), commandId);
            // Pending: result poll karo.
            var deadline = DateTimeOffset.UtcNow.AddSeconds(
                Math.Clamp(timeoutSec, 1, 300) + 30);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(500);
                using var poll = new HttpRequestMessage(HttpMethod.Get,
                    _relayUrl + "/help/" + _sessionId + "/results/" +
                    commandId);
                poll.Headers.Authorization =
                    new AuthenticationHeaderValue(
                        "Bearer", _controllerToken);
                using var pollResponse = await Http.SendAsync(poll);
                if (!pollResponse.IsSuccessStatusCode) continue;
                var pollBody = await pollResponse.Content
                    .ReadAsStringAsync();
                using var pollDoc = JsonDocument.Parse(pollBody);
                if (pollDoc.RootElement.TryGetProperty("status",
                        out var st) && st.GetString() == "done" &&
                    pollDoc.RootElement.TryGetProperty("envelope",
                        out var resultEnv))
                    return DecryptResult(resultEnv.GetRawText(),
                        commandId);
            }
            return ResultObj.Failure(commandId, ErrorCodes.Timeout,
                "Command ka jawab nahi aya. Host ne session band " +
                "kar diya ho sakta hai; badalne wala kaam andha " +
                "dobara na bhejein.");
        }
        catch (Exception ex)
        {
            return ResultObj.Failure(commandId, ErrorCodes.OsError,
                "Command nahi gaya: " + ex.Message);
        }
    }

    private ResultObj DecryptResult(string envelopeJson, string id)
    {
        var envelope = EnvelopeCrypto.Deserialize(envelopeJson);
        var plaintext = EnvelopeCrypto.Decrypt(envelope, _secret!);
        return JsonSerializer.Deserialize<ResultObj>(
                   plaintext, JsonUtil.Options)
               ?? ResultObj.Failure(id, ErrorCodes.Internal,
                   "Result khali aya.");
    }

    public async Task<string> EndAsync(string reason = "controller_end")
    {
        if (_sessionId is null || _controllerToken is null)
            return "Session pehle se band hai.";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                _relayUrl + "/help/" + _sessionId + "/end")
            {
                Content = RemoteHelpHostClient.JsonBody(new { reason }),
            };
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _controllerToken);
            using var response = await Http.SendAsync(request);
            State = "ended";
            if (_secret is not null)
                CryptographicOperations.ZeroMemory(_secret);
            _secret = null;
            StatusText = "Session band kar diya gaya hai. Host ke " +
                         "laptop par banner bhi band ho jayega.";
            return StatusText;
        }
        catch (Exception ex)
        {
            return "Session band karne mein masla: " + ex.Message +
                   " Host apne laptop se bhi kabhi bhi band kar " +
                   "sakta hai.";
        }
    }

    private static string ErrorText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var message))
                return message.GetString() ?? body;
        }
        catch { }
        return body.Length <= 200 ? body : body[..200];
    }
}
