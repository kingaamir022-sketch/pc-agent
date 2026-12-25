using System.Diagnostics;
using System.Text;

namespace PcAgent.Core;

/// <summary>
/// Shell execution with timeout + per-stream output cap (256 KiB).
/// The executable resolver is injectable so tests can substitute /bin/sh on
/// Linux; production maps powershell/cmd to the real Windows shells.
/// </summary>
public sealed class ShellRunner
{
    public const int MaxOutputBytesPerStream = 256 * 1024;

    /// <summary>(shell, script) -> (executable, argument list)</summary>
    private readonly Func<string, string, (string Exe, string[] Args)> _resolver;

    public ShellRunner(Func<string, string, (string, string[])>? resolver = null) =>
        _resolver = resolver ?? DefaultResolver;

    public static (string, string[]) DefaultResolver(string shell, string script)
    {
        if (OperatingSystem.IsWindows())
        {
            return shell.ToLowerInvariant() switch
            {
                "powershell" => ("powershell.exe",
                    new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script }),
                "cmd" => ("cmd.exe", new[] { "/c", script }),
                _ => throw new AgentException(ErrorCodes.InvalidCommand, "Unknown shell: " + shell),
            };
        }
        // Non-Windows (dev/test only): pwsh if present, else honest os_error.
        return shell.ToLowerInvariant() switch
        {
            "powershell" => ("pwsh", new[] { "-NoProfile", "-NonInteractive", "-Command", script }),
            "cmd" => throw new AgentException(ErrorCodes.OsError,
                "cmd shell is only available on Windows."),
            _ => throw new AgentException(ErrorCodes.InvalidCommand, "Unknown shell: " + shell),
        };
    }

    public async Task<ShellResult> RunAsync(string shell, string script, string? cwd,
        int timeoutMs, CancellationToken ct = default)
    {
        var (exe, args) = _resolver(shell, script);
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            if (!Directory.Exists(cwd))
                throw new AgentException(ErrorCodes.NotFound, "cwd not found: " + cwd);
            psi.WorkingDirectory = cwd;
        }

        using var proc = new Process { StartInfo = psi };
        try { proc.Start(); }
        catch (Exception ex)
        {
            throw new AgentException(ErrorCodes.OsError,
                $"Could not start shell '{exe}': {ex.Message}");
        }
        try { proc.StandardInput.Close(); } catch { }

        var stdoutTask = ReadCappedAsync(proc.StandardOutput.BaseStream);
        var stderrTask = ReadCappedAsync(proc.StandardError.BaseStream);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(Math.Clamp(timeoutMs, 1000, 300000));
        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new AgentException(ErrorCodes.Timeout,
                $"Shell command timed out after {timeoutMs} ms and was killed.");
        }
        // Grandchild pipe pakray rakhe to hamesha intezar nahi:
        // streams ki bhi 5 second hadd.
        var streams = Task.WhenAll(stdoutTask, stderrTask);
        if (await Task.WhenAny(streams,
                Task.Delay(TimeSpan.FromSeconds(5)))
                .ConfigureAwait(false) != streams)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new AgentException(ErrorCodes.Timeout,
                "Shell band ho gaya magar output band nahi hua.");
        }
        var (stdout, outTrunc) = await stdoutTask.ConfigureAwait(false);
        var (stderr, errTrunc) = await stderrTask.ConfigureAwait(false);
        return new ShellResult(proc.ExitCode, stdout, stderr, outTrunc || errTrunc);
    }

    /// <summary>Reads up to the cap, keeps draining past it so the child never blocks.</summary>
    private static async Task<(string Text, bool Truncated)> ReadCappedAsync(Stream stream)
    {
        var kept = new MemoryStream();
        var buffer = new byte[8192];
        bool truncated = false;
        int n;
        while ((n = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            if (kept.Length < MaxOutputBytesPerStream)
            {
                int take = (int)Math.Min(n, MaxOutputBytesPerStream - kept.Length);
                kept.Write(buffer, 0, take);
                if (take < n) truncated = true;
            }
            else truncated = true;
        }
        return (Encoding.UTF8.GetString(kept.ToArray()), truncated);
    }
}
