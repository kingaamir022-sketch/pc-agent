using System.Diagnostics;

namespace PcAgent.Core;

/// <summary>
/// Startup speed timing (user 2026-12-24: "app double click krny pr
/// forn open nhi hoti kafi time lati hy"). Har startup step ka waqt
/// startup.log mein likha jata hai taake asal PC par pata chale dair
/// kahan hai. Window pehle nazar aati hai; bhaari kaam background mein.
/// </summary>
public sealed class StartupTiming
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<(string Step, long ElapsedMs)> _steps = new();
    private readonly object _lock = new();

    public void Mark(string step)
    {
        lock (_lock)
            _steps.Add((step, _watch.ElapsedMilliseconds));
    }

    public IReadOnlyList<(string Step, long ElapsedMs)> Steps
    {
        get { lock (_lock) return _steps.ToList(); }
    }

    public string[] Lines()
    {
        var stamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss");
        return Steps.Select(s =>
            $"{stamp} startup {s.Step} {s.ElapsedMs}ms").ToArray();
    }

    /// <summary>Timing file mein append (kabhi startup na rokay).</summary>
    public void AppendToFile(string path)
    {
        try
        {
            Directory.CreateDirectory(
                Path.GetDirectoryName(path) ?? ".");
            File.AppendAllLines(path, Lines());
        }
        catch
        {
            // Timing log fail ho to app phir bhi khule.
        }
    }
}
