using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Real Windows implementation of IOsLayer. Compiles on Linux with
/// EnableWindowsTargeting but only RUNS on Windows — every P/Invoke path
/// here is untested until run on a real Windows PC (see README).
/// </summary>
public sealed partial class WindowsOsLayer : IOsLayer
{
    private readonly ShellRunner _shell = new();

    // ---------------- screen ----------------

    public ScreenSize GetScreenSize()
    {
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        return new ScreenSize(bounds.Width, bounds.Height);
    }

    public Task<ScreenshotResult> ScreenshotAsync(int? x, int? y, int? width,
        int? height, int? maxWidth, ScreenshotOptions? options, CancellationToken ct) =>
        // v0.13.0 speed: resize/encode bhaari CPU kaam hai, UI/
        // relay thread par nahi — background thread par chale
        // taake app aur heartbeat atke nahi.
        Task.Run(() => ScreenshotCore(x, y, width, height,
            maxWidth, options), ct);

    private ScreenshotResult ScreenshotCore(int? x, int? y, int? width,
        int? height, int? maxWidth, ScreenshotOptions? options)
    {
        options ??= new ScreenshotOptions();
        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        int rx = Math.Clamp(x ?? screen.X, screen.X, screen.Right - 1);
        int ry = Math.Clamp(y ?? screen.Y, screen.Y, screen.Bottom - 1);
        int rw = Math.Clamp(width ?? (screen.Right - rx), 1, screen.Right - rx);
        int rh = Math.Clamp(height ?? (screen.Bottom - ry), 1, screen.Bottom - ry);

        using var bitmap = new Bitmap(rw, rh, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(rx, ry, 0, 0, new Size(rw, rh));

        Bitmap current = bitmap;
        bool ownsCurrent = false;
        try
        {
            if (maxWidth is > 0 && current.Width > maxWidth.Value)
            {
                current = Resize(current, maxWidth.Value);
                ownsCurrent = true;
            }
            // JPEG by default and capped small: a ~794 KB full PNG result
            // flapped the relay socket live. PNG/full stays available via
            // params, still capped so one result cannot kill the socket.
            bool jpeg = options.NormalizedFormat == "jpeg";
            // 500 KiB cap (v0.6.2): base64+envelope ke baad bhi reply
            // ~700 KiB rehti hai aur slow uplink par bhi pohanch jati
            // hai; 900 KiB wali reply flap mein bar bar zaya hoti thi.
            long cap = jpeg ? 500 * 1024 : 6 * 1024 * 1024;
            int quality = options.NormalizedQuality;
            while (true)
            {
                var bytes = jpeg ? EncodeJpeg(current, quality) : EncodePng(current);
                if (bytes.Length <= cap || current.Width <= 320)
                {
                    var display = DisplayInfo();
                    return new ScreenshotResult(
                        jpeg ? "jpeg" : "png", current.Width, current.Height,
                        Convert.ToBase64String(bytes),
                        screen.Width, screen.Height, display.Scale,
                        rx, ry, rw, rh);
                }
                if (jpeg && quality > 40) { quality -= 15; continue; }
                var smaller = Resize(current, Math.Max(320, current.Width * 3 / 4));
                if (ownsCurrent) current.Dispose();
                current = smaller;
                ownsCurrent = true;
            }
        }
        finally { if (ownsCurrent) current.Dispose(); }
    }

    private static byte[] EncodePng(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static readonly ImageCodecInfo? JpegCodec =
        ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);

    private static byte[] EncodeJpeg(Bitmap bitmap, int quality)
    {
        var codec = JpegCodec;
        using var ms = new MemoryStream();
        if (codec is null) { bitmap.Save(ms, ImageFormat.Jpeg); return ms.ToArray(); }
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(
            System.Drawing.Imaging.Encoder.Quality, (long)quality);
        bitmap.Save(ms, codec, parameters);
        return ms.ToArray();
    }

    private static Bitmap Resize(Bitmap source, int newWidth)
    {
        int newHeight = Math.Max(1, source.Height * newWidth / source.Width);
        var resized = new Bitmap(newWidth, newHeight, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(resized);
        // v0.9.6 speed: HighQualityBicubic har screenshot par
        // sust tha; Bilinear parhna utna hi saaf, jawab tez.
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
        g.DrawImage(source, 0, 0, newWidth, newHeight);
        return resized;
    }

    // ---------------- v0.13.0 GPU pehchan + preference ----------------
    // Asal device registry display class se: naam (DriverDesc),
    // VRAM (HardwareInformation.qwMemorySize), driver version.
    // Na mile to khali list = Unknown/CPU, crash kabhi nahi —
    // customer PC par driver na ho tab bhi app chalegi.

    private List<GpuDevice>? _gpuCache;
    private DateTimeOffset _gpuCacheAt;

    public Task<List<GpuDevice>> GpuDevicesAsync(
        CancellationToken ct)
    {
        if (_gpuCache is not null &&
            DateTimeOffset.UtcNow - _gpuCacheAt <
                TimeSpan.FromMinutes(5))
            return Task.FromResult(_gpuCache);
        var found = new List<GpuDevice>();
        try
        {
            using var video = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Video");
            if (video is not null)
                foreach (var guid in video.GetSubKeyNames())
                {
                    using var adapter = video.OpenSubKey(guid);
                    if (adapter is null) continue;
                    foreach (var sub in adapter.GetSubKeyNames())
                    {
                        if (!sub.All(char.IsDigit)) continue;
                        using var dev = adapter.OpenSubKey(sub);
                        var name = dev?.GetValue("DriverDesc")
                            as string;
                        if (string.IsNullOrWhiteSpace(name))
                            continue;
                        long vram = 0;
                        var raw = dev!.GetValue(
                            "HardwareInformation.qwMemorySize");
                        if (raw is long l) vram = l;
                        else if (raw is int i && i > 0) vram = i;
                        var driver = dev.GetValue("DriverVersion")
                            as string;
                        var device = GpuCompute.MakeDevice(
                            name, vram, driver);
                        if (!found.Any(d => string.Equals(
                                d.Name, device.Name,
                                StringComparison.OrdinalIgnoreCase)))
                            found.Add(device);
                    }
                }
        }
        catch { /* registry na parhi jaye to Unknown/CPU */ }
        _gpuCache = found;
        _gpuCacheAt = DateTimeOffset.UtcNow;
        return Task.FromResult(found);
    }

    private const string GpuPrefKey =
        @"Software\Microsoft\DirectX\UserGpuPreferences";

    public Task<string> GetGraphicsPreferenceAsync(
        string exePath, CancellationToken ct)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                GpuPrefKey);
            return Task.FromResult(GpuCompute.ParsePreference(
                key?.GetValue(exePath) as string));
        }
        catch
        {
            return Task.FromResult(GpuCompute.ModeAuto);
        }
    }

    public Task<(bool Ok, string Detail)>
        SetGraphicsPreferenceAsync(string exePath, string mode,
            CancellationToken ct)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                GpuPrefKey);
            if (key is null)
                return Task.FromResult((false,
                    "Windows Graphics preference ki jagah " +
                    "nahi khuli."));
            key.SetValue(exePath,
                GpuCompute.PreferenceValue(mode),
                RegistryValueKind.String);
            // Read-back saboot: likha wahi parha jaye.
            var back = GpuCompute.ParsePreference(
                key.GetValue(exePath) as string);
            bool ok = back == GpuCompute.NormalizeMode(mode);
            // Detail mode ke hisaab se sach: Auto wapas lane
            // par "high-performance GPU mil gayi" jhoot tha.
            return Task.FromResult((ok, ok
                ? GpuCompute.PreferenceDetail(mode)
                : "Preference likhi lekin read-back match " +
                  "nahi hua."));
        }
        catch (Exception ex)
        {
            return Task.FromResult((false,
                "GPU preference nahi lagi: " + ex.Message));
        }
    }

    public Task<string?> ResolveAppExeAsync(string target,
        CancellationToken ct)
    {
        try
        {
            var resolved = ResolveApp(target);
            // Sirf asal .exe par preference lagti hai; shortcut
            // (.lnk) par Windows preference kaam nahi karti.
            return Task.FromResult(
                resolved is not null &&
                resolved.EndsWith(".exe",
                    StringComparison.OrdinalIgnoreCase) &&
                File.Exists(resolved) ? resolved : null);
        }
        catch { return Task.FromResult<string?>(null); }
    }

    // ---------------- mouse / keyboard (SendInput) ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput mi;
        [FieldOffset(0)] public KeyboardInput ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint type;
        public InputUnion union;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    private const uint InputMouse = 0, InputKeyboard = 1;
    private const uint MouseMoveFlag = 0x0001, MouseAbsolute = 0x8000,
        MouseLeftDown = 0x0002, MouseLeftUp = 0x0004,
        MouseRightDown = 0x0008, MouseRightUp = 0x0010,
        MouseMiddleDown = 0x0020, MouseMiddleUp = 0x0040,
        MouseWheel = 0x0800, MouseHWheel = 0x1000;
    private const uint KeyUp = 0x0002, KeyUnicode = 0x0004;

    private static void Send(params Input[] inputs)
    {
        if (inputs.Length == 0) return;
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent != inputs.Length)
            throw new AgentException(ErrorCodes.OsError,
                "SendInput fail hua (Win32 " + Marshal.GetLastWin32Error() +
                "). Kuch apps (bank/game/admin windows) automation rok sakti hain.");
    }

    private Input MouseAt(int x, int y, uint flags, int data = 0)
    {
        var screen = GetScreenSize();
        return new Input
        {
            type = InputMouse,
            union = new InputUnion
            {
                mi = new MouseInput
                {
                    dx = (int)Math.Round(x * 65535.0 / Math.Max(1, screen.Width - 1)),
                    dy = (int)Math.Round(y * 65535.0 / Math.Max(1, screen.Height - 1)),
                    mouseData = (uint)data,
                    dwFlags = flags | MouseAbsolute,
                },
            },
        };
    }

    private static (int X, int Y) CursorPos()
    {
        var p = Cursor.Position;
        return (p.X, p.Y);
    }

    public Task MouseMoveAsync(int x, int y, CancellationToken ct)
    {
        Send(MouseAt(x, y, MouseMoveFlag));
        return Task.CompletedTask;
    }

    public async Task MouseClickAsync(int? x, int? y, string button, int count, CancellationToken ct)
    {
        var (cx, cy) = (x ?? CursorPos().X, y ?? CursorPos().Y);
        var (down, up) = button switch
        {
            "right" => (MouseRightDown, MouseRightUp),
            "middle" => (MouseMiddleDown, MouseMiddleUp),
            _ => (MouseLeftDown, MouseLeftUp),
        };
        for (int i = 0; i < count; i++)
        {
            Send(MouseAt(cx, cy, MouseMoveFlag), MouseAt(cx, cy, down), MouseAt(cx, cy, up));
            if (count == 2 && i == 0) await Task.Delay(60, ct);
        }
    }

    public async Task MouseDragAsync(int fromX, int fromY, int toX, int toY,
        int durationMs, CancellationToken ct)
    {
        Send(MouseAt(fromX, fromY, MouseMoveFlag), MouseAt(fromX, fromY, MouseLeftDown));
        try
        {
            int steps = Math.Max(1, durationMs / 20);
            for (int i = 1; i <= steps; i++)
            {
                int x = fromX + (toX - fromX) * i / steps;
                int y = fromY + (toY - fromY) * i / steps;
                Send(MouseAt(x, y, MouseMoveFlag));
                await Task.Delay(20, ct);
            }
        }
        finally
        {
            // Cancel/error par bhi button chhute (audit).
            try { Send(MouseAt(toX, toY, MouseLeftUp)); } catch { }
        }
    }

    public Task MouseScrollAsync(int? x, int? y, int deltaY, int deltaX, CancellationToken ct)
    {
        var (cx, cy) = (x ?? CursorPos().X, y ?? CursorPos().Y);
        var inputs = new List<Input> { MouseAt(cx, cy, MouseMoveFlag) };
        if (deltaY != 0) inputs.Add(MouseAt(cx, cy, MouseWheel, deltaY * 120));
        if (deltaX != 0) inputs.Add(MouseAt(cx, cy, MouseHWheel, deltaX * 120));
        Send(inputs.ToArray());
        return Task.CompletedTask;
    }

    private static Input KeyInput(ushort vk, uint flags = 0, ushort scan = 0) => new()
    {
        type = InputKeyboard,
        union = new InputUnion
        {
            ki = new KeyboardInput { wVk = vk, wScan = scan, dwFlags = flags },
        },
    };

    public Task KeyboardTypeAsync(string text, CancellationToken ct)
    {
        var inputs = new List<Input>();
        foreach (char c in text)
        {
            if (c == '\r') continue;
            if (c == '\n')
            {
                inputs.Add(KeyInput(0x0D)); inputs.Add(KeyInput(0x0D, KeyUp));
            }
            else if (c == '\t')
            {
                inputs.Add(KeyInput(0x09)); inputs.Add(KeyInput(0x09, KeyUp));
            }
            else
            {
                inputs.Add(KeyInput(0, KeyUnicode, c));
                inputs.Add(KeyInput(0, KeyUnicode | KeyUp, c));
            }
            if (inputs.Count >= 200)
            {
                Send(inputs.ToArray());
                inputs.Clear();
            }
        }
        Send(inputs.ToArray());
        return Task.CompletedTask;
    }

    private static ushort VirtualKey(string key)
    {
        var k = key.Trim().ToLowerInvariant();
        if (k.Length == 1)
        {
            char c = char.ToUpperInvariant(k[0]);
            if (char.IsLetterOrDigit(c)) return c;
        }
        if (k.StartsWith("f") && int.TryParse(k[1..], out int f) && f is >= 1 and <= 12)
            return (ushort)(0x70 + f - 1);
        return k switch
        {
            "enter" or "return" => 0x0D,
            "esc" or "escape" => 0x1B,
            "tab" => 0x09,
            "space" => 0x20,
            "backspace" => 0x08,
            "delete" or "del" => 0x2E,
            "insert" => 0x2D,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" or "pgup" => 0x21,
            "pagedown" or "pgdn" => 0x22,
            "left" => 0x25, "up" => 0x26, "right" => 0x27, "down" => 0x28,
            "ctrl" or "control" => 0x11,
            "alt" => 0x12,
            "shift" => 0x10,
            "win" or "windows" or "meta" => 0x5B,
            "capslock" => 0x14,
            _ => throw new AgentException(ErrorCodes.InvalidCommand, "Unknown key: " + key),
        };
    }

    public Task KeyboardKeyAsync(string key, CancellationToken ct)
    {
        var vk = VirtualKey(key);
        Send(KeyInput(vk), KeyInput(vk, KeyUp));
        return Task.CompletedTask;
    }

    public Task KeyboardHotkeyAsync(IReadOnlyList<string> keys, CancellationToken ct)
    {
        var vks = keys.Select(VirtualKey).ToList();
        var inputs = vks.Select(vk => KeyInput(vk)).ToList();
        inputs.AddRange(vks.AsEnumerable().Reverse().Select(vk => KeyInput(vk, KeyUp)));
        Send(inputs.ToArray());
        return Task.CompletedTask;
    }

    // ---------------- clipboard (STA thread) ----------------

    private static T RunSta<T>(Func<T> action)
    {
        T? result = default;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(10)))
            throw new AgentException(ErrorCodes.Timeout,
                "Clipboard 10 second mein jawab nahi de raha.");
        if (error is not null)
            throw new AgentException(ErrorCodes.OsError, "Clipboard fail: " + error.Message);
        return result!;
    }

    public Task<string> ClipboardGetAsync(CancellationToken ct) =>
        Task.FromResult(RunSta(() => Clipboard.ContainsText() ? Clipboard.GetText() : ""));

    public Task ClipboardSetAsync(string text, CancellationToken ct)
    {
        RunSta<object?>(() => { Clipboard.SetText(text); return null; });
        return Task.CompletedTask;
    }

    // ---------------- apps / windows / processes ----------------

    public Task<string> AppOpenAsync(string target, string? args, CancellationToken ct)
    {
        var resolved = ResolveApp(target);
        if (resolved is null)
            throw new AgentException(ErrorCodes.OsError,
                $"'{target}' nahi mila: known jagah, registry aur Start Menu " +
                "check kar liya. Poora path dein ya app install check karein.");
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = resolved,
                Arguments = args ?? "",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            throw new AgentException(ErrorCodes.OsError,
                $"'{target}' ({resolved}) open nahi hua: {ex.Message}");
        }
        return Task.FromResult(resolved);
    }

    private static string? ResolveApp(string target)
    {
        var env = new Dictionary<string, string>
        {
            ["LOCALAPPDATA"] = Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            ["APPDATA"] = Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            ["PROGRAMFILES"] = Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFiles),
            ["PROGRAMFILESX86"] = Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFilesX86),
            ["SYSTEMROOT"] = Environment.GetFolderPath(
                Environment.SpecialFolder.Windows),
            ["USERPROFILE"] = Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile),
        };
        return AppResolver.Resolve(target, env, File.Exists,
            RegistryAppPath, StartMenuShortcuts());
    }

    private static string? RegistryAppPath(string exeName)
    {
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var key = hive.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exeName);
                if (key?.GetValue(null) is string path && path.Length > 0)
                    return path.Trim().Trim('"');
            }
            catch { /* registry is best-effort */ }
        }
        return null;
    }

    private static IEnumerable<string> StartMenuShortcuts()
    {
        foreach (var folder in new[]
        {
            Environment.SpecialFolder.StartMenu,
            Environment.SpecialFolder.CommonStartMenu,
        })
        {
            var root = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            string[] found;
            try
            {
                found = Directory.GetFiles(root, "*.lnk",
                    SearchOption.AllDirectories);
            }
            catch { continue; }
            foreach (var shortcut in found) yield return shortcut;
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmdShow);

    public Task<List<WindowInfo>> WindowListAsync(CancellationToken ct)
    {
        var windows = new List<WindowInfo>();
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
            var sb = new StringBuilder(512);
            GetWindowText(hWnd, sb, sb.Capacity);
            var title = sb.ToString();
            if (string.IsNullOrWhiteSpace(title)) return true;
            GetWindowThreadProcessId(hWnd, out uint pid);
            string processName = "";
            try { processName = Process.GetProcessById((int)pid).ProcessName; } catch { }
            windows.Add(new WindowInfo(hWnd.ToInt64(), title, processName, (int)pid));
            return true;
        }, IntPtr.Zero);
        return Task.FromResult(windows);
    }

    public async Task WindowFocusAsync(long? handle, string? titleContains, CancellationToken ct)
    {
        IntPtr target;
        if (handle is not null) target = new IntPtr(handle.Value);
        else
        {
            var windows = await WindowListAsync(ct);
            var match = windows.FirstOrDefault(w =>
                w.Title.Contains(titleContains ?? "", StringComparison.OrdinalIgnoreCase));
            if (match is null)
                throw new AgentException(ErrorCodes.NotFound,
                    "Window nahi mili: " + titleContains);
            target = new IntPtr(match.Handle);
        }
        ShowWindow(target, 9); // SW_RESTORE
        if (!SetForegroundWindow(target))
            throw new AgentException(ErrorCodes.OsError, "Window focus nahi hui.");
    }

    public Task<List<ProcessInfo>> ProcessListAsync(CancellationToken ct)
    {
        var list = new List<ProcessInfo>();
        foreach (var proc in Process.GetProcesses())
        {
            try { list.Add(new ProcessInfo(proc.Id, proc.ProcessName, proc.WorkingSet64)); }
            catch { }
            finally { proc.Dispose(); }
        }
        list.Sort((a, b) => b.WorkingSetBytes.CompareTo(a.WorkingSetBytes));
        return Task.FromResult(list);
    }

    public Task ProcessKillAsync(int pid, CancellationToken ct)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.Kill(entireProcessTree: false);
        }
        catch (ArgumentException)
        {
            throw new AgentException(ErrorCodes.NotFound, "Process nahi mila, PID " + pid);
        }
        catch (Exception ex)
        {
            throw new AgentException(ErrorCodes.OsError,
                "Process band nahi hua (admin rights chahiye ho sakte hain): " + ex.Message);
        }
        return Task.CompletedTask;
    }

    // ---------------- shell / files (Core helpers) ----------------

    public Task<ShellResult> ShellRunAsync(string shell, string script, string? cwd,
        int timeoutMs, CancellationToken ct) =>
        _shell.RunAsync(shell, script, cwd, timeoutMs, ct);

    /// <summary>
    /// Admin (elevated) shell: Verb=runas se Windows UAC prompt
    /// host ke laptop par ata hai; host khud "Yes" dabata hai ya
    /// admin password khud likhta hai. UAC secure desktop controller
    /// ko nazar nahi ata, woh click bhi nahi kar sakta. Host mana
    /// kare (1223) to saaf error. Elevated process ka output seedha
    /// redirect nahi hota, is liye output temp file mein likh kar
    /// wapas parha jata hai (file baad mein delete).
    /// </summary>
    public async Task<ShellResult> ShellRunElevatedAsync(string shell,
        string script, string? cwd, int timeoutMs, CancellationToken ct)
    {
        var stamp = Guid.NewGuid().ToString("N");
        var outPath = Path.Combine(Path.GetTempPath(),
            "pcagent-elevated-" + stamp + ".out");
        var errPath = Path.Combine(Path.GetTempPath(),
            "pcagent-elevated-" + stamp + ".err");
        var codePath = Path.Combine(Path.GetTempPath(),
            "pcagent-elevated-" + stamp + ".code");
        // Dono shell ek batch file se chalte hain taake stdout/
        // stderr/exit code temp file mein mehfooz ho jayein
        // (elevated process ka output seedha redirect nahi hota).
        var fileName = "cmd.exe";
        var batchPath = Path.Combine(Path.GetTempPath(),
            "pcagent-elevated-" + stamp + ".bat");
        string inner;
        if (shell == "cmd")
        {
            inner = script;
        }
        else
        {
            var encoded = Convert.ToBase64String(
                Encoding.Unicode.GetBytes(script));
            inner = "powershell.exe -NoProfile -ExecutionPolicy " +
                    "Bypass -EncodedCommand " + encoded;
        }
        await File.WriteAllTextAsync(batchPath,
            "@echo off\r\n" + inner +
            $"\r\necho %ERRORLEVEL% > \"{codePath}\"\r\n", ct);
        var arguments =
            $"/c \"\"{batchPath}\" > \"{outPath}\" 2> \"{errPath}\"\"";
        try
        {
            Process? proc;
            try
            {
                proc = Process.Start(new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    WorkingDirectory = string.IsNullOrWhiteSpace(cwd)
                        ? Environment.GetFolderPath(
                            Environment.SpecialFolder.UserProfile)
                        : cwd,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
            }
            catch (System.ComponentModel.Win32Exception ex)
                when (ex.NativeErrorCode == 1223)
            {
                throw new AgentException(ErrorCodes.ApprovalRequired,
                    "Host ne admin (UAC) ijazat nahi di, is liye admin " +
                    "command nahi chala. Host se baat karke dobara " +
                    "try karein.");
            }
            if (proc is null)
                throw new AgentException(ErrorCodes.OsError,
                    "Admin command shuru nahi hua.");
            using (proc)
            {
                using var timeoutCts =
                    CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(Math.Max(1000, timeoutMs));
                try
                {
                    await proc.WaitForExitAsync(timeoutCts.Token);
                }
                catch (OperationCanceledException)
                {
                    // Elevated process ko yahan se kill karna aksar
                    // mumkin nahi; jhooti kamyabi nahi dikhayenge.
                    throw new AgentException(ErrorCodes.Timeout,
                        "Admin command waqt par khatam nahi hua. Host " +
                        "ke laptop par woh ab bhi chal raha ho sakta hai.");
                }
            }
            string ReadCapped(string path)
            {
                try
                {
                    if (!File.Exists(path)) return "";
                    var text = File.ReadAllText(path);
                    return text.Length <= 256 * 1024
                        ? text
                        : text[..(256 * 1024)];
                }
                catch { return ""; }
            }
            var stdout = ReadCapped(outPath);
            var stderr = ReadCapped(errPath);
            var exitCode = 0;
            try
            {
                if (File.Exists(codePath))
                    int.TryParse(File.ReadAllText(codePath).Trim(),
                        out exitCode);
            }
            catch { }
            return new ShellResult(exitCode, stdout, stderr, false);
        }
        finally
        {
            foreach (var path in new[]
                     { outPath, errPath, codePath, batchPath })
            {
                try { File.Delete(path); } catch { }
            }
        }
    }

    /// <summary>Admin haq se app/installer kholo; UAC host dega.</summary>
    public Task<string> AppOpenElevatedAsync(string target,
        string? args, CancellationToken ct)
    {
        var resolved = ResolveApp(target) ?? target;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = resolved,
                Arguments = args ?? "",
                UseShellExecute = true,
                Verb = "runas",
            });
        }
        catch (System.ComponentModel.Win32Exception ex)
            when (ex.NativeErrorCode == 1223)
        {
            throw new AgentException(ErrorCodes.ApprovalRequired,
                "Host ne admin (UAC) ijazat nahi di, is liye '" +
                target + "' admin haq se nahi khula.");
        }
        catch (Exception ex)
        {
            throw new AgentException(ErrorCodes.OsError,
                $"'{target}' ({resolved}) admin haq se open nahi hua: " +
                ex.Message);
        }
        return Task.FromResult(resolved);
    }

    public Task<List<FileEntry>> FileListAsync(string path, CancellationToken ct) =>
        Task.FromResult(FileOps.List(path));
    public Task<FileReadResult> FileReadAsync(string path, int maxBytes, CancellationToken ct) =>
        Task.FromResult(FileOps.Read(path, maxBytes));
    public Task FileWriteAsync(string path, byte[] content, bool overwrite, CancellationToken ct)
    { FileOps.Write(path, content, overwrite); return Task.CompletedTask; }
    public Task FileCopyAsync(string from, string to, bool overwrite, CancellationToken ct)
    { FileOps.Copy(from, to, overwrite); return Task.CompletedTask; }
    public Task FileMoveAsync(string from, string to, bool overwrite, CancellationToken ct)
    { FileOps.Move(from, to, overwrite); return Task.CompletedTask; }
    public Task FileMkdirAsync(string path, CancellationToken ct)
    { FileOps.Mkdir(path); return Task.CompletedTask; }
    public Task FileDeleteAsync(string path, bool recursive, CancellationToken ct)
    { FileOps.Delete(path, recursive); return Task.CompletedTask; }
    public Task FileZipAsync(IReadOnlyList<string> sources, string zipPath, CancellationToken ct)
    { FileOps.Zip(sources, zipPath); return Task.CompletedTask; }
    public Task FileUnzipAsync(string zipPath, string destDir, CancellationToken ct)
    { FileOps.Unzip(zipPath, destDir); return Task.CompletedTask; }
    public Task<List<FileEntry>> FileSearchAsync(string root, string nameContains,
        int maxResults, CancellationToken ct) =>
        Task.FromResult(FileOps.Search(root, nameContains, maxResults));

    // ---------------- system info ----------------

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile,
            ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    public async Task<SystemInfoResult> SystemInfoAsync(CancellationToken ct)
    {
        double cpu = 0;
        if (GetSystemTimes(out long idle1, out long kernel1, out long user1))
        {
            await Task.Delay(250, ct);
            if (GetSystemTimes(out long idle2, out long kernel2, out long user2))
            {
                long total = (kernel2 - kernel1) + (user2 - user1);
                long idle = idle2 - idle1;
                if (total > 0) cpu = Math.Round(100.0 * (total - idle) / total, 1);
            }
        }
        var mem = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        GlobalMemoryStatusEx(ref mem);
        var disks = new List<DiskInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady)
                    disks.Add(new DiskInfo(drive.Name, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch { }
        }
        return new SystemInfoResult(
            System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            Environment.MachineName, cpu,
            (long)mem.ullTotalPhys, (long)mem.ullAvailPhys, disks,
            Environment.TickCount64 / 1000);
    }

    public Task<List<StartupEntry>> SystemStartupAsync(CancellationToken ct)
    {
        var entries = new List<StartupEntry>();
        foreach (var (hive, location) in new[]
        {
            (Registry.CurrentUser, "HKCU Run"),
            (Registry.LocalMachine, "HKLM Run"),
        })
        {
            try
            {
                using var key = hive.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run");
                if (key is null) continue;
                foreach (var name in key.GetValueNames())
                    entries.Add(new StartupEntry(name,
                        key.GetValue(name)?.ToString() ?? "", location));
            }
            catch { }
        }
        foreach (var folder in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
        })
        {
            try
            {
                if (Directory.Exists(folder))
                    foreach (var file in Directory.GetFiles(folder))
                        entries.Add(new StartupEntry(Path.GetFileName(file), file,
                            "Startup folder"));
            }
            catch { }
        }
        return Task.FromResult(entries);
    }

    private async Task<JsonElement?> RunFixedPowerShellJsonAsync(string script,
        int timeoutMs, CancellationToken ct)
    {
        var result = await _shell.RunAsync("powershell", script, null, timeoutMs, ct);
        if (string.IsNullOrWhiteSpace(result.Stdout)) return null;
        try { return JsonDocument.Parse(result.Stdout).RootElement.Clone(); }
        catch { return null; }
    }

    public async Task<List<ServiceEntry>> SystemServicesAsync(CancellationToken ct)
    {
        var json = await RunFixedPowerShellJsonAsync(
            "Get-CimInstance Win32_Service | Select-Object Name,DisplayName,State,StartMode | ConvertTo-Json -Compress",
            60000, ct);
        var services = new List<ServiceEntry>();
        if (json is null) return services;
        var items = json.Value.ValueKind == JsonValueKind.Array
            ? json.Value.EnumerateArray().ToList()
            : new List<JsonElement> { json.Value };
        foreach (var item in items)
        {
            string Get(string name) =>
                item.TryGetProperty(name, out var v) ? v.ToString() : "";
            services.Add(new ServiceEntry(Get("Name"), Get("DisplayName"),
                Get("State"), Get("StartMode")));
        }
        return services;
    }

    public async Task<List<EventEntry>> SystemEventsAsync(int count, CancellationToken ct)
    {
        var script =
            $"Get-WinEvent -FilterHashtable @{{LogName=@('System','Application');Level=@(1,2)}} " +
            $"-MaxEvents {count} -ErrorAction SilentlyContinue | " +
            "Select-Object @{n='TimeUtc';e={$_.TimeCreated.ToUniversalTime().ToString('o')}}," +
            "@{n='Level';e={$_.LevelDisplayName}},@{n='Source';e={$_.ProviderName}}," +
            "@{n='Message';e={($_.Message -replace '\\s+',' ').Substring(0,[Math]::Min(500,($_.Message -replace '\\s+',' ').Length))}} | " +
            "ConvertTo-Json -Compress";
        var json = await RunFixedPowerShellJsonAsync(script, 60000, ct);
        var events = new List<EventEntry>();
        if (json is null) return events;
        var items = json.Value.ValueKind == JsonValueKind.Array
            ? json.Value.EnumerateArray().ToList()
            : new List<JsonElement> { json.Value };
        foreach (var item in items)
        {
            string Get(string name) =>
                item.TryGetProperty(name, out var v) ? v.ToString() : "";
            events.Add(new EventEntry(Get("TimeUtc"), Get("Level"),
                Get("Source"), Get("Message")));
        }
        return events;
    }

    // ---------------- power ----------------

    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll")]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical,
        bool disableWakeEvent);

    public Task PowerAsync(string action, CancellationToken ct)
    {
        switch (action)
        {
            case "lock":
                if (!LockWorkStation())
                    throw new AgentException(ErrorCodes.OsError, "PC lock nahi hua.");
                break;
            case "sleep":
                if (!SetSuspendState(false, false, false))
                    throw new AgentException(ErrorCodes.OsError, "PC sleep nahi hua.");
                break;
            case "restart":
                RunShutdownExe("/r /t 5");
                break;
            case "shutdown":
                RunShutdownExe("/s /t 5");
                break;
            default:
                throw new AgentException(ErrorCodes.InvalidCommand, "Unknown power action: " + action);
        }
        return Task.CompletedTask;
    }

    private static void RunShutdownExe(string args)
    {
        using var proc = Process.Start(
            new ProcessStartInfo("shutdown.exe", args)
            { UseShellExecute = false, CreateNoWindow = true })
            ?? throw new AgentException(ErrorCodes.OsError,
                "shutdown.exe chal nahi saka.");
        if (!proc.WaitForExit(10000) || proc.ExitCode != 0)
            throw new AgentException(ErrorCodes.OsError,
                "PC band/restart ka hukum qabool nahi hua " +
                "(exit " + (proc.HasExited
                    ? proc.ExitCode.ToString() : "timeout") + ").");
    }

    // ---------------- security ----------------

    public async Task<SecurityStatusSnapshot> SecurityStatusAsync(CancellationToken ct)
    {
        var script =
            "$fw = (Get-NetFirewallProfile -ErrorAction SilentlyContinue | " +
            "Where-Object { $_.Enabled }).Count -gt 0; " +
            "$mp = Get-MpComputerStatus -ErrorAction SilentlyContinue; " +
            "[pscustomobject]@{ firewall = [bool]$fw; " +
            "defender = [bool]($mp -and $mp.AntivirusEnabled); " +
            "realtime = [bool]($mp -and $mp.RealTimeProtectionEnabled) } | ConvertTo-Json -Compress";
        try
        {
            var json = await RunFixedPowerShellJsonAsync(script, 30000, ct);
            if (json is null)
                return new SecurityStatusSnapshot(null, null, null,
                    "Firewall/Defender status nahi mil saka (PowerShell jawab khali).");
            bool? GetBool(string name) =>
                json.Value.TryGetProperty(name, out var v) &&
                v.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? v.GetBoolean() : null;
            return new SecurityStatusSnapshot(GetBool("firewall"), GetBool("defender"),
                GetBool("realtime"), "Windows Firewall + Defender snapshot (PowerShell).");
        }
        catch (Exception ex)
        {
            return new SecurityStatusSnapshot(null, null, null,
                "Firewall/Defender status fail: " + ex.Message);
        }
    }

    public async Task BlockIpAsync(string ip, CancellationToken ct)
    {
        if (!IPAddress.TryParse(ip, out _))
            throw new AgentException(ErrorCodes.InvalidCommand, "Valid IP nahi hai: " + ip);
        var psi = new ProcessStartInfo
        {
            FileName = "netsh.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("advfirewall");
        psi.ArgumentList.Add("firewall");
        psi.ArgumentList.Add("add");
        psi.ArgumentList.Add("rule");
        psi.ArgumentList.Add("name=PC Agent Block " + ip);
        psi.ArgumentList.Add("dir=in");
        psi.ArgumentList.Add("action=block");
        psi.ArgumentList.Add("remoteip=" + ip);
        using var proc = Process.Start(psi)
            ?? throw new AgentException(ErrorCodes.OsError, "netsh start nahi hua.");
        var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        if (proc.ExitCode != 0)
            throw new AgentException(ErrorCodes.OsError,
                "IP block nahi hua. Aksar is ke liye app ko Administrator ke tor par " +
                "chalana parta hai. netsh jawab: " + (stdout + stderr).Trim());
    }

    /// <summary>
    /// Best-effort suspicious-process heuristic: processes running from
    /// temp/AppData with established outbound connections to uncommon ports
    /// (netstat -ano). Heuristic only — many legit updaters match.
    /// </summary>
    public async Task<List<(string ProcessInfo, string Reason)>> FindSuspiciousProcessesAsync(
        CancellationToken ct)
    {
        var findings = new List<(string, string)>();
        try
        {
            var psi = new ProcessStartInfo("netstat.exe", "-ano")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null) return findings;
            var output = await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);

            var portsByPid = new Dictionary<int, List<int>>();
            foreach (var line in output.Split('\n'))
            {
                var parts = line.Split(new[] { ' ', '\t' },
                    StringSplitOptions.RemoveEmptyEntries);
                // TCP  local  remote  ESTABLISHED  pid
                if (parts.Length < 5 || parts[0] != "TCP" || parts[3] != "ESTABLISHED")
                    continue;
                var remote = parts[2];
                int colon = remote.LastIndexOf(':');
                if (colon < 0 || !int.TryParse(remote[(colon + 1)..], out int port)) continue;
                if (!int.TryParse(parts[4], out int pid)) continue;
                if (!portsByPid.TryGetValue(pid, out var list))
                    portsByPid[pid] = list = new List<int>();
                list.Add(port);
            }
            foreach (var (pid, ports) in portsByPid)
            {
                string? path = null;
                string name = pid.ToString();
                try
                {
                    using var p = Process.GetProcessById(pid);
                    name = p.ProcessName;
                    path = p.MainModule?.FileName;
                }
                catch { }
                if (SecurityMonitor.EvaluateProcessHeuristic(path, ports, out var reason))
                    findings.Add(($"{name} (PID {pid}) {path}", reason));
            }
        }
        catch { /* heuristic is best-effort */ }
        return findings;
    }

    // ---------------- health monitor sensors ----------------
    // Windows-runtime behaviour is compile-verified only until the live
    // PC test. Unknown sensors stay null (never treated as a fault).

    public async Task<HealthSignalSnapshot> HealthSignalsAsync(CancellationToken ct)
    {
        var script =
            "$ErrorActionPreference='SilentlyContinue'; " +
            "$tz = Get-CimInstance -Namespace root/wmi MSAcpi_ThermalZoneTemperature | " +
            "Select-Object -First 1; " +
            "$temp = if ($tz) { [math]::Round(($tz.CurrentTemperature / 10) - 273.15, 1) } else { $null }; " +
            "$cpu = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average; " +
            "$os = Get-CimInstance Win32_OperatingSystem; " +
            "$ram = if ($os.TotalVisibleMemorySize -gt 0) { [math]::Round(100 * (1 - $os.FreePhysicalMemory / $os.TotalVisibleMemorySize), 1) } else { $null }; " +
            "$disks = Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3'; " +
            "$freePct = $null; $freeBytes = $null; " +
            "foreach ($d in $disks) { if ($d.Size -gt 0) { $pct = 100 * $d.FreeSpace / $d.Size; " +
            "if ($null -eq $freePct -or $pct -lt $freePct) { $freePct = [math]::Round($pct,1); $freeBytes = $d.FreeSpace } } }; " +
            "$smart = Get-CimInstance -Namespace root/wmi MSStorageDriver_FailurePredictStatus; " +
            "$smartFail = if ($smart) { [bool]($smart | Where-Object { $_.PredictFailure }) } else { $null }; " +
            "$batt = Get-CimInstance Win32_Battery | Select-Object -First 1; " +
            "$fw = (Get-NetFirewallProfile | Where-Object { $_.Enabled }).Count -gt 0; " +
            "$mp = Get-MpComputerStatus; " +
            "$threats = Get-MpThreatDetection | Where-Object { $_.InitialDetectionTime -gt (Get-Date).AddHours(-24) }; " +
            "$since = (Get-Date).AddHours(-24); " +
            "$crit = @(Get-WinEvent -FilterHashtable @{LogName=@('System','Application');Level=@(1,2);StartTime=$since} -MaxEvents 50).Count; " +
            "$bsod = @(Get-WinEvent -FilterHashtable @{LogName='System';Id=@(1001,41);StartTime=$since} -MaxEvents 10).Count; " +
            "[pscustomobject]@{ temp=$temp; cpu=$cpu; ram=$ram; freePct=$freePct; freeBytes=$freeBytes; " +
            "smartFail=$smartFail; battery=$(if($batt){$batt.EstimatedChargeRemaining}else{$null}); " +
            "charging=$(if($batt){$batt.BatteryStatus -in 2,6,7,8,9}else{$null}); " +
            "firewall=[bool]$fw; defender=[bool]($mp -and $mp.AntivirusEnabled); " +
            "realtime=[bool]($mp -and $mp.RealTimeProtectionEnabled); " +
            "malware=[bool]($threats); criticalEvents=$crit; bsod=$bsod } | ConvertTo-Json -Compress";
        try
        {
            var json = await RunFixedPowerShellJsonAsync(script, 60000, ct);
            if (json is null)
                return new HealthSignalSnapshot(
                    Detail: "Health sensors nahi mil sakay (PowerShell jawab khali).");
            var j = json.Value;
            double? GetDouble(string name) =>
                j.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            long? GetLong(string name) =>
                j.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
            bool? GetBool(string name) =>
                j.TryGetProperty(name, out var v) &&
                v.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? v.GetBoolean() : null;
            int GetInt(string name) =>
                j.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
            return new HealthSignalSnapshot(
                CpuTempC: GetDouble("temp"),
                CpuLoadPercent: GetDouble("cpu"),
                RamUsedPercent: GetDouble("ram"),
                DiskFreePercent: GetDouble("freePct"),
                DiskFreeBytes: GetLong("freeBytes"),
                DiskSmartFailurePredicted: GetBool("smartFail"),
                BatteryPercent: GetDouble("battery"),
                BatteryCharging: GetBool("charging"),
                FirewallEnabled: GetBool("firewall"),
                DefenderEnabled: GetBool("defender"),
                DefenderRealTimeProtection: GetBool("realtime"),
                ActiveMalwareDetected: GetBool("malware") == true,
                CriticalEventCountRecent: GetInt("criticalEvents"),
                BsodPatternCountRecent: GetInt("bsod"),
                Detail: "Windows health snapshot (PowerShell/CIM). " +
                        "CPU temperature har PC par available nahi hota.");
        }
        catch (Exception ex)
        {
            return new HealthSignalSnapshot(
                Detail: "Health check fail: " + ex.Message);
        }
    }

    public async Task<List<string>> IsolateNetworkAsync(CancellationToken ct)
    {
        var script =
            "$names = @(Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | " +
            "ForEach-Object { $_.Name }); " +
            "foreach ($n in $names) { Disable-NetAdapter -Name $n -Confirm:$false " +
            "-ErrorAction SilentlyContinue }; " +
            "[pscustomobject]@{ adapters = $names } | ConvertTo-Json -Compress";
        var json = await RunFixedPowerShellJsonAsync(script, 60000, ct);
        var names = new List<string>();
        if (json is not null &&
            json.Value.TryGetProperty("adapters", out var arr))
        {
            if (arr.ValueKind == JsonValueKind.Array)
                names.AddRange(arr.EnumerateArray().Select(e => e.ToString()));
            else if (arr.ValueKind == JsonValueKind.String)
                names.Add(arr.ToString());
        }
        return names;
    }

    public async Task RestoreNetworkAsync(
        IReadOnlyList<string> adapters, CancellationToken ct)
    {
        foreach (var name in adapters)
        {
            // Adapter names come from our own persisted state; still
            // quote-escape before putting them in a fixed script.
            var safe = name.Replace("'", "''");
            await RunFixedPowerShellJsonAsync(
                $"Enable-NetAdapter -Name '{safe}' -Confirm:$false " +
                "-ErrorAction SilentlyContinue; " +
                "[pscustomobject]@{ok=$true} | ConvertTo-Json -Compress",
                30000, ct);
        }
    }

    public async Task<int> GracefulCloseAppsAsync(CancellationToken ct)
    {
        int asked = 0;
        int selfPid = Environment.ProcessId;
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == selfPid || proc.MainWindowHandle == IntPtr.Zero)
                    continue;
                var name = proc.ProcessName.ToLowerInvariant();
                if (name is "explorer" or "dwm" or "csrss" or "winlogon")
                    continue;
                if (proc.CloseMainWindow()) asked++;
            }
            catch { /* best effort, never force-kill */ }
            finally { proc.Dispose(); }
        }
        // Give apps a moment to save/close on their own.
        await Task.Delay(3000, ct);
        return asked;
    }

    /// <summary>
    /// Documented health-repair actions (fixed scripts only, no user
    /// input). Safe list runs automatically at boot; approval list runs
    /// only after fresh login + approval (dispatcher gate). Compile-only
    /// until the live PC test; several need Administrator and report
    /// failure honestly instead of faking success.
    /// </summary>
    public async Task<HealthRepairActionResult> RunHealthRepairAsync(
        string actionCode, CancellationToken ct)
    {
        string? script = actionCode switch
        {
            "reenable_defender_firewall" =>
                "Set-MpPreference -DisableRealtimeMonitoring $false " +
                "-ErrorAction SilentlyContinue; " +
                "Set-NetFirewallProfile -Profile Domain,Public,Private " +
                "-Enabled True -ErrorAction SilentlyContinue; " +
                "$mp = Get-MpComputerStatus -ErrorAction SilentlyContinue; " +
                "$fw = (Get-NetFirewallProfile | Where-Object Enabled).Count -gt 0; " +
                "[pscustomobject]@{ok=[bool]($mp -and $mp.RealTimeProtectionEnabled -and $fw); " +
                "detail='Defender/Firewall ON karne ki koshish hui.'} | ConvertTo-Json -Compress",
            "restart_failed_services" =>
                "$names = @('wuauserv','BITS','WinDefend','MpsSvc','EventLog','Schedule'); " +
                "$done = @(); foreach ($n in $names) { $s = Get-Service $n " +
                "-ErrorAction SilentlyContinue; if ($s -and $s.Status -ne 'Running') { " +
                "Start-Service $n -ErrorAction SilentlyContinue; $done += $n } }; " +
                "[pscustomobject]@{ok=$true; detail=('Services restart koshish: ' + " +
                "($done -join ', '))} | ConvertTo-Json -Compress",
            "defender_scan_quarantine" =>
                "Start-MpScan -ScanType QuickScan -ErrorAction SilentlyContinue; " +
                "$threats = @(Get-MpThreatDetection -ErrorAction SilentlyContinue | " +
                "Where-Object { $_.InitialDetectionTime -gt (Get-Date).AddHours(-24) }); " +
                "[pscustomobject]@{ok=$true; detail=('Defender quick scan ho gaya; " +
                "recent detections: ' + $threats.Count)} | ConvertTo-Json -Compress",
            "clear_temp_cache" =>
                "$paths = @($env:TEMP, \"$env:LOCALAPPDATA\\Temp\"); $removed = 0; " +
                "foreach ($p in $paths) { Get-ChildItem $p -Recurse -Force " +
                "-ErrorAction SilentlyContinue | ForEach-Object { try { " +
                "Remove-Item $_.FullName -Recurse -Force -ErrorAction Stop; " +
                "$removed++ } catch {} } }; " +
                "[pscustomobject]@{ok=$true; detail=(\"Temp/cache saaf: $removed items.\")} " +
                "| ConvertTo-Json -Compress",
            "free_disk_temp_only" =>
                "$paths = @($env:TEMP, \"$env:LOCALAPPDATA\\Temp\", " +
                "\"$env:WINDIR\\Temp\"); foreach ($p in $paths) { " +
                "Get-ChildItem $p -Recurse -Force -ErrorAction SilentlyContinue | " +
                "ForEach-Object { try { Remove-Item $_.FullName -Recurse -Force " +
                "-ErrorAction Stop } catch {} } }; " +
                "[pscustomobject]@{ok=$true; detail='Disk jagah sirf temp se khali ki gayi.'} " +
                "| ConvertTo-Json -Compress",
            "reduce_startup_load" =>
                "$run = 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Run'; " +
                "$bak = 'HKCU:\\Software\\PcAgent\\StartupBackup'; " +
                "New-Item $bak -Force | Out-Null; $moved = @(); " +
                "Get-ItemProperty $run -ErrorAction SilentlyContinue | " +
                "PSObject.Properties | Where-Object { $_.Name -match " +
                "'(Adobe|Spotify|Discord|Teams|OneDrive|Skype)' } | ForEach-Object { " +
                "Set-ItemProperty $bak $_.Name $_.Value; " +
                "Remove-ItemProperty $run $_.Name -ErrorAction SilentlyContinue; " +
                "$moved += $_.Name }; " +
                "[pscustomobject]@{ok=$true; detail=('Startup bojh kam: ' + " +
                "($moved -join ', ') + ' (backup registry mein mehfooz)')} " +
                "| ConvertTo-Json -Compress",
            "free_disk_user_files" =>
                "Clear-RecycleBin -Force -ErrorAction SilentlyContinue; " +
                "[pscustomobject]@{ok=$true; detail='Recycle Bin khali kar diya gaya.'} " +
                "| ConvertTo-Json -Compress",
            "driver_install" =>
                "$session = New-Object -ComObject Microsoft.Update.Session; " +
                "$searcher = $session.CreateUpdateSearcher(); " +
                "$result = $searcher.Search(\"IsInstalled=0 and Type='Driver'\"); " +
                "[pscustomobject]@{ok=$true; detail=('Driver updates mile: ' + " +
                "$result.Updates.Count + '. Install Windows Update se hoga.')} " +
                "| ConvertTo-Json -Compress",
            _ => null,
        };
        if (script is null)
            return new HealthRepairActionResult(false,
                "Unknown repair action: " + actionCode);
        try
        {
            var json = await RunFixedPowerShellJsonAsync(script, 600000, ct);
            if (json is null)
                return new HealthRepairActionResult(false,
                    "Repair script ka jawab nahi mila (admin zaroorat ho sakti hai).");
            bool ok = json.Value.TryGetProperty("ok", out var okEl) &&
                      okEl.ValueKind == JsonValueKind.True;
            string detail = json.Value.TryGetProperty("detail", out var d)
                ? d.ToString() : "";
            return new HealthRepairActionResult(ok, detail);
        }
        catch (Exception ex)
        {
            return new HealthRepairActionResult(false, ex.Message);
        }
    }

    // ---------------- "har cheez ka khyal" guardian signals ----------------
    // Har field best-effort: jo na mile woh null = "maloom nahi",
    // andaza kabhi nahi. Saaray PowerShell scripts fixed hain, koi
    // user input script mein nahi jata. Compile-verified only until
    // the live PC test.

    private static readonly HttpClient CareHttp = new()
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public async Task<CareSnapshot> CareSignalsAsync(bool deep,
        CancellationToken ct)
    {
        // Bhaari checks saath saath chalte hain taake gehra check bhi
        // dispatcher ki 5-minute hadd ke andar rahe.
        var healthTask = HealthSignalsAsync(ct);
        var defenderTask = DefenderScanAgeDaysAsync(ct);
        var internetTask = InternetOnlineAsync(ct);
        var tempTask = Task.Run(() => TempBytes(ct),
            CancellationToken.None);
        var recycleTask = Task.Run(() => RecycleBinBytes(ct),
            CancellationToken.None);
        var updateTask = deep ? WindowsUpdateAsync(ct) : null;
        var driverTask = deep ? DriversAsync(ct) : null;

        int? startup = null;
        try { startup = (await SystemStartupAsync(ct)).Count; }
        catch { /* maloom nahi */ }

        var health = await healthTask;
        var defenderAge = await defenderTask;
        var internet = await internetTask;
        var temp = await tempTask;
        var recycle = await recycleTask;
        (int? Pending, bool? Restart) update = (null, null);
        (int? Problem, int? Old) drivers = (null, null);
        if (updateTask is not null) update = await updateTask;
        if (driverTask is not null) drivers = await driverTask;

        var unknown = new List<string>();
        if (startup is null) unknown.Add("startup");
        if (internet is null) unknown.Add("internet");
        if (temp is null) unknown.Add("temp size");
        if (recycle is null) unknown.Add("Recycle Bin size");
        if (defenderAge is null) unknown.Add("Defender scan age");
        if (deep && update.Pending is null) unknown.Add("Windows Update");
        if (deep && update.Restart is null) unknown.Add("restart-required");
        if (deep && drivers.Problem is null) unknown.Add("drivers");
        var detail =
            "Care snapshot (health sensors + startup/internet/safai" +
            (deep ? " + Windows Update/drivers" : "") + ")." +
            (unknown.Count > 0
                ? " Maloom nahi: " + string.Join(", ", unknown) + "."
                : "");
        var extra = new CareExtraSignals(
            WindowsUpdatePending: update.Pending,
            WindowsUpdateRestartRequired: update.Restart,
            DriverProblemCount: drivers.Problem,
            DriverOldCount: drivers.Old,
            StartupEntryCount: startup,
            InternetOnline: internet,
            TempBytes: temp,
            RecycleBinBytes: recycle,
            DefenderScanAgeDays: defenderAge,
            UptimeDays: Math.Round(
                Environment.TickCount64 / 86400000.0, 2),
            Detail: detail);
        return new CareSnapshot(health, extra,
            DateTimeOffset.UtcNow.ToString("o"), deep);
    }

    /// <summary>Internet check: Windows wala NCSI test address.
    /// Network adapter hi band ho ya jawab na aye to false (check ka
    /// nateeja hai, andaza nahi); check cancel ho jaye to null.</summary>
    private static async Task<bool?> InternetOnlineAsync(
        CancellationToken ct)
    {
        try
        {
            if (!NetworkInterface.GetIsNetworkAvailable()) return false;
        }
        catch { return null; }
        try
        {
            using var timeout = CancellationTokenSource
                .CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            using var response = await CareHttp.GetAsync(
                "http://www.msftconnecttest.com/connecttest.txt",
                timeout.Token);
            var body = await response.Content
                .ReadAsStringAsync(timeout.Token);
            // Captive portal par jawab kuch aur hota hai: internet
            // asal mein band/mahdood hai.
            return body.Trim() == "Microsoft Connect Test";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch { return false; }
    }

    private async Task<double?> DefenderScanAgeDaysAsync(
        CancellationToken ct)
    {
        var script =
            "$mp = Get-MpComputerStatus -ErrorAction SilentlyContinue; " +
            "if (-not $mp) { [pscustomobject]@{ageDays=$null} | " +
            "ConvertTo-Json -Compress } else { " +
            "$last = @($mp.QuickScanEndTime, $mp.FullScanEndTime) | " +
            "Where-Object { $_ } | Sort-Object -Descending | " +
            "Select-Object -First 1; " +
            "$age = if ($last) { [math]::Round(" +
            "((Get-Date) - $last).TotalDays, 1) } else { $null }; " +
            "[pscustomobject]@{ageDays=$age} | ConvertTo-Json -Compress }";
        try
        {
            var json = await RunFixedPowerShellJsonAsync(script, 30000, ct);
            if (json is not null &&
                json.Value.TryGetProperty("ageDays", out var v) &&
                v.ValueKind == JsonValueKind.Number)
                return v.GetDouble();
        }
        catch { /* maloom nahi (scan kabhi na hua ho to bhi null) */ }
        return null;
    }

    private async Task<(int? Pending, bool? Restart)> WindowsUpdateAsync(
        CancellationToken ct)
    {
        bool? restart = null;
        try
        {
            using var rebootRequired = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\" +
                @"WindowsUpdate\Auto Update\RebootRequired");
            using var rebootPending = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\" +
                @"Component Based Servicing\RebootPending");
            restart = rebootRequired is not null ||
                      rebootPending is not null;
        }
        catch { restart = null; }
        int? pending = null;
        var script =
            "$session = New-Object -ComObject Microsoft.Update.Session; " +
            "$searcher = $session.CreateUpdateSearcher(); " +
            "$result = $searcher.Search('IsInstalled=0 and IsHidden=0'); " +
            "[pscustomobject]@{pending=$result.Updates.Count} | " +
            "ConvertTo-Json -Compress";
        try
        {
            var json = await RunFixedPowerShellJsonAsync(script, 180000, ct);
            if (json is not null &&
                json.Value.TryGetProperty("pending", out var v) &&
                v.ValueKind == JsonValueKind.Number)
                pending = v.GetInt32();
        }
        catch { pending = null; }
        return (pending, restart);
    }

    private async Task<(int? Problem, int? Old)> DriversAsync(
        CancellationToken ct)
    {
        // Purana driver = 5 saal se purani date, Microsoft ke generic
        // driver ginti mein nahi (woh hamesha purane lagte hain).
        var script =
            "$entities = @(Get-CimInstance Win32_PnPEntity " +
            "-ErrorAction SilentlyContinue); " +
            "$problem = if ($entities.Count -gt 0) { " +
            "@($entities | Where-Object { " +
            "$_.ConfigManagerErrorCode -ne 0 }).Count } else { $null }; " +
            "$signed = @(Get-CimInstance Win32_PnPSignedDriver " +
            "-ErrorAction SilentlyContinue); " +
            "$cutoff = (Get-Date).AddYears(-5); " +
            "$old = if ($signed.Count -gt 0) { @($signed | Where-Object { " +
            "$_.DriverDate -and $_.DriverDate -lt $cutoff -and " +
            "$_.DriverProviderName -ne 'Microsoft' }).Count } " +
            "else { $null }; " +
            "[pscustomobject]@{problem=$problem; old=$old} | " +
            "ConvertTo-Json -Compress";
        try
        {
            var json = await RunFixedPowerShellJsonAsync(script, 90000, ct);
            if (json is null) return (null, null);
            int? Get(string name) =>
                json.Value.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
            return (Get("problem"), Get("old"));
        }
        catch { return (null, null); }
    }

    private static long? TempBytes(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        var paths = new List<string> { Path.GetTempPath() };
        var windows = Environment.GetFolderPath(
            Environment.SpecialFolder.Windows);
        if (windows.Length > 0)
            paths.Add(Path.Combine(windows, "Temp"));
        long total = 0;
        foreach (var path in paths.Distinct(
                     StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(path)) continue;
            var size = DirectorySizeBytes(path, deadline, ct);
            if (size is null) return null; // adhoora size nahi dikhana
            total += size.Value;
        }
        return total;
    }

    private static long? RecycleBinBytes(CancellationToken ct)
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (string.IsNullOrEmpty(root)) return null;
            var bin = Path.Combine(root, "$Recycle.Bin");
            // Sirf is user ka Recycle Bin (doosray users ke folder
            // par permission nahi hoti, size adhoora ho jata).
            string? sid = null;
            try { sid = WindowsIdentity.GetCurrent().User?.Value; }
            catch { /* SID na mile to poora bin */ }
            var target = sid is not null
                ? Path.Combine(bin, sid) : bin;
            if (!Directory.Exists(target)) return 0;
            return DirectorySizeBytes(target,
                DateTime.UtcNow.AddSeconds(20), ct);
        }
        catch { return null; }
    }

    /// <summary>Folder ka kul size. Koi hissa parha na ja sakay ya
    /// waqt khatam ho jaye to null (adhoora size asal keh kar nahi
    /// dikhana). Junction/symlink ke peeche nahi jata.</summary>
    private static long? DirectorySizeBytes(string path,
        DateTime deadlineUtc, CancellationToken ct)
    {
        long total = 0;
        long seen = 0;
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            try
            {
                foreach (var entry in new DirectoryInfo(dir)
                             .EnumerateFileSystemInfos())
                {
                    if ((++seen & 511) == 0 &&
                        (ct.IsCancellationRequested ||
                         DateTime.UtcNow > deadlineUtc))
                        return null;
                    if (entry is DirectoryInfo sub)
                    {
                        if ((sub.Attributes &
                             FileAttributes.ReparsePoint) == 0)
                            stack.Push(sub.FullName);
                    }
                    else if (entry is FileInfo file)
                        total += file.Length;
                }
            }
            catch { return null; }
        }
        return total;
    }

    /// <summary>Documents/Desktop size report (sirf report, copy
    /// kabhi khud shuru nahi hoti). Na parha ja sakay to null bytes.</summary>
    public async Task<List<(string Name, string Path, long? Bytes)>>
        CareFolderReportAsync(CancellationToken ct)
    {
        var folders = new[]
        {
            ("Documents", Environment.GetFolderPath(
                Environment.SpecialFolder.MyDocuments)),
            ("Desktop", Environment.GetFolderPath(
                Environment.SpecialFolder.Desktop)),
        };
        var tasks = folders.Select(f => Task.Run(() =>
        {
            long? bytes = null;
            if (!string.IsNullOrWhiteSpace(f.Item2) &&
                Directory.Exists(f.Item2))
                bytes = DirectorySizeBytes(f.Item2,
                    DateTime.UtcNow.AddSeconds(100), ct);
            return (f.Item1, f.Item2 ?? "", bytes);
        }, CancellationToken.None)).ToArray();
        return (await Task.WhenAll(tasks)).ToList();
    }

    /// <summary>Incremental backup: sirf nayi/badli files copy hoti
    /// hain, har folder destination ke andar apne naam ke subfolder
    /// mein, destination se kuch delete kabhi nahi hota. Ghalti par
    /// baaki copy jaari rehti hai aur detail mein sach likha aata hai.</summary>
    public async Task<(bool Ok, string Detail, int Files, long Bytes)>
        RunCareBackupAsync(CareBackupConfig config, CancellationToken ct) =>
        await Task.Run(() => RunCareBackup(config, ct),
            CancellationToken.None);

    private static (bool Ok, string Detail, int Files, long Bytes)
        RunCareBackup(CareBackupConfig config, CancellationToken ct)
    {
        var destRoot = (config.Destination ?? "").Trim();
        if (destRoot.Length == 0)
            return (false, "Backup ki jagah set nahi hai.", 0, 0);
        try { Directory.CreateDirectory(destRoot); }
        catch (Exception ex)
        {
            return (false, "Backup ki jagah nahi ban saki (" +
                           destRoot + "): " + ex.Message, 0, 0);
        }
        var destFull = Path.GetFullPath(destRoot).TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        int files = 0, unchanged = 0, skippedLinks = 0, errorCount = 0;
        long bytes = 0;
        var errors = new List<string>();
        void NoteError(string message)
        {
            errorCount++;
            if (errors.Count < 5) errors.Add(message);
        }
        var usedNames = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var folder in config.Folders)
        {
            var src = (folder ?? "").Trim();
            if (src.Length == 0) continue;
            if (!Directory.Exists(src))
            {
                NoteError("Folder nahi mila: " + src);
                continue;
            }
            var srcFull = Path.GetFullPath(src).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            // Destination source ke andar (ya source destination ke
            // andar) ho to copy khud ko hi copy karne lagegi.
            if (destFull.Equals(srcFull, StringComparison.OrdinalIgnoreCase) ||
                destFull.StartsWith(srcFull + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase) ||
                srcFull.StartsWith(destFull + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                NoteError("Backup ki jagah is folder ke andar/bahar " +
                          "takra rahi hai, yah folder chhor diya: " + src);
                continue;
            }
            var name = Path.GetFileName(srcFull);
            if (name.Length == 0) // drive root, masalan D:\
                name = srcFull.TrimEnd(':') + "_drive";
            foreach (var bad in Path.GetInvalidFileNameChars())
                name = name.Replace(bad, '_');
            var unique = name;
            for (int i = 2; !usedNames.Add(unique); i++)
                unique = name + " (" + i + ")";
            var destDir = Path.Combine(destFull, unique);
            var stack = new Stack<(string Src, string Dst)>();
            stack.Push((srcFull, destDir));
            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested)
                    return (false,
                        "Backup beech mein ruk gaya (cancel). Ab tak " +
                        files + " files copy ho chuki hain; destination " +
                        "se kuch delete nahi hua.", files, bytes);
                var (srcDir, dstDir) = stack.Pop();
                try { Directory.CreateDirectory(dstDir); }
                catch (Exception ex)
                {
                    NoteError(dstDir + ": " + ex.Message);
                    continue;
                }
                List<FileSystemInfo> entries;
                try
                {
                    entries = new DirectoryInfo(srcDir)
                        .EnumerateFileSystemInfos().ToList();
                }
                catch (Exception ex)
                {
                    NoteError(srcDir + ": " + ex.Message);
                    continue;
                }
                foreach (var entry in entries)
                {
                    if (ct.IsCancellationRequested)
                        return (false,
                            "Backup beech mein ruk gaya (cancel). Ab tak " +
                            files + " files copy ho chuki hain; " +
                            "destination se kuch delete nahi hua.",
                            files, bytes);
                    if (entry is DirectoryInfo sub)
                    {
                        if ((sub.Attributes &
                             FileAttributes.ReparsePoint) != 0)
                        {
                            skippedLinks++;
                            continue;
                        }
                        stack.Push((sub.FullName,
                            Path.Combine(dstDir, sub.Name)));
                    }
                    else if (entry is FileInfo file)
                    {
                        var target = Path.Combine(dstDir, file.Name);
                        try
                        {
                            var existing = new FileInfo(target);
                            bool copy = !existing.Exists ||
                                existing.Length != file.Length ||
                                file.LastWriteTimeUtc >
                                existing.LastWriteTimeUtc.AddSeconds(1);
                            if (!copy) { unchanged++; continue; }
                            File.Copy(file.FullName, target,
                                overwrite: true);
                            File.SetLastWriteTimeUtc(target,
                                file.LastWriteTimeUtc);
                            files++;
                            bytes += file.Length;
                        }
                        catch (Exception ex)
                        {
                            NoteError(file.FullName + ": " + ex.Message);
                        }
                    }
                }
            }
        }
        var notes = new List<string>();
        if (unchanged > 0)
            notes.Add(unchanged + " files pehle se mojood theen, " +
                      "dobara copy nahi huin.");
        if (skippedLinks > 0)
            notes.Add(skippedLinks + " shortcut/junction folder " +
                      "chhor diye gaye.");
        notes.Add("Destination se kuch delete nahi hua.");
        if (errorCount > 0)
            return (false,
                errorCount + " cheezein copy nahi ho sakin. " +
                "Pehli ghaltiyan: " + string.Join("; ", errors) + ". " +
                string.Join(" ", notes), files, bytes);
        return (true, string.Join(" ", notes), files, bytes);
    }

    // ---------------- v0.7.6 wake schedule ----------------
    // Wake timer (Task Scheduler WakeToRun) hibernate/sleep se
    // jagata hai. Full shutdown (S5) se sirf BIOS RTC alarm /
    // Wake-on-AC jagata hai, jo Windows se set nahi hota — wahan
    // saaf note, jhoota dawa nahi.

    public async Task<WakeScheduleResult> ScheduleWakeAsync(
        WakePlan plan, CancellationToken ct)
    {
        var local = plan.WakeAtUtc.ToLocalTime();
        var when = local.ToString("yyyy-MM-ddTHH:mm:ss");
        var exe = (Environment.ProcessPath ?? "").Replace("'", "''");
        var script =
            "$ErrorActionPreference='Stop'; " +
            "try { " +
            $"$at = [datetime]'{when}'; " +
            "$action = New-ScheduledTaskAction -Execute '" + exe + "'; " +
            "$trigger = New-ScheduledTaskTrigger -Once -At $at; " +
            "$settings = New-ScheduledTaskSettingsSet -WakeToRun " +
            "-AllowStartIfOnBatteries -DontStopIfGoingOnBatteries " +
            "-StartWhenAvailable; " +
            "Register-ScheduledTask -TaskName 'PCAgentWake' " +
            "-Action $action -Trigger $trigger -Settings $settings " +
            "-Force | Out-Null; " +
            "$hib = (powercfg /a) -join ' '; " +
            "$hibOk = $hib -match 'Hibernate' -and " +
            "$hib -notmatch 'Hibernate has not been enabled'; " +
            "[pscustomobject]@{ ok=$true; hibernate=[bool]$hibOk } " +
            "| ConvertTo-Json -Compress " +
            "} catch { [pscustomobject]@{ ok=$false; " +
            "error=$_.Exception.Message } | ConvertTo-Json -Compress }";
        try
        {
            var json = await RunFixedPowerShellJsonAsync(
                script, 60000, ct);
            if (json is { } j &&
                j.TryGetProperty("ok", out var ok) &&
                ok.ValueKind == JsonValueKind.True)
            {
                var hib = j.TryGetProperty("hibernate", out var h) &&
                    h.ValueKind == JsonValueKind.True;
                return new WakeScheduleResult(true, "wake_timer",
                    plan.NoteUrdu + " Wake schedule lag gaya: " +
                    local.ToString("dd MMM, hh:mm tt") +
                    (hib
                        ? " (hibernate se khud on hoga)."
                        : " — lekin hibernate available nahi, is " +
                          "liye full shutdown se on honay ke liye " +
                          "BIOS mein RTC alarm / Wake-on-AC on " +
                          "karna hoga."));
            }
            var err = json is { } e &&
                e.TryGetProperty("error", out var ev)
                ? ev.ToString() : "jawab nahi mila";
            return new WakeScheduleResult(false, "bios_note",
                "Wake schedule Windows se nahi lag saka (" + err +
                "). BIOS mein RTC alarm / Wake-on-AC on karein, " +
                "warna PC khud on karna hoga. Kaam checkpoint " +
                "mehfooz hai, on honay par wahin se start hoga.");
        }
        catch (Exception ex)
        {
            return new WakeScheduleResult(false, "bios_note",
                "Wake schedule nahi lag saka: " + ex.Message +
                " BIOS mein RTC alarm / Wake-on-AC on karein, " +
                "warna PC khud on karna hoga.");
        }
    }

    public Task<bool> HibernateAsync(CancellationToken ct)
    {
        // SetSuspendState(hibernate=true, force=false,
        // disableWakeEvent=false): wake timer jagayega.
        try
        {
            return Task.FromResult(
                SetSuspendState(true, false, false));
        }
        catch { return Task.FromResult(false); }
    }

    // ---------------- v0.7.5 live health + Editing Mode ----------------
    // Har 3 second ka halka sample: PowerShell nahi, seedha Win32.
    // CPU pichle sample se delta, RAM GlobalMemoryStatusEx, disk
    // free DriveInfo, GPU PDH counter (mile to), temperature kabhi
    // kabhi WMI se cache (har sample par bhaari nahi).

    private long _lastIdle, _lastKernel, _lastUser;
    private bool _cpuPrimed;
    private double? _cachedTempC;
    private DateTimeOffset _tempAt = DateTimeOffset.MinValue;
    private double? _cachedGpu;
    private DateTimeOffset _gpuAt = DateTimeOffset.MinValue;

    public async Task<LiveHealthSample> LiveHealthAsync(
        CancellationToken ct)
    {
        double? cpu = null;
        if (GetSystemTimes(out long idle, out long kernel,
                out long user))
        {
            if (_cpuPrimed)
            {
                long total = (kernel - _lastKernel) +
                    (user - _lastUser);
                long idleDelta = idle - _lastIdle;
                if (total > 0)
                    cpu = Math.Round(Math.Clamp(
                        100.0 * (total - idleDelta) / total, 0, 100), 1);
            }
            _lastIdle = idle; _lastKernel = kernel; _lastUser = user;
            _cpuPrimed = true;
        }
        double? ramPct = null; long? ramUsed = null, ramTotal = null;
        var mem = new MemoryStatusEx
        { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
        {
            ramTotal = (long)mem.ullTotalPhys;
            ramUsed = (long)(mem.ullTotalPhys - mem.ullAvailPhys);
            ramPct = Math.Round(100.0 * ramUsed.Value /
                ramTotal.Value, 1);
        }
        double? diskFreePct = null;
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.TotalSize <= 0) continue;
                var pct = 100.0 * drive.AvailableFreeSpace /
                    drive.TotalSize;
                if (diskFreePct is null || pct < diskFreePct)
                    diskFreePct = Math.Round(pct, 1);
            }
            catch { }
        }
        var editing = "";
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (EditingMode.IsEditingApp(proc.ProcessName))
                { editing = proc.ProcessName; break; }
            }
            catch { }
            finally { proc.Dispose(); }
        }
        // GPU har sample par PDH se (halka), temperature 60s cache.
        if (DateTimeOffset.UtcNow - _gpuAt >
            TimeSpan.FromSeconds(6))
        {
            _gpuAt = DateTimeOffset.UtcNow;
            _cachedGpu = TryGpuPercent();
        }
        if (DateTimeOffset.UtcNow - _tempAt >
            TimeSpan.FromSeconds(60))
        {
            _tempAt = DateTimeOffset.UtcNow;
            try
            {
                var json = await RunFixedPowerShellJsonAsync(
                    "$tz = Get-CimInstance -Namespace root/wmi " +
                    "MSAcpi_ThermalZoneTemperature " +
                    "-ErrorAction SilentlyContinue | " +
                    "Select-Object -First 1; " +
                    "[pscustomobject]@{ temp = if ($tz) { " +
                    "[math]::Round(($tz.CurrentTemperature / 10) " +
                    "- 273.15, 1) } else { $null } } | " +
                    "ConvertTo-Json -Compress", 20000, ct);
                _cachedTempC = json is { } j &&
                    j.TryGetProperty("temp", out var v) &&
                    v.ValueKind == JsonValueKind.Number
                    ? v.GetDouble() : null;
            }
            catch { _cachedTempC = null; }
        }
        return new LiveHealthSample(DateTimeOffset.UtcNow,
            CpuPercent: cpu, RamUsedPercent: ramPct,
            RamUsedBytes: ramUsed, RamTotalBytes: ramTotal,
            DiskFreePercent: diskFreePct, GpuPercent: _cachedGpu,
            CpuTempC: _cachedTempC,
            EditingRunning: editing.Length > 0,
            EditingApp: editing);
    }

    // PDH GPU Engine utilization (Task Manager wala counter).
    // Na mile to null — jhoota number kabhi nahi.
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? dataSource,
        IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query,
        string fullCounterPath, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArray(
        IntPtr counter, uint format, ref uint bufferSize,
        out uint itemCount, IntPtr itemBuffer);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PdhCounterValueItem
    {
        public IntPtr Name;
        public uint CStatus;
        public double DoubleValue;
    }

    private static double? TryGpuPercent()
    {
        IntPtr query = IntPtr.Zero;
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0)
                return null;
            if (PdhAddEnglishCounter(query,
                    @"\GPU Engine(*)\Utilization Percentage",
                    IntPtr.Zero, out var counter) != 0)
                return null;
            if (PdhCollectQueryData(query) != 0) return null;
            uint size = 0;
            // Pehle size maloom karo, phir asal data.
            PdhGetFormattedCounterArray(counter, 0x00000200,
                ref size, out _, IntPtr.Zero);
            if (size == 0) return null;
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(counter, 0x00000200,
                        ref size, out var count, buffer) != 0)
                    return null;
                double total = 0;
                var itemSize = Marshal.SizeOf<PdhCounterValueItem>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<
                        PdhCounterValueItem>(buffer + i * itemSize);
                    if (item.CStatus == 0 &&
                        double.IsFinite(item.DoubleValue))
                        total += item.DoubleValue;
                }
                return Math.Round(Math.Clamp(total, 0, 100), 1);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { return null; }
        finally
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
        }
    }

    public Task<List<RunningAppInfo>> RunningAppsAsync(
        CancellationToken ct)
    {
        var list = new List<RunningAppInfo>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                string path = "", title = "";
                try { path = proc.MainModule?.FileName ?? ""; }
                catch { }
                try { title = proc.MainWindowTitle ?? ""; }
                catch { }
                list.Add(new RunningAppInfo(proc.Id,
                    proc.ProcessName, path, title,
                    proc.WorkingSet64));
            }
            catch { }
            finally { proc.Dispose(); }
        }
        return Task.FromResult(list);
    }

    public Task CloseAppAsync(int pid, CancellationToken ct)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            // Khuli window wala kaam planner pehle hi rok chuka
            // hai; yahan bhi dobara check (doosri hifazat).
            if (!string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                throw new AgentException(ErrorCodes.OsError,
                    "Khuli window wala app band nahi kiya gaya.");
            proc.Kill(entireProcessTree: false);
        }
        catch (ArgumentException) { /* pehle hi band hai */ }
        return Task.CompletedTask;
    }

    public Task StartAppAsync(string exePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(exePath) ||
            !File.Exists(exePath))
            throw new AgentException(ErrorCodes.NotFound,
                "Wapas on karne wali file nahi mili: " + exePath);
        Process.Start(new ProcessStartInfo(exePath)
        {
            UseShellExecute = true,
            WorkingDirectory =
                Path.GetDirectoryName(exePath) ?? "",
        });
        return Task.CompletedTask;
    }
}
