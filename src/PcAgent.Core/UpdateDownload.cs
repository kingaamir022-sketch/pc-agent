using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace PcAgent.Core;

/// <summary>v0.9.8 update download halat (banner ke liye).</summary>
public sealed record UpdateDownloadProgress(
    int Attempt,
    int MaxAttempts,
    long DownloadedBytes,
    long? TotalBytes,
    string Message);

public sealed record UpdateDownloadResult(
    string Path,
    long Bytes,
    int Attempts,
    bool Resumed);

/// <summary>
/// Update download na ho sake to raw English error nahi: saaf
/// Roman Urdu report — wajah, kitni koshish, kitna download
/// mehfooz hai, agla step kya hai.
/// </summary>
public sealed class UpdateDownloadException : Exception
{
    public int Attempts { get; }
    public long DownloadedBytes { get; }
    public long? TotalBytes { get; }
    public string PartialPath { get; }
    public string Report { get; }

    public UpdateDownloadException(string report, int attempts,
        long downloadedBytes, long? totalBytes, string partialPath,
        Exception? inner = null)
        : base(report, inner)
    {
        Report = report;
        Attempts = attempts;
        DownloadedBytes = downloadedBytes;
        TotalBytes = totalBytes;
        PartialPath = partialPath;
    }
}

/// <summary>Ek HTTP jawab; test mein fake, asal mein HttpClient.</summary>
public sealed class UpdateDownloadResponse : IDisposable
{
    public int StatusCode { get; init; }
    public Stream? Body { get; init; }
    public long? ContentLength { get; init; }
    public long? RangeStart { get; init; }
    public long? RangeTotal { get; init; }
    public string? ETag { get; init; }
    public string? LastModified { get; init; }
    public TimeSpan? RetryAfter { get; init; }
    private readonly IDisposable[] _owned;

    public UpdateDownloadResponse(params IDisposable[] owned) =>
        _owned = owned;

    public void Dispose()
    {
        Body?.Dispose();
        foreach (var item in _owned) item.Dispose();
    }
}

/// <summary>
/// v0.9.8: update download DNS/network par fail ho to khud
/// dobara koshish (backoff), aadha download mehfooz + resume
/// (Range), mukammal honay par size/SHA-256/MZ verify — verify
/// se pehle installer kabhi nahi chalta. User screenshot:
/// "No such host is known. (github.com:443)" par ek hi koshish
/// ke baad ruk gaya tha aur banner atka raha tha.
/// </summary>
public sealed class UpdateDownloader
{
    public const int DefaultMaxAttempts = 6;
    public const long MaxInstallerBytes = 300_000_000;

    /// <summary>(url, resumeOffset, ifRange, ct) -> jawab.</summary>
    public delegate Task<UpdateDownloadResponse> FetchAsync(
        Uri url, long offset, string? ifRange,
        CancellationToken ct);

    private readonly FetchAsync _fetch;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly int _maxAttempts;
    private readonly TimeSpan _stallTimeout;

    public UpdateDownloader(
        FetchAsync? fetch = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        int maxAttempts = DefaultMaxAttempts,
        TimeSpan? stallTimeout = null)
    {
        _fetch = fetch ?? DefaultFetchAsync;
        _delay = delay ?? Task.Delay;
        _maxAttempts = Math.Clamp(maxAttempts, 1, 12);
        _stallTimeout = stallTimeout ?? TimeSpan.FromSeconds(30);
    }

    /// <summary>Koshish ke baad rukna: 1, 2, 4, 8, 15 second.</summary>
    public static TimeSpan BackoffFor(int failedAttempt) =>
        TimeSpan.FromSeconds(failedAttempt switch
        {
            <= 1 => 1,
            2 => 2,
            3 => 4,
            4 => 8,
            _ => 15,
        });

    private sealed class Meta
    {
        public string Url { get; set; } = "";
        public long? Total { get; set; }
        public string? ETag { get; set; }
        public string? LastModified { get; set; }
        public long? ExpectedSize { get; set; }
        public string? ExpectedSha256 { get; set; }
    }

    private sealed class Retryable : Exception
    {
        public string Reason { get; }
        public TimeSpan? RetryAfter { get; }
        public Retryable(string reason, Exception? inner = null,
            TimeSpan? retryAfter = null)
            : base(reason, inner)
        {
            Reason = reason;
            RetryAfter = retryAfter;
        }
    }

