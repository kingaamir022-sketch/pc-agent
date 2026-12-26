using System.Diagnostics;

namespace PcAgent.Core;

/// <summary>
/// Startup speed timing (user 2026-12-24: "app double click krny pr
/// forn open nhi hoti kafi time lati hy"; phir 2026-12-26: "ab
/// loading ur daar mein open hota hy"). Har startup step ka kul
/// waqt AUR pichle step se farq (delta) startup.log mein likha
/// jata hai taake asal PC par saaf pata chale dair kis step mein
/// hai — sirf kul waqt se wajah nahi milti thi. Window pehle
/// nazar aati hai; bhaari kaam background/deferred mein, aur us
/// ka waqt bhi alag step mein log hota hai (AppendNewToFile).
/// </summary>
public sealed class StartupTiming
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<(string Step, long ElapsedMs)> _steps = new();
    private readonly object _lock = new();
    private int _appended;

    public void Mark(string step)
    {
        lock (_lock)
            _steps.Add((step, _watch.ElapsedMilliseconds));
    }

    public IReadOnlyList<(string Step, long ElapsedMs)> Steps
    {
        get { lock (_lock) return _steps.ToList(); }
    }

    /// <summary>Har step ka apna waqt (pichle step se farq).
    /// Pehla step shuru se ginna jata hai.</summary>
    public IReadOnlyList<(string Step, long DeltaMs)> Deltas()
    {
        lock (_lock)
        {
            var result = new List<(string, long)>(_steps.Count);
            long prev = 0;
            foreach (var (step, elapsed) in _steps)
            {
                result.Add((step, Math.Max(0, elapsed - prev)));
                prev = elapsed;
            }
            return result;
        }
    }

    /// <summary>Sab se bhaari step (dair ki asal jagah), ya null
    /// agar koi step hi nahi.</summary>
    public (string Step, long DeltaMs)? SlowestStep()
    {
        var deltas = Deltas();
        if (deltas.Count == 0) return null;
        return deltas.MaxBy(d => d.DeltaMs);
    }

    public string[] Lines() => LinesFrom(0);

    private string[] LinesFrom(int startIndex)
    {
        var stamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss");
        lock (_lock)
        {
            var lines = new List<string>();
            for (var i = Math.Max(0, startIndex);
                 i < _steps.Count; i++)
            {
                var (step, elapsed) = _steps[i];
                var delta = elapsed -
                    (i == 0 ? 0 : _steps[i - 1].ElapsedMs);
                lines.Add($"{stamp} startup {step} {elapsed}ms " +
                          $"(+{Math.Max(0, delta)}ms)");
            }
            return lines.ToArray();
        }
    }

    /// <summary>Timing file mein append (kabhi startup na rokay).</summary>
    public void AppendToFile(string path)
    {
        try
        {
            Directory.CreateDirectory(
                Path.GetDirectoryName(path) ?? ".");
            File.AppendAllLines(path, Lines());
            lock (_lock) _appended = _steps.Count;
        }
        catch
        {
            // Timing log fail ho to app phir bhi khule.
        }
    }

    /// <summary>Sirf woh steps append karo jo pichli append ke
    /// baad aaye (window khulne ke baad wala deferred kaam bhi
    /// log mein aaye, purani lines dobara na likhi jayen).</summary>
    public void AppendNewToFile(string path)
    {
        try
        {
            string[] lines;
            lock (_lock)
            {
                if (_appended >= _steps.Count) return;
                lines = LinesFrom(_appended);
                _appended = _steps.Count;
            }
            Directory.CreateDirectory(
                Path.GetDirectoryName(path) ?? ".");
            File.AppendAllLines(path, lines);
        }
        catch
        {
            // Timing log fail ho to app phir bhi chalti rahe.
        }
    }
}
