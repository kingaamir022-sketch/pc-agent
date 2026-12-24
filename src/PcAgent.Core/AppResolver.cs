namespace PcAgent.Core;

/// <summary>
/// Resolves a friendly app name ("CapCut", "Chrome") to a launchable path.
/// Live finding 2026-12-24: app.open "CapCut" failed because it is not on
/// PATH; the real exe lives under %LOCALAPPDATA%\CapCut\Apps. Resolution
/// order: explicit path/URL as-is, known install locations, registry
/// "App Paths" (supplied by the Windows layer), Start Menu shortcuts,
/// then common per-user install folders. Pure logic; the Windows layer
/// supplies env roots, existence checks, registry and shortcut lists.
/// </summary>
public static class AppResolver
{
    // key: normalized name; value: exe file names + candidate templates.
    // Templates use {LOCALAPPDATA} {APPDATA} {PROGRAMFILES}
    // {PROGRAMFILESX86} {SYSTEMROOT} {USERPROFILE} placeholders.
    private static readonly Dictionary<string, (string[] Exes, string[] Paths)> Known = new()
    {
        ["capcut"] = (new[] { "CapCut.exe" }, new[]
        {
            @"{LOCALAPPDATA}\CapCut\Apps\CapCut.exe",
            @"{LOCALAPPDATA}\CapCut\CapCut.exe",
            @"{PROGRAMFILES}\CapCut\CapCut.exe",
        }),
        ["chrome"] = (new[] { "chrome.exe" }, new[]
        {
            @"{PROGRAMFILES}\Google\Chrome\Application\chrome.exe",
            @"{PROGRAMFILESX86}\Google\Chrome\Application\chrome.exe",
            @"{LOCALAPPDATA}\Google\Chrome\Application\chrome.exe",
        }),
        ["googlechrome"] = (new[] { "chrome.exe" }, new[]
        {
            @"{PROGRAMFILES}\Google\Chrome\Application\chrome.exe",
            @"{PROGRAMFILESX86}\Google\Chrome\Application\chrome.exe",
            @"{LOCALAPPDATA}\Google\Chrome\Application\chrome.exe",
        }),
        ["edge"] = (new[] { "msedge.exe" }, new[]
        {
            @"{PROGRAMFILESX86}\Microsoft\Edge\Application\msedge.exe",
            @"{PROGRAMFILES}\Microsoft\Edge\Application\msedge.exe",
        }),
        ["microsoftedge"] = (new[] { "msedge.exe" }, new[]
        {
            @"{PROGRAMFILESX86}\Microsoft\Edge\Application\msedge.exe",
            @"{PROGRAMFILES}\Microsoft\Edge\Application\msedge.exe",
        }),
        ["firefox"] = (new[] { "firefox.exe" }, new[]
        {
            @"{PROGRAMFILES}\Mozilla Firefox\firefox.exe",
            @"{PROGRAMFILESX86}\Mozilla Firefox\firefox.exe",
        }),
        ["brave"] = (new[] { "brave.exe" }, new[]
        {
            @"{PROGRAMFILES}\BraveSoftware\Brave-Browser\Application\brave.exe",
            @"{LOCALAPPDATA}\BraveSoftware\Brave-Browser\Application\brave.exe",
        }),
        ["notepad"] = (new[] { "notepad.exe" }, new[] { @"{SYSTEMROOT}\System32\notepad.exe" }),
        ["explorer"] = (new[] { "explorer.exe" }, new[] { @"{SYSTEMROOT}\explorer.exe" }),
        ["fileexplorer"] = (new[] { "explorer.exe" }, new[] { @"{SYSTEMROOT}\explorer.exe" }),
        ["paint"] = (new[] { "mspaint.exe" }, new[] { @"{SYSTEMROOT}\System32\mspaint.exe" }),
        ["calculator"] = (new[] { "calc.exe" }, new[] { @"{SYSTEMROOT}\System32\calc.exe" }),
        ["cmd"] = (new[] { "cmd.exe" }, new[] { @"{SYSTEMROOT}\System32\cmd.exe" }),
        ["powershell"] = (new[] { "powershell.exe" }, new[]
            { @"{SYSTEMROOT}\System32\WindowsPowerShell\v1.0\powershell.exe" }),
        ["taskmanager"] = (new[] { "Taskmgr.exe" }, new[] { @"{SYSTEMROOT}\System32\Taskmgr.exe" }),
        ["word"] = (new[] { "WINWORD.EXE" }, new[]
        {
            @"{PROGRAMFILES}\Microsoft Office\root\Office16\WINWORD.EXE",
            @"{PROGRAMFILESX86}\Microsoft Office\root\Office16\WINWORD.EXE",
        }),
        ["excel"] = (new[] { "EXCEL.EXE" }, new[]
        {
            @"{PROGRAMFILES}\Microsoft Office\root\Office16\EXCEL.EXE",
            @"{PROGRAMFILESX86}\Microsoft Office\root\Office16\EXCEL.EXE",
        }),
        ["powerpoint"] = (new[] { "POWERPNT.EXE" }, new[]
        {
            @"{PROGRAMFILES}\Microsoft Office\root\Office16\POWERPNT.EXE",
            @"{PROGRAMFILESX86}\Microsoft Office\root\Office16\POWERPNT.EXE",
        }),
        ["outlook"] = (new[] { "OUTLOOK.EXE" }, new[]
        {
            @"{PROGRAMFILES}\Microsoft Office\root\Office16\OUTLOOK.EXE",
            @"{PROGRAMFILESX86}\Microsoft Office\root\Office16\OUTLOOK.EXE",
        }),
        ["teams"] = (new[] { "ms-teams.exe", "Teams.exe" }, new[]
        {
            @"{LOCALAPPDATA}\Microsoft\Teams\current\Teams.exe",
            @"{PROGRAMFILES}\WindowsApps\MicrosoftTeams.exe",
        }),
        ["zoom"] = (new[] { "Zoom.exe" }, new[]
        {
            @"{APPDATA}\Zoom\bin\Zoom.exe",
            @"{PROGRAMFILES}\Zoom\bin\Zoom.exe",
        }),
        ["whatsapp"] = (new[] { "WhatsApp.exe" }, new[]
            { @"{LOCALAPPDATA}\WhatsApp\WhatsApp.exe" }),
        ["telegram"] = (new[] { "Telegram.exe" }, new[]
        {
            @"{APPDATA}\Telegram Desktop\Telegram.exe",
            @"{LOCALAPPDATA}\Programs\Telegram Desktop\Telegram.exe",
        }),
        ["spotify"] = (new[] { "Spotify.exe" }, new[]
            { @"{APPDATA}\Spotify\Spotify.exe" }),
        ["vlc"] = (new[] { "vlc.exe" }, new[]
        {
            @"{PROGRAMFILES}\VideoLAN\VLC\vlc.exe",
            @"{PROGRAMFILESX86}\VideoLAN\VLC\vlc.exe",
        }),
        ["obs"] = (new[] { "obs64.exe" }, new[]
            { @"{PROGRAMFILES}\obs-studio\bin\64bit\obs64.exe" }),
        ["obsstudio"] = (new[] { "obs64.exe" }, new[]
            { @"{PROGRAMFILES}\obs-studio\bin\64bit\obs64.exe" }),
        ["vscode"] = (new[] { "Code.exe" }, new[]
        {
            @"{LOCALAPPDATA}\Programs\Microsoft VS Code\Code.exe",
            @"{PROGRAMFILES}\Microsoft VS Code\Code.exe",
        }),
        ["code"] = (new[] { "Code.exe" }, new[]
        {
            @"{LOCALAPPDATA}\Programs\Microsoft VS Code\Code.exe",
            @"{PROGRAMFILES}\Microsoft VS Code\Code.exe",
        }),
        // Discord's Update.exe needs special args; Start Menu shortcut
        // resolution handles it, so no direct candidate here.
        ["discord"] = (new[] { "Discord.exe" }, new string[0]),
        ["steam"] = (new[] { "steam.exe" }, new[]
        {
            @"{PROGRAMFILESX86}\Steam\steam.exe",
            @"{PROGRAMFILES}\Steam\steam.exe",
        }),
    };