    public async Task<UpdateDownloadResult> DownloadAsync(
        string installerUrl,
        string finalPath,
        long? expectedSize = null,
        string? expectedSha256 = null,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(installerUrl, UriKind.Absolute,
                out var uri) || uri.Scheme != "https")
            throw new UpdateDownloadException(
                "Update nahi ho saka. Wajah: update link mehfooz " +
                "nahi hai. Purana version chal raha hai; thodi " +
                "dair baad Update Check karke dobara koshish karein.",
                0, 0, expectedSize, finalPath + ".part");
        expectedSha256 = NormalizeSha(expectedSha256);
        var dir = Path.GetDirectoryName(
            Path.GetFullPath(finalPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var partialPath = finalPath + ".part";
        var metaPath = partialPath + ".json";

        // Pehle se mukammal + verify shuda file pari hai to
        // dobara download nahi.
        if (File.Exists(finalPath) &&
            await VerifyAsync(finalPath, expectedSize,
                expectedSha256, ct).ConfigureAwait(false) is null)
        {
            progress?.Report(new UpdateDownloadProgress(
                0, _maxAttempts, new FileInfo(finalPath).Length,
                expectedSize,
                "Update pehle se download aur verify hai; " +
                "installer khul raha hai..."));
            return new UpdateDownloadResult(finalPath,
                new FileInfo(finalPath).Length, 0, Resumed: true);
        }
        if (File.Exists(finalPath))
            TryDelete(finalPath); // verify fail: purani kharab file

        var meta = LoadMeta(metaPath);
        if (meta is null || meta.Url != installerUrl ||
            meta.ExpectedSize != expectedSize ||
            meta.ExpectedSha256 != expectedSha256)
        {
            // Doosray version/link ka aadha download is par
            // resume nahi hoga — saaf shuruaat.
            TryDelete(partialPath);
            TryDelete(metaPath);
            meta = new Meta
            {
                Url = installerUrl,
                Total = expectedSize,
                ExpectedSize = expectedSize,
                ExpectedSha256 = expectedSha256,
            };
            SaveMeta(metaPath, meta);
        }

        string lastReason = "internet rabta nahi bana";
        Exception? lastError = null;
        bool everResumed = PartialLength(partialPath) > 0;

        for (int attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            long offset = PartialLength(partialPath);
            if (offset > 0) everResumed = true;
            progress?.Report(new UpdateDownloadProgress(
                attempt, _maxAttempts, offset,
                meta.Total ?? expectedSize,
                offset > 0
                    ? $"Update download jaari hai (koshish " +
                      $"{attempt}/{_maxAttempts}) — " +
                      $"{Mb(offset)} mehfooz hai, wahi se aage..."
                    : $"Update download ho raha hai " +
                      $"(koshish {attempt}/{_maxAttempts})..."));
            try
            {
                var ifRange = offset > 0
                    ? meta.ETag ?? meta.LastModified
                    : null;
                using var resp = await _fetch(
                    uri, offset, ifRange, ct)
                    .ConfigureAwait(false);
                await ReceiveAsync(resp, partialPath, meta,
                    metaPath, expectedSize, attempt, progress, ct)
                    .ConfigureAwait(false);

                // Mukammal file verify: size + SHA-256 + MZ.
                var problem = await VerifyAsync(partialPath,
                    expectedSize, expectedSha256, ct)
                    .ConfigureAwait(false);
                if (problem is not null)
                {
                    // Kharab file resume nahi hogi; saaf dobara.
                    TryDelete(partialPath);
                    meta.Total = expectedSize;
                    meta.ETag = null;
                    meta.LastModified = null;
                    SaveMeta(metaPath, meta);
                    throw new Retryable(problem);
                }
                File.Move(partialPath, finalPath, overwrite: true);
                TryDelete(metaPath);
                long bytes = new FileInfo(finalPath).Length;
                progress?.Report(new UpdateDownloadProgress(
                    attempt, _maxAttempts, bytes,
                    meta.Total ?? bytes,
                    "Update download mukammal aur verify ho " +
                    "gaya; installer khul raha hai..."));
                return new UpdateDownloadResult(
                    finalPath, bytes, attempt, everResumed);
            }
            catch (OperationCanceledException)
                when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsRetryable(ex, ct))
            {
                lastError = ex;
                lastReason = ReasonFor(ex);
                if (attempt >= _maxAttempts) break;
                var wait = ex is Retryable r && r.RetryAfter is { } ra
                    ? TimeSpan.FromTicks(Math.Clamp(
                        ra.Ticks,
                        BackoffFor(attempt).Ticks,
                        TimeSpan.FromSeconds(60).Ticks))
                    : BackoffFor(attempt);
                long kept = PartialLength(partialPath);
                progress?.Report(new UpdateDownloadProgress(
                    attempt, _maxAttempts, kept,
                    meta.Total ?? expectedSize,
                    $"Rabta ruk gaya ({lastReason}). " +
                    $"{Mb(kept)} mehfooz hai; " +
                    $"{(int)wait.TotalSeconds} second baad khud " +
                    $"dobara koshish hogi " +
                    $"({attempt + 1}/{_maxAttempts})..."));
                await _delay(wait, ct).ConfigureAwait(false);
            }
            catch (UpdateDownloadException) { throw; }
            catch (Exception ex)
            {
                // Na-qabil-e-dobara masla (masalan file na milna):
                // foran saaf report, banner atka nahi rahega.
                throw Failure(attempt, partialPath,
                    meta.Total ?? expectedSize,
                    ReasonFor(ex), ex);
            }
        }

        throw Failure(_maxAttempts, partialPath,
            meta.Total ?? expectedSize, lastReason, lastError);
    }

