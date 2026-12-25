using System.Net;
using System.Text;
using System.Text.Json;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Loopback-only HTTP transport (PROTOCOL.md section 7):
/// GET /status, POST /command {envelope}, POST /pair {code, payload},
/// GET /login-status (loggedIn/fresh/maskedEmail — password kabhi nahi).
/// POST /login aur /login/setup (aur har /login/*) refused hain:
/// Gmail+password sirf is PC par app UI mein likha jata hai, kisi
/// transport/chat se kabhi nahi.
/// Binds 127.0.0.1:47821 only — never reachable from the network.
/// Direct pairing ordering (controller alignment): the app generates and
/// displays a code, the user gives it to Muse, the controller POSTs
/// {code, payload} where payload is the section-1 encrypted pairing payload;
/// we decrypt with the code, store the secret, reply
/// {envelope: hello envelope, helloSignature}.
/// </summary>
public sealed class LoopbackServer : IDisposable
{
    public const int Port = 47821;
    private readonly AgentHost _host;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly SemaphoreSlim _handlers = new(16, 16);
    public bool IsListening => _listener is { IsListening: true };
    public string StatusText { get; private set; } =
        "Loopback band hai";

    public LoopbackServer(AgentHost host) => _host = host;

    public void Start()
    {
        if (IsListening) return;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Close(); } catch { }
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => StartWithRetryAsync(token), token);
    }

    /// <summary>Port bandha ho to khamosh dead nahi: har 10 second
    /// dobara try, halat StatusText mein saaf (v0.5.3 audit).</summary>
    private async Task StartWithRetryAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
                _listener.Start();
                StatusText = "Loopback chal raha hai";
                await LoopAsync(_listener, ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                StatusText = "Loopback port bandha hai, dobara " +
                    "try ho raha hai (" + ex.GetType().Name + ")";
                _host.Security.Record("loopback_unavailable",
                    "medium", null, null, StatusText);
            }
            try { _listener?.Close(); } catch { }
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task LoopAsync(HttpListener listener,
        CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                // Ek exception par loop hamesha band nahi: upar
                // retry wala hissa listener dobara banayega.
                throw new InvalidOperationException(
                    "Loopback listener ruk gaya: " +
                    ex.GetType().Name, ex);
            }
            _ = Task.Run(async () =>
            {
                if (!await _handlers.WaitAsync(
                        TimeSpan.FromSeconds(5)))
                {
                    try
                    {
                        await RespondErrorAsync(context, 503,
                            "busy");
                    }
                    catch { }
                    return;
                }
                try { await HandleAsync(context); }
                finally { _handlers.Release(); }
            });
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var sourceIp = request.RemoteEndPoint?.Address.ToString();
        try
        {
            var path = request.Url?.AbsolutePath ?? "/";
            if (request.HttpMethod == "GET" && path == "/status")
            {
                await RespondJsonAsync(context, 200, new
                {
                    app = "PcAgent",
                    version = AppVersion.Current,
                    paired = _host.IsPaired,
                    stopped = _host.Stop.IsStopped,
                    loginConfigured = _host.Login.IsConfigured,
                    loggedIn = _host.LoginSnapshot().LoggedIn,
                });
                return;
            }
            if (request.HttpMethod == "GET" && path == "/login-status")
            {
                var (loggedIn, fresh, maskedEmail, remainingSec) =
                    _host.LoginSnapshot();
                await RespondJsonAsync(context, 200, new
                {
                    configured = _host.Login.IsConfigured,
                    loggedIn,
                    fresh,
                    maskedEmail,
                    remainingSec,
                });
                return;
            }
            if (request.HttpMethod == "POST" &&
                (path == "/login" || path.StartsWith("/login/")))
            {
                // Password sirf app UI mein: loopback se login/setup/reset
                // sab refused, koshish security log mein record hoti hai.
                _host.Security.Record("login_local_only", "high", sourceIp,
                    null, "Loopback par login ki koshish hui (" + path +
                    "); mana kar diya (password sirf app UI mein).");
                await RespondJsonAsync(context, 403, new
                {
                    error = "login_local_only",
                    message = "Login sirf PC par app mein hota hai. " +
                              "Password chat/command mein kabhi nahi bhejna.",
                });
                return;
            }
            if (request.HttpMethod == "POST" && path == "/command")
            {
                var body = await ReadBodyAsync(request);
                if (body is null) { await RespondErrorAsync(context, 413, "too_large"); return; }
                var envelopeJson = ExtractEnvelopeJson(body);
                if (envelopeJson is null)
                {
                    _host.Security.AuthFailure(sourceIp, "Loopback /command par ghalat envelope aya.");
                    await RespondErrorAsync(context, 400, ErrorCodes.InvalidCommand);
                    return;
                }
                var resultJson = await _host.HandleEnvelopeJsonAsync(
                    envelopeJson, sourceIp, CancellationToken.None);
                if (resultJson is null)
                {
                    await RespondErrorAsync(context, 401, "auth_failed");
                    return;
                }
                await RespondRawAsync(context, 200,
                    "{\"envelope\":" + resultJson + "}");
                return;
            }
            if (request.HttpMethod == "POST" && path == "/pair")
            {
                var body = await ReadBodyAsync(request);
                if (body is null) { await RespondErrorAsync(context, 413, "too_large"); return; }
                await HandlePairAsync(context, body, sourceIp);
                return;
            }
            await RespondErrorAsync(context, 404, "not_found");
        }
        catch (Exception ex)
        {
            try { await RespondErrorAsync(context, 500, "internal: " + ex.Message); }
            catch { }
        }
    }

    private async Task HandlePairAsync(HttpListenerContext context, string body, string? sourceIp)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(body).RootElement.Clone(); }
        catch
        {
            _host.Security.FailedPairing(sourceIp, "Loopback /pair par ghalat JSON aya.");
            await RespondErrorAsync(context, 400, ErrorCodes.InvalidCommand);
            return;
        }
        var code = root.TryGetProperty("code", out var c) &&
            c.ValueKind == JsonValueKind.String
            ? c.GetString() : null;
        if (!root.TryGetProperty("payload", out var payloadEl) ||
            payloadEl.ValueKind != JsonValueKind.Object)
        {
            _host.Security.FailedPairing(sourceIp, "Loopback /pair payload missing tha.");
            await RespondErrorAsync(context, 400, "payload_required");
            return;
        }
        PairingPayloadWire? wire;
        try
        {
            wire = payloadEl.Deserialize<PairingPayloadWire>(
                JsonUtil.Options);
        }
        catch
        {
            _host.Security.FailedPairing(sourceIp,
                "Loopback /pair payload kharab tha.");
            await RespondErrorAsync(context, 400,
                ErrorCodes.InvalidCommand);
            return;
        }
        if (wire is null || string.IsNullOrWhiteSpace(code))
        {
            _host.Security.FailedPairing(sourceIp, "Loopback /pair code/payload ghalat tha.");
            await RespondErrorAsync(context, 400, ErrorCodes.InvalidCommand);
            return;
        }
        var hello = _host.AcceptDirectPairing(code, wire, sourceIp);
        if (hello is null)
        {
            await RespondErrorAsync(context, 401, "pairing_failed");
            return;
        }
        await RespondRawAsync(context, 200,
            "{\"envelope\":" + hello.Value.EnvelopeJson +
            ",\"helloSignature\":" + JsonSerializer.Serialize(hello.Value.Signature) + "}");
    }

    private static string? ExtractEnvelopeJson(string body)
    {
        try
        {
            var root = JsonDocument.Parse(body).RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("envelope", out var env))
                return env.ValueKind == JsonValueKind.String
                    ? env.GetString() : env.GetRawText();
            return body; // raw envelope posted directly
        }
        catch { return null; }
    }

    /// <summary>Streaming cap + 30s hadd: chunked bara body memory
    /// nahi bhar sakta, aadha body bhej kar rukne wala client
    /// handler hamesha nahi phansayega.</summary>
    private static async Task<string?> ReadBodyAsync(
        HttpListenerRequest request)
    {
        if (request.ContentLength64 >
                EnvelopeCrypto.MaxEnvelopeBytes)
            return null;
        using var cts = new CancellationTokenSource(
            TimeSpan.FromSeconds(30));
        using var ms = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await request.InputStream.ReadAsync(
                   buffer, cts.Token)) > 0)
        {
            if (ms.Length + read >
                    EnvelopeCrypto.MaxEnvelopeBytes)
                return null;
            ms.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static async Task RespondJsonAsync(HttpListenerContext context, int status, object payload) =>
        await RespondRawAsync(context, status, JsonSerializer.Serialize(payload, JsonUtil.Options));

    private static async Task RespondErrorAsync(HttpListenerContext context, int status, string error) =>
        await RespondJsonAsync(context, status, new { error });

    private static async Task RespondRawAsync(HttpListenerContext context, int status, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        try
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = bytes.Length;
            using var cts = new CancellationTokenSource(
                TimeSpan.FromSeconds(30));
            await context.Response.OutputStream.WriteAsync(
                bytes, cts.Token);
        }
        finally
        {
            try { context.Response.Close(); }
            catch { try { context.Response.Abort(); } catch { } }
        }
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); _listener?.Close(); } catch { }
    }
}