    public static string Normalize(string name)
    {
        var n = (name ?? "").Trim();
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return new string(n.Where(c => char.IsLetterOrDigit(c)).ToArray())
            .ToLowerInvariant();
    }

    public static bool LooksLikePathOrUrl(string target)
    {
        var t = (target ?? "").Trim();
        return t.Contains('\\') || t.Contains('/') || t.Contains(':');
    }

    public static IEnumerable<string> CandidatePaths(
        string target, IReadOnlyDictionary<string, string> env)
    {
        var key = Normalize(target);
        if (Known.TryGetValue(key, out var known))
            foreach (var template in known.Paths)
                yield return Expand(template, env);
        // Generic per-user / machine install folders for unknown names.
        var exe = (target ?? "").Trim();
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
        foreach (var template in new[]
        {
            @"{LOCALAPPDATA}\Programs\" + exe,
            @"{LOCALAPPDATA}\" + exe,
            @"{PROGRAMFILES}\" + exe,
            @"{PROGRAMFILESX86}\" + exe,
            @"{SYSTEMROOT}\System32\" + exe,
        })
            yield return Expand(template, env);
    }

    public static string[] ExeNamesFor(string target)
    {
        var key = Normalize(target);
        if (Known.TryGetValue(key, out var known)) return known.Exes;
        var exe = (target ?? "").Trim();
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
        return new[] { exe };
    }

    /// <returns>Launchable path/shortcut, or null if nothing matched.</returns>
    public static string? Resolve(
        string target,
        IReadOnlyDictionary<string, string> env,
        Func<string, bool> exists,
        Func<string, string?>? registryAppPath = null,
        IEnumerable<string>? startMenuShortcuts = null)
    {
        var t = (target ?? "").Trim();
        if (t.Length == 0) return null;
        if (LooksLikePathOrUrl(t)) return t;

        foreach (var candidate in CandidatePaths(t, env))
            if (candidate.Length > 0 && exists(candidate))
                return candidate;

        if (registryAppPath is not null)
            foreach (var exe in ExeNamesFor(t))
            {
                var fromRegistry = registryAppPath(exe);
                if (!string.IsNullOrWhiteSpace(fromRegistry) && exists(fromRegistry))
                    return fromRegistry;
            }

        if (startMenuShortcuts is not null)
        {
            var key = Normalize(t);
            string? partial = null;
            foreach (var shortcut in startMenuShortcuts)
            {
                var name = Normalize(Path.GetFileNameWithoutExtension(shortcut));
                if (name == key) return shortcut;
                if (partial is null && key.Length >= 3 && name.Contains(key))
                    partial = shortcut;
            }
            if (partial is not null) return partial;
        }
        return null;
    }

    private static string Expand(string template, IReadOnlyDictionary<string, string> env)
    {
        var result = template;
        foreach (var (name, value) in env)
            result = result.Replace("{" + name + "}", value ?? "");
        // Unresolved placeholder means that root is unknown: skip candidate.
        return result.Contains('{') ? "" : result;
    }
}