    private async Task ReceiveAsync(
        UpdateDownloadResponse resp, string partialPath,
        Meta meta, string metaPath, long? expectedSize,
        int attempt,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken ct)
    {
        long offset = PartialLength(partialPath);
        int status = resp.StatusCode;

        if (status == 416)
        {
            // Range se aage: file mukammal ho sakti hai.
            long? knownTotal = meta.Total ?? expectedSize;
            if (knownTotal is { } t && offset == t && offset > 0)
                return;
            TryDelete(partialPath);
            meta.Total = expectedSize;
            SaveMeta(metaPath, meta);
            throw new Retryable(
                "aadha download server se nahi mila, saaf " +
                "dobara shuru hoga");
        }
        if (status is 408 or 429 || status >= 500)
            throw new Retryable(
                $"server ne abhi jawab nahi diya (HTTP {status})",
                retryAfter: resp.RetryAfter);
        if (status is not (200 or 206))
            throw new InvalidOperationException(
                $"server ne update file nahi di (HTTP {status})");
        if (resp.Body is null)
            throw new Retryable("server se file nahi ayi");

        long start;
        if (status == 206)
        {
            if (resp.RangeStart is not { } rs || rs != offset)
            {
                TryDelete(partialPath);
                meta.Total = expectedSize;
                meta.ETag = null;
                meta.LastModified = null;
                SaveMeta(metaPath, meta);
                throw new Retryable(
                    "resume ki jagah server se nahi mili, saaf " +
                    "dobara shuru hoga");
            }
            start = offset;
        }
        else
        {
            // Server ne resume nahi diya: shuru se, magar
            // download phir bhi mukammal hoga.
            start = 0;
        }

        long? total = resp.RangeTotal ??
            (resp.ContentLength is { } cl
                ? (long?)(start + cl) : null) ??
            expectedSize;
        if (total is > MaxInstallerBytes)
            throw new InvalidOperationException(
                "update file bohat bari hai");
        if (expectedSize is { } exp && total is { } tot &&
            tot != exp)
            throw new InvalidOperationException(
                "update file ka size release se nahi milta");
        meta.Total = total ?? meta.Total;
        meta.ETag = resp.ETag ?? meta.ETag;
        meta.LastModified = resp.LastModified ?? meta.LastModified;
        SaveMeta(metaPath, meta);

        long received = 0;
        var buffer = new byte[128 * 1024];
        await using (var output = new FileStream(partialPath,
            start > 0 ? FileMode.Append : FileMode.Create,
            FileAccess.Write, FileShare.None,
            buffer.Length, useAsync: true))
        {
            while (true)
            {
                int read;
                using var stall = CancellationTokenSource
                    .CreateLinkedTokenSource(ct);
                stall.CancelAfter(_stallTimeout);
                try
                {
                    read = await resp.Body.ReadAsync(
                        buffer.AsMemory(), stall.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (!ct.IsCancellationRequested)
                {
                    throw new Retryable(
                        "download beech mein atak gaya " +
                        "(internet ruk gaya)");
                }
                if (read == 0) break;
                received += read;
                if (start + received > MaxInstallerBytes)
                {
                    output.Dispose();
                    TryDelete(partialPath);
                    throw new InvalidOperationException(
                        "update file bohat bari hai");
                }
                await output.WriteAsync(
                    buffer.AsMemory(0, read), ct)
                    .ConfigureAwait(false);
                progress?.Report(new UpdateDownloadProgress(
                    attempt, _maxAttempts, start + received,
                    meta.Total,
                    $"Update download ho raha hai " +
                    $"(koshish {attempt}/{_maxAttempts}) — " +
                    $"{Mb(start + received)}" +
                    (meta.Total is { } mt
                        ? $" / {Mb(mt)}"
                        : "") + "..."));
            }
            await output.FlushAsync(ct).ConfigureAwait(false);
        }

        long length = PartialLength(partialPath);
        if (resp.ContentLength is { } want && received < want)
            throw new Retryable(
                "download beech mein ruk gaya (internet toota)");
        if (meta.Total is { } totalBytes && length < totalBytes)
            throw new Retryable(
                "download beech mein ruk gaya (internet toota)");
        if (meta.Total is { } over && length > over)
        {
            TryDelete(partialPath);
            meta.Total = expectedSize;
            SaveMeta(metaPath, meta);
            throw new Retryable(
                "download file kharab ho gayi, saaf dobara hoga");
        }
        if (length == 0)
            throw new Retryable("server se khali file ayi");
    }

    /// <summary>Null = theek; warna wajah (Roman Urdu).</summary>
    private static async Task<string?> VerifyAsync(
        string path, long? expectedSize, string? expectedSha256,
        CancellationToken ct)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 2)
                return "download file khali hai";
            if (info.Length > MaxInstallerBytes)
                return "update file bohat bari hai";
            if (expectedSize is { } exp && info.Length != exp)
                return "download file ka size poora nahi hai";
            await using var fs = File.OpenRead(path);
            var head = new byte[2];
            int got = await fs.ReadAsync(head, ct)
                .ConfigureAwait(false);
            if (got < 2 || head[0] != (byte)'M' ||
                head[1] != (byte)'Z')
                return "download hui file asal installer nahi hai";
            if (expectedSha256 is not null)
            {
                fs.Position = 0;
                var hash = await SHA256.HashDataAsync(fs, ct)
                    .ConfigureAwait(false);
                var hex = Convert.ToHexString(hash)
                    .ToLowerInvariant();
                if (hex != expectedSha256)
                    return "download file ki tasdeeq (SHA-256) " +
                           "nahi hui";
            }
            return null;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return "download file parhi nahi ja saki";
        }
    }

    private UpdateDownloadException Failure(
        int attempts, string partialPath, long? total,
        string reason, Exception? inner)
    {
        long kept = PartialLength(partialPath);
        var report =
            "Update download nahi ho saka. " +
            $"Wajah: {reason}. " +
            $"{attempts} koshish ho gayi. " +
            (kept > 0
                ? $"{Mb(kept)}" +
                  (total is { } t ? $" / {Mb(t)}" : "") +
                  " download mehfooz hai; internet theek karke " +
                  "\"Dobara Koshish Karo\" dabayein, download " +
                  "wahi se jaari hoga. "
                : "Internet theek karke \"Dobara Koshish Karo\" " +
                  "dabayein. ") +
            "Purana version chal raha hai, koi nuqsan nahi hua.";
        return new UpdateDownloadException(
            report, attempts, kept, total, partialPath, inner);
    }

    private static bool IsRetryable(Exception ex,
        CancellationToken ct) =>
        ex is Retryable or HttpRequestException or IOException
            or TimeoutException or SocketException ||
        (ex is TaskCanceledException &&
         !ct.IsCancellationRequested);

    /// <summary>Raw English error ko saaf wajah mein badlo.</summary>
    public static string ReasonFor(Exception ex)
    {
        if (ex is Retryable r) return r.Reason;
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException se)
            {
                return se.SocketErrorCode switch
                {
                    SocketError.HostNotFound or
                    SocketError.NoData or
                    SocketError.TryAgain =>
                        "internet ka pata (DNS) nahi mila, " +
                        "github.com tak rabta nahi bana",
                    SocketError.ConnectionRefused =>
                        "server ne rabta qabool nahi kiya",
                    SocketError.ConnectionReset or
                    SocketError.ConnectionAborted =>
                        "internet rabta beech mein toot gaya",
                    SocketError.TimedOut =>
                        "server ne waqt par jawab nahi diya",
                    _ => "internet rabta nahi bana",
                };
            }
            var msg = e.Message;
            if (msg.Contains("No such host",
                    StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Name or service not known",
                    StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("nodename nor servname",
                    StringComparison.OrdinalIgnoreCase))
                return "internet ka pata (DNS) nahi mila, " +
                       "github.com tak rabta nahi bana";
        }
        return ex switch
        {
            TaskCanceledException or TimeoutException =>
                "server ne waqt par jawab nahi diya",
            HttpRequestException =>
                "internet rabta nahi bana",
            IOException =>
                "download beech mein ruk gaya",
            InvalidOperationException ioe => ioe.Message,
            _ => "internet masla aya",
        };
    }

    private static async Task<UpdateDownloadResponse>
        DefaultFetchAsync(Uri url, long offset, string? ifRange,
            CancellationToken ct)
    {
        // Har koshish par naya handler: DNS dobara parha jata
        // hai, purana kharab pata cache mein atka nahi rehta.
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromSeconds(30),
            ConnectTimeout = TimeSpan.FromSeconds(15),
            AutomaticDecompression = DecompressionMethods.None,
        };
        var http = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        try
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd(
                UpdateChecker.UserAgentValue);
            http.DefaultRequestHeaders.Accept.ParseAdd(
                UpdateChecker.DownloadAccept);
            using var request = new HttpRequestMessage(
                HttpMethod.Get, url);
            if (offset > 0)
            {
                request.Headers.Range =
                    new RangeHeaderValue(offset, null);
                if (!string.IsNullOrWhiteSpace(ifRange))
                {
                    if (EntityTagHeaderValue.TryParse(
                            ifRange, out var etag))
                        request.Headers.IfRange =
                            new RangeConditionHeaderValue(etag);
                    else if (DateTimeOffset.TryParse(
                                 ifRange, out var when))
                        request.Headers.IfRange =
                            new RangeConditionHeaderValue(when);
                }
            }
            using var head = CancellationTokenSource
                .CreateLinkedTokenSource(ct);
            head.CancelAfter(TimeSpan.FromSeconds(30));
            var resp = await http.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead,
                head.Token).ConfigureAwait(false);
            var range = resp.Content.Headers.ContentRange;
            TimeSpan? retryAfter = null;
            var ra = resp.Headers.RetryAfter;
            if (ra?.Delta is { } delta) retryAfter = delta;
            else if (ra?.Date is { } date)
                retryAfter = date - DateTimeOffset.UtcNow;
            return new UpdateDownloadResponse(resp, http, handler)
            {
                StatusCode = (int)resp.StatusCode,
                Body = await resp.Content
                    .ReadAsStreamAsync(ct).ConfigureAwait(false),
                ContentLength =
                    resp.Content.Headers.ContentLength,
                RangeStart = range?.From,
                RangeTotal = range?.Length,
                ETag = resp.Headers.ETag?.ToString(),
                LastModified = resp.Content.Headers
                    .LastModified?.ToString("R"),
                RetryAfter = retryAfter,
            };
        }
        catch
        {
            http.Dispose();
            handler.Dispose();
            throw;
        }
    }

    private static string? NormalizeSha(string? sha)
    {
        if (string.IsNullOrWhiteSpace(sha)) return null;
        var s = sha.Trim();
        if (s.StartsWith("sha256:",
                StringComparison.OrdinalIgnoreCase))
            s = s[7..];
        s = s.ToLowerInvariant();
        return s.Length == 64 &&
               s.All(c => c is >= '0' and <= '9' or
                   >= 'a' and <= 'f')
            ? s
            : null;
    }

    private static long PartialLength(string path)
    {
        try
        {
            return File.Exists(path)
                ? new FileInfo(path).Length
                : 0;
        }
        catch { return 0; }
    }

    private static Meta? LoadMeta(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Meta>(
                    File.ReadAllText(path))
                : null;
        }
        catch { return null; }
    }

    private static void SaveMeta(string path, Meta meta)
    {
        try
        {
            File.WriteAllText(path,
                JsonSerializer.Serialize(meta));
        }
        catch { /* meta na bane to resume sirf size par hoga */ }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }

    private static string Mb(long bytes) =>
        $"{bytes / 1024.0 / 1024.0:0.0} MB";
}
