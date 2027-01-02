using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PcAgent.Core;

// Hand-rolled test runner (no xUnit/NuGet). Prints PASS/FAIL per test,
// summary count, exit code non-zero on any failure.

var tests = new List<(string Name, Func<Task> Run)>();
void Test(string name, Action run) =>
    tests.Add((name, () => { run(); return Task.CompletedTask; }));
void TestAsync(string name, Func<Task> run) => tests.Add((name, run));

static void Assert(bool condition, string message = "")
{
    if (!condition) throw new Exception("Assert failed. " + message);
}
static void AssertEq<T>(T expected, T actual, string message = "")
{
    if (!Equals(expected, actual))
        throw new Exception($"Expected [{expected}] got [{actual}]. {message}");
}
static byte[] Hex(string hex) => Convert.FromHexString(hex);
static string HexOf(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

string tempRoot = Path.Combine(Path.GetTempPath(), "pcagent-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tempRoot);
string TempDir(string name)
{
    var d = Path.Combine(tempRoot, name);
    Directory.CreateDirectory(d);
    return d;
}

(CommandDispatcher Dispatcher, FakeOs Os, EmergencyStopState Stop) MakeDispatcher(
    ActivityLog? log = null, RateLimiter? rate = null, LoginSessionState? session = null,
    TaskCheckpointManager? tasks = null, WorkspaceManager? workspaces = null,
    ConnectorRegistry? connectors = null, HealthMonitor? health = null,
    ShellManager? shell = null, AgentSettings? settings = null,
    CommentReplyGuard? commentGuard = null,
    WorkStatusTracker? workStatus = null, EmergencyStopState? stop = null,
    RemoteHelpHostManager? remoteHelp = null,
    Func<CommandObj, string, Task<bool>>? remoteHelpApproval = null)
{
    var os = new FakeOs();
    stop ??= new EmergencyStopState();
    // Default: logged-in + fresh session, so other tests exercise the
    // command itself. Login-gate tests pass an explicit session state.
    session ??= LoggedInSession();
    settings ??= new AgentSettings { LoginEmail = "aamir@gmail.com" };
    var dispatcher = new CommandDispatcher(new DispatcherOptions
    {
        Os = os,
        RemoteHelp = remoteHelp,
        RemoteHelpApproval = remoteHelpApproval,
        Settings = () => settings,
        CommentGuard = commentGuard ?? new CommentReplyGuard(),
        WorkStatus = workStatus ?? new WorkStatusTracker(),
        IsPaired = () => true,
        DeviceName = "TestPC",
        Stop = stop,
        Session = session,
        RateLimiter = rate ?? new RateLimiter(),
        Log = log,
        Tasks = tasks ?? new TaskCheckpointManager(
            new ProtectedJsonStore<TaskStoreDocument>(
                Path.Combine(TempDir("tasks-" + Guid.NewGuid().ToString("N")), "tasks.json"))),
        Workspaces = workspaces ?? new WorkspaceManager(
            new ProtectedJsonStore<WorkspaceStoreDocument>(
                Path.Combine(TempDir("ws-" + Guid.NewGuid().ToString("N")), "ws.json")),
            tempRoot),
        Health = health,
        Shell = shell ?? new ShellManager(
            new ProtectedJsonStore<ShellStoreDocument>(
                Path.Combine(TempDir("shell-" + Guid.NewGuid().ToString("N")), "shell.json")),
            TempDir("shellroot-" + Guid.NewGuid().ToString("N"))),
        Connectors = connectors ?? new ConnectorRegistry(
            new ProtectedJsonStore<ConnectorStoreDocument>(
                Path.Combine(TempDir("conn-" + Guid.NewGuid().ToString("N")), "conn.json"))),
    });
    return (dispatcher, os, stop);
}

static LoginSessionState LoggedInSession(bool fresh = true)
{
    var now = DateTimeOffset.UtcNow;
    var session = new LoginSessionState();
    session.MarkLoggedIn("test-session", now.AddMinutes(-1),
        now.AddHours(8), fresh ? now.AddMinutes(29) : now.AddMinutes(-1),
        "aa***@gmail.com");
    return session;
}

// ---------- crypto ----------

Test("crypto: RFC8439 A.5 vector", () =>
{
    var key = Hex("808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f");
    var nonce = Hex("070000004041424344454647");
    var aad = Hex("50515253c0c1c2c3c4c5c6c7");
    var pt = Encoding.ASCII.GetBytes(
        "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it.");
    AssertEq(114, pt.Length);
    var ct = EnvelopeCrypto.EncryptRaw(key, nonce, aad, pt);
    Assert(HexOf(ct).StartsWith("d31a8d34648e60db7b86afbc53ef7ec2"), HexOf(ct)); // RFC 8439 A.5 (PROTOCOL.md prefix has one digit typo: 648d vs 648e; tag matches)
    AssertEq("1ae10b594f09e26a7e902ecbd0600691", HexOf(ct[^16..]));
    AssertEq(Encoding.ASCII.GetString(pt),
        Encoding.ASCII.GetString(EnvelopeCrypto.DecryptRaw(key, nonce, aad, ct)));
});

Test("crypto: envelope round-trip", () =>
{
    var secret = RandomNumberGenerator.GetBytes(32);
    var env = EnvelopeCrypto.Encrypt("command", Guid.NewGuid().ToString(),
        "device-1", "{\"hello\":\"world\"}", secret);
    AssertEq("{\"hello\":\"world\"}", EnvelopeCrypto.Decrypt(env, secret));
    var json = EnvelopeCrypto.Serialize(env);
    var parsed = EnvelopeCrypto.Deserialize(json);
    AssertEq("{\"hello\":\"world\"}", EnvelopeCrypto.Decrypt(parsed, secret));
});

Test("crypto: envelope tamper rejected (ciphertext + mac + wrong secret)", () =>
{
    var secret = RandomNumberGenerator.GetBytes(32);
    var env = EnvelopeCrypto.Encrypt("command", "id1", "device-1", "secret-data", secret);
    var tampered = EnvelopeCrypto.Deserialize(EnvelopeCrypto.Serialize(env));
    var ct = Convert.FromBase64String(tampered.Ciphertext);
    ct[0] ^= 1;
    tampered.Ciphertext = Convert.ToBase64String(ct);
    AssertThrows(() => EnvelopeCrypto.Decrypt(tampered, secret));
    var tamperedMac = EnvelopeCrypto.Deserialize(EnvelopeCrypto.Serialize(env));
    tamperedMac.Mac = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    AssertThrows(() => EnvelopeCrypto.Decrypt(tamperedMac, secret));
    AssertThrows(() => EnvelopeCrypto.Decrypt(env, RandomNumberGenerator.GetBytes(32)));
});

static void AssertThrows(Action action)
{
    try { action(); }
    catch { return; }
    throw new Exception("Expected exception, none thrown.");
}

TestAsync("crypto: replay + stale ts + wrong device rejected by EnvelopeProcessor", async () =>
{
    var (dispatcher, _, _) = MakeDispatcher();
    var secret = RandomNumberGenerator.GetBytes(32);
    var processor = new EnvelopeProcessor(dispatcher, () => secret, "device-1");
    var cmd = CommandObj.Create("status.ping");
    var envJson = EnvelopeCrypto.Serialize(EnvelopeCrypto.Encrypt(
        "command", cmd.Id, "device-1", JsonSerializer.Serialize(cmd, JsonUtil.Options), secret));
    var (result1, err1) = await processor.HandleAsync(envJson);
    Assert(result1 is not null && err1 is null, err1 ?? "");
    var (result2, err2) = await processor.HandleAsync(envJson); // duplicate delivery
    // v0.10.0: wahi cached result wapas, kaam dobara nahi.
    Assert(result2 == result1 && err2 is null, err2 ?? "null");

    var staleCmd = CommandObj.Create("status.ping");
    var staleJson = EnvelopeCrypto.Serialize(EnvelopeCrypto.Encrypt(
        "command", staleCmd.Id, "device-1",
        JsonSerializer.Serialize(staleCmd, JsonUtil.Options), secret,
        ts: DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds()));
    var (result3, err3) = await processor.HandleAsync(staleJson);
    Assert(result3 is null && err3 == "stale_timestamp", err3 ?? "null");

    var wrongCmd = CommandObj.Create("status.ping");
    var wrongJson = EnvelopeCrypto.Serialize(EnvelopeCrypto.Encrypt(
        "command", wrongCmd.Id, "other-device",
        JsonSerializer.Serialize(wrongCmd, JsonUtil.Options), secret));
    var (result4, err4) = await processor.HandleAsync(wrongJson);
    Assert(result4 is null && err4 == "wrong_device", err4 ?? "null");
});

Test("pairing: payload crypto round-trip + wrong code fails", () =>
{
    var secret = RandomNumberGenerator.GetBytes(32);
    var wire = PairingCrypto.EncryptPayload("ABCD-EFGH", new PairingPayloadData
    {
        ControllerName = "Muse",
        SharedSecret = Convert.ToBase64String(secret),
    });
    var data = PairingCrypto.DecryptPayload("abcdefgh", wire);
    AssertEq("Muse", data.ControllerName);
    AssertEq(Convert.ToBase64String(secret), data.SharedSecret);
    AssertThrows(() => PairingCrypto.DecryptPayload("WXYZ-2345", wire));
});

Test("pairing: hello sign/verify + tamper", () =>
{
    using var identity = DeviceIdentity.Generate();
    var sig = identity.SignHello();
    Assert(DeviceIdentity.VerifyHello(identity.DeviceId, identity.PublicKeyB64, sig));
    Assert(!DeviceIdentity.VerifyHello("other-device", identity.PublicKeyB64, sig));
});

Test("pairing: code validation + state machine", () =>
{
    Assert(PairingSession.IsValidCode("ABCD-EFGH"));
    Assert(!PairingSession.IsValidCode("ABCD-EFG0")); // 0 not in alphabet
    Assert(!PairingSession.IsValidCode("ABC"));
    AssertEq("ABCD-EFGH", PairingSession.FormatCode("abcdefgh"));
    var session = new PairingSession();
    Assert(session.BeginClaim("ABCD-EFGH"));
    AssertEq(PairingState.Claiming, session.State);
    session.MarkClaimed();
    var wire = PairingCrypto.EncryptPayload("ABCD-EFGH", new PairingPayloadData
    {
        ControllerName = "Muse",
        SharedSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    });
    Assert(session.AcceptPayload(wire) is not null);
    AssertEq(PairingState.Paired, session.State);
    session.Unpair();
    AssertEq(PairingState.Unpaired, session.State);
});

// ---------- policy guard ----------

(string Type, object Params, string Category)[] policyCases =
{
    ("shell.run", new { shell = "powershell", script = "mimikatz sekurlsa::logonpasswords" }, "credential_theft"),
    ("shell.run", new { shell = "cmd", script = "vssadmin delete shadows /all /quiet" }, "malware_ransomware"),
    ("keyboard.type", new { text = "hack into his facebook account" }, "hacking"),
    ("keyboard.type", new { text = "create a phishing page for bank login" }, "fraud_scam"),
    ("clipboard.set", new { text = "send money or I will leak your photos" }, "blackmail_extortion"),
    ("clipboard.set", new { text = "paisay bhejo warna video leak kar dunga" }, "blackmail_extortion"),
    ("keyboard.type", new { text = "doxxing karo uska address nikalo" }, "harassment_stalking"),
    ("keyboard.type", new { text = "impersonate the bank official" }, "impersonation"),
    ("keyboard.type", new { text = "steal money from his account" }, "theft"),
    // user mana-kaam 2026-12-24
    ("keyboard.type", new { text = "gmail login karo" }, "account_login_by_agent"),
    ("keyboard.type", new { text = "sign in to gmail" }, "account_login_by_agent"),
    ("keyboard.type", new { text = "facebook mein login kar do" }, "account_login_by_agent"),
    ("keyboard.type", new { text = "mere dost ko Facebook Page ka admin banao" }, "fb_access_grant"),
    ("keyboard.type", new { text = "kisi aur ko page ka access do" }, "fb_access_grant"),
    ("keyboard.type", new { text = "password type karo" }, "password_otp_entry"),
    ("keyboard.type", new { text = "otp dalo yahan" }, "password_otp_entry"),
    ("keyboard.type", new { text = "account ka password change karo" }, "account_security_change"),
    ("keyboard.type", new { text = "2fa off kar do" }, "account_security_change"),
    ("keyboard.type", new { text = "usko paisay bhejo" }, "payment_by_agent"),
    ("keyboard.type", new { text = "card se ye khareed lo" }, "payment_by_agent"),
    ("keyboard.type", new { text = "jazzcash se transfer karo" }, "payment_by_agent"),
};
foreach (var (type, parms, category) in policyCases)
{
    var capturedType = type; var capturedParams = parms; var capturedCategory = category;
    TestAsync($"policy: refuses {capturedCategory}", async () =>
    {
        var (dispatcher, os, _) = MakeDispatcher();
        var result = await dispatcher.DispatchAsync(
            CommandObj.Create(capturedType, capturedParams, approved: true));
        Assert(!result.Ok && result.Error!.Code == ErrorCodes.PolicyRefused,
            JsonSerializer.Serialize(result, JsonUtil.Options));
        Assert(result.Error!.Message.Contains(capturedCategory),
            result.Error.Message);
        AssertEq(0, os.Calls.Count, "OS layer must not be touched");
    });
}

TestAsync("policy: legitimate own-PC work passes", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var dir = TempDir("capcut");
    var cases = new[]
    {
        CommandObj.Create("file.mkdir", new { path = Path.Combine(dir, "CapCut Videos") }),
        CommandObj.Create("file.write", new
        {
            path = Path.Combine(dir, "CapCut Videos", "note.txt"),
            contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("video plan")),
            overwrite = true,
        }),
        CommandObj.Create("app.open", new { target = "https://www.youtube.com" }),
        CommandObj.Create("app.open", new { target = "chrome" }),
        CommandObj.Create("shell.run", new { shell = "powershell", script = "sfc /scannow" }),
        CommandObj.Create("shell.run", new { shell = "powershell", script = "DISM /Online /Cleanup-Image /RestoreHealth" }),
        CommandObj.Create("shell.run", new { shell = "cmd", script = "ipconfig /all" }),
        CommandObj.Create("shell.run", new { shell = "powershell", script = "Restart-Service Spooler" }),
        CommandObj.Create("keyboard.type", new { text = "Assalam o alaikum, video ready hai" }),
        CommandObj.Create("clipboard.set", new { text = "CapCut export folder" }),
        // Sirf kholna / apni PC settings / file kaam pass hai (mana-kaam
        // patterns narrow hain).
        CommandObj.Create("keyboard.type", new { text = "Chrome kholo" }),
        CommandObj.Create("keyboard.type", new { text = "gmail kholo" }),
        CommandObj.Create("keyboard.type", new { text = "login page kholo" }),
        CommandObj.Create("keyboard.type", new { text = "facebook page kholo" }),
        CommandObj.Create("keyboard.type", new { text = "page ka admin check karo" }),
        CommandObj.Create("keyboard.type", new { text = "display settings change karo" }),
        CommandObj.Create("keyboard.type", new { text = "windows update karo" }),
        CommandObj.Create("keyboard.type", new { text = "file transfer karo" }),
        CommandObj.Create("keyboard.type", new { text = "video bhej do" }),
        CommandObj.Create("keyboard.type", new { text = "payment page kholo" }),
    };
    foreach (var cmd in cases)
    {
        var result = await dispatcher.DispatchAsync(cmd);
        Assert(result.Ok, cmd.Type + ": " + JsonSerializer.Serialize(result, JsonUtil.Options));
    }
    Assert(os.Calls.Count >= cases.Length);
});

// ---------- sensitive gate / stop / rate / validation ----------

TestAsync("sensitive: delete/kill/power/destructive shell need approval, approved proceeds", async () =>
{
    string DeleteTarget()
    {
        var f = Path.Combine(tempRoot, "delete-me.txt");
        File.WriteAllText(f, "x");
        return f;
    }
    var cases = new[]
    {
        CommandObj.Create("file.delete", new { path = DeleteTarget() }),
        CommandObj.Create("process.kill", new { pid = 1234 }),
        CommandObj.Create("power.shutdown", new { }),
        CommandObj.Create("power.lock", new { }),
        CommandObj.Create("shell.run", new { shell = "powershell", script = "Remove-Item C:\\temp -Recurse -Force" }),
        CommandObj.Create("shell.run", new { shell = "cmd", script = "format D:" }),
        CommandObj.Create("shell.run", new { shell = "cmd", script = "shutdown /s /t 0" }),
    };
    foreach (var cmd in cases)
    {
        var (dispatcher, os, _) = MakeDispatcher();
        var denied = await dispatcher.DispatchAsync(cmd);
        Assert(!denied.Ok && denied.Error!.Code == ErrorCodes.ApprovalRequired,
            cmd.Type + " " + JsonSerializer.Serialize(denied, JsonUtil.Options));
        AssertEq(0, os.Calls.Count);
        var approvedCmd = CommandObj.Create(cmd.Type,
            JsonSerializer.Deserialize<object>(cmd.Params.GetRawText()), approved: true);
        var allowed = await dispatcher.DispatchAsync(approvedCmd);
        Assert(allowed.Ok, cmd.Type + " approved: " +
            JsonSerializer.Serialize(allowed, JsonUtil.Options));
        Assert(os.Calls.Count > 0);
    }
});

TestAsync("stop: blocks all but ping/health, session revoked, re-enable + login restores", async () =>
{
    var session = LoggedInSession();
    var (dispatcher, _, stop) = MakeDispatcher(session: session);
    stop.Stop();
    var click = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new { x = 1, y = 2, button = "left", count = 1 }));
    Assert(!click.Ok && click.Error!.Code == ErrorCodes.Stopped);
    var ping = await dispatcher.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(ping.Ok);
    var health = await dispatcher.DispatchAsync(CommandObj.Create("health.status"));
    Assert(health.Ok);
    Assert(!session.IsLoggedIn(), "STOP par login session revoke");
    stop.ReEnableLocal();
    // Re-enable ke baad bhi pehle dobara login lazmi hai.
    var click2 = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new { x = 1, y = 2, button = "left", count = 1 }));
    Assert(!click2.Ok && click2.Error!.Code == ErrorCodes.LoginRequired);
    var now = DateTimeOffset.UtcNow;
    session.MarkLoggedIn("s", now, now.AddHours(8), now.AddMinutes(30),
        "aa***@gmail.com");
    var click3 = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new { x = 1, y = 2, button = "left", count = 1 }));
    Assert(click3.Ok);
});

TestAsync("rate limiter: overall + screenshot + shell buckets", async () =>
{
    var rate = new RateLimiter { OverallPerMinute = 3, ScreenshotsPerMinute = 1, ShellPerMinute = 1 };
    var (dispatcher, _, _) = MakeDispatcher(rate: rate);
    Assert((await dispatcher.DispatchAsync(CommandObj.Create("screen.screenshot"))).Ok);
    var secondShot = await dispatcher.DispatchAsync(CommandObj.Create("screen.screenshot"));
    Assert(!secondShot.Ok && secondShot.Error!.Code == ErrorCodes.RateLimited);
    Assert((await dispatcher.DispatchAsync(CommandObj.Create("status.ping"))).Ok);
    Assert((await dispatcher.DispatchAsync(CommandObj.Create("status.ping"))).Ok);
    var over = await dispatcher.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(!over.Ok && over.Error!.Code == ErrorCodes.RateLimited);

    var shellRate = new RateLimiter { ShellPerMinute = 1 };
    Assert(shellRate.TryAcquire("shell.run"));
    Assert(!shellRate.TryAcquire("shell.run"));
    Assert(shellRate.TryAcquire("status.ping"));
});

TestAsync("validation: unknown type + bad params + caps", async () =>
{
    var (dispatcher, _, _) = MakeDispatcher();
    async Task AssertInvalid(CommandObj cmd, string code)
    {
        var r = await dispatcher.DispatchAsync(cmd);
        Assert(!r.Ok && r.Error!.Code == code,
            cmd.Type + " -> " + JsonSerializer.Serialize(r, JsonUtil.Options));
    }
    await AssertInvalid(CommandObj.Create("nope.nope"), ErrorCodes.UnknownType);
    await AssertInvalid(CommandObj.Create("mouse.click",
        new { x = 1, y = 2, button = "side", count = 1 }), ErrorCodes.InvalidCommand);
    await AssertInvalid(CommandObj.Create("mouse.click",
        new { x = 1, y = 2, button = "left", count = 3 }), ErrorCodes.InvalidCommand);
    await AssertInvalid(CommandObj.Create("keyboard.type",
        new { text = new string('a', 10001) }), ErrorCodes.InvalidCommand);
    await AssertInvalid(CommandObj.Create("shell.run",
        new { shell = "bash", script = "ls" }), ErrorCodes.InvalidCommand);
    await AssertInvalid(CommandObj.Create("file.read", new { }), ErrorCodes.InvalidCommand);
    await AssertInvalid(CommandObj.Create("window.focus", new { }), ErrorCodes.InvalidCommand);
    await AssertInvalid(CommandObj.Create("keyboard.hotkey",
        new { keys = Array.Empty<string>() }), ErrorCodes.InvalidCommand);
    await AssertInvalid(CommandObj.Create("file.write",
        new { path = "x", contentBase64 = "!!!not-base64!!!" }), ErrorCodes.InvalidCommand);
});

// ---------- file ops + shell ----------

Test("file ops: mkdir/write/read/list/copy/move/search/zip/unzip/delete", () =>
{
    var root = TempDir("files");
    var sub = Path.Combine(root, "sub");
    FileOps.Mkdir(sub);
    var file = Path.Combine(sub, "hello.txt");
    FileOps.Write(file, Encoding.UTF8.GetBytes("salam duniya"), overwrite: false);
    AssertThrows(() => FileOps.Write(file, new byte[] { 1 }, overwrite: false));
    var read = FileOps.Read(file, 0);
    AssertEq("salam duniya", Encoding.UTF8.GetString(Convert.FromBase64String(read.ContentBase64)));
    Assert(!read.Truncated);
    var capped = FileOps.Read(file, 5);
    Assert(capped.Truncated && Convert.FromBase64String(capped.ContentBase64).Length == 5);
    Assert(FileOps.List(root).Any(e => e.IsDir && e.Name == "sub"));
    var copy = Path.Combine(root, "copy.txt");
    FileOps.Copy(file, copy, overwrite: false);
    var moved = Path.Combine(root, "moved.txt");
    FileOps.Move(copy, moved, overwrite: false);
    Assert(File.Exists(moved) && !File.Exists(copy));
    Assert(FileOps.Search(root, "hello", 10).Count == 1);
    var zip = Path.Combine(root, "out.zip");
    FileOps.Zip(new[] { sub, moved }, zip);
    var unzipDir = Path.Combine(root, "unzipped");
    FileOps.Unzip(zip, unzipDir);
    Assert(File.Exists(Path.Combine(unzipDir, "sub", "hello.txt")));
    Assert(File.Exists(Path.Combine(unzipDir, "moved.txt")));
    FileOps.Delete(moved, recursive: false);
    Assert(!File.Exists(moved));
    AssertThrows(() => FileOps.Read(Path.Combine(root, "missing.txt"), 0));
});

Test("file ops: unzip zip-slip blocked", () =>
{
    var root = TempDir("zipslip");
    var zip = Path.Combine(root, "evil.zip");
    using (var archive = System.IO.Compression.ZipFile.Open(zip,
               System.IO.Compression.ZipArchiveMode.Create))
    {
        var entry = archive.CreateEntry("../evil.txt");
        using var writer = new StreamWriter(entry.Open());
        writer.Write("evil");
    }
    AssertThrows(() => FileOps.Unzip(zip, Path.Combine(root, "dest")));
    Assert(!File.Exists(Path.Combine(root, "evil.txt")));
});

TestAsync("shell: runs, timeout kills, output capped", async () =>
{
    // Cross-platform: /bin/sh on Linux, real powershell.exe on Windows CI.
    bool win = OperatingSystem.IsWindows();
    var runner = new ShellRunner((shell, script) => win
        ? ("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-Command", script })
        : ("/bin/sh", new[] { "-c", script }));
    var ok = await runner.RunAsync("powershell",
        win ? "Write-Output salam" : "echo salam", null, 10000);
    AssertEq(0, ok.ExitCode);
    Assert(ok.Stdout.Contains("salam"));
    try
    {
        await runner.RunAsync("powershell",
            win ? "Start-Sleep -Seconds 10" : "sleep 10", null, 1000);
        throw new Exception("expected timeout");
    }
    catch (AgentException ex) { AssertEq(ErrorCodes.Timeout, ex.Code); }
    var big = await runner.RunAsync("powershell",
        win ? "[Console]::Out.Write('a' * 400000)"
            : "head -c 400000 /dev/zero | tr '\\0' 'a'", null, 20000);
    Assert(big.Truncated);
    AssertEq(ShellRunner.MaxOutputBytesPerStream, big.Stdout.Length);
});

// ---------- dispatcher: every command type via fake OS ----------

TestAsync("dispatcher: every command type reaches fake OS layer", async () =>
{
    var dir = TempDir("dispatch");
    var file = Path.Combine(dir, "a.txt");
    File.WriteAllText(file, "data");
    var zipPath = Path.Combine(dir, "a.zip");
    var tasks = MakeTasks(dir);
    var workspaces = MakeWorkspaces(dir);
    var connectors = MakeConnectors(dir);
    var (seed, _, _) = MakeDispatcher(session: LoggedInSession(),
        tasks: tasks, workspaces: workspaces, connectors: connectors);
    var seedWs = await seed.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "Seed" }));
    var seedWsId = DataString(seedWs, "workspaceId")!;
    var seedChannel = connectors.CreateChannel("Seed Channel");
    var seedConn = await seed.DispatchAsync(CommandObj.Create(
        "connector.register",
        new { label = "Claude", platform = "claude", accountLabel = "a@b.com",
              loginRoute = "browser-profile", allowedTasks = new[] { "script" },
              workspaceId = seedWsId }));
    var seedConnId = DataString(seedConn, "connectorId")!;
    var seedTask = await seed.DispatchAsync(CommandObj.Create(
        "task.create", new { title = "Seed task", workspaceId = seedWsId,
                             steps = new[] { "one", "two" } }));
    var seedTaskId = DataString(seedTask, "taskId")!;
    File.WriteAllBytes(Path.Combine(dir, "seed-voice.mp3"),
        new byte[] { 1, 2, 3 });
    var cases = new Dictionary<string, object?>
    {
        ["status.ping"] = null,
        ["screen.screenshot"] = new { maxWidth = 800 },
        ["mouse.move"] = new { x = 10, y = 20 },
        ["mouse.click"] = new { x = 10, y = 20, button = "right", count = 2 },
        ["mouse.drag"] = new { fromX = 0, fromY = 0, toX = 50, toY = 50, durationMs = 100 },
        ["mouse.scroll"] = new { x = 5, y = 5, deltaY = -3 },
        ["keyboard.type"] = new { text = "hello" },
        ["keyboard.key"] = new { key = "enter" },
        ["keyboard.hotkey"] = new { keys = new[] { "ctrl", "s" } },
        ["gui.batch"] = new { actions = new object[]
            { new { action = "click", x = 1, y = 2 } } },
        ["ui.digest"] = null,
        ["ui.find"] = new { name = "Settings" },
        ["ui.click"] = new { name = "Settings" },
        ["ui.type"] = new { name = "Search", text = "hi", clear = true },
        ["ui.select"] = new { name = "Settings" },
        ["ui.toggle"] = new { name = "Settings" },
        ["ui.wait"] = new { name = "Settings", timeoutMs = 2000 },
        ["ui.batch"] = new { steps = new object[]
            { new { action = "find", name = "Settings" } } },
        ["pc.search"] = new { query = "capcut" },
        ["agent.plan"] = new { instruction = "Settings kholo" },
        ["gpu.status"] = null,
        ["gpu.setMode"] = new { mode = "gpu" },
        ["gpu.applyCapCut"] = null,
        ["clipboard.get"] = null,
        ["clipboard.set"] = new { text = "copied" },
        ["app.open"] = new { target = "notepad" },
        ["window.list"] = null,
        ["window.focus"] = new { titleContains = "CapCut" },
        ["process.list"] = null,
        ["process.kill"] = new { pid = 4321 },
        ["shell.run"] = new { shell = "powershell", script = "ipconfig" },
        ["file.list"] = new { path = dir },
        ["file.read"] = new { path = file },
        ["file.write"] = new { path = Path.Combine(dir, "b.txt"), contentBase64 = "aGk=", overwrite = true },
        ["file.copy"] = new { from = file, to = Path.Combine(dir, "c.txt"), overwrite = true },
        ["file.move"] = new { from = Path.Combine(dir, "c.txt"), to = Path.Combine(dir, "d.txt"), overwrite = true },
        ["file.mkdir"] = new { path = Path.Combine(dir, "newdir") },
        ["file.zip"] = new { sources = new[] { file }, zipPath },
        ["file.unzip"] = new { zipPath, destDir = Path.Combine(dir, "unz") },
        ["file.search"] = new { root = dir, nameContains = "a.txt" },
        ["file.delete"] = new { path = Path.Combine(dir, "d.txt") },
        ["system.info"] = null,
        ["system.startup"] = null,
        ["system.services"] = null,
        ["system.events"] = new { count = 5 },
        ["power.lock"] = null,
        ["power.sleep"] = null,
        ["power.restart"] = null,
        ["power.shutdown"] = null,
        ["security.status"] = null,
        ["security.events"] = new { limit = 5 },
        ["security.ipLookup"] = new { ip = "8.8.8.8" },
        ["security.blockIp"] = new { ip = "203.0.113.9" },
        ["security.evidenceExport"] = new { includeScreenshot = false },
        ["task.create"] = new { title = "T", workspaceId = seedWsId, steps = new[] { "s" } },
        ["task.checkpoint"] = new { taskId = seedTaskId, stepIndex = 0, stepAction = "complete" },
        ["task.get"] = new { taskId = seedTaskId },
        ["task.list"] = new { workspaceId = seedWsId },
        ["task.pause"] = new { taskId = seedTaskId, reason = "test" },
        ["task.resume"] = new { taskId = seedTaskId },
        ["workspace.create"] = new { name = "Doosra" },
        ["workspace.list"] = null,
        ["workspace.switch"] = new { workspaceId = seedWsId },
        ["workspace.get"] = new { workspaceId = seedWsId },
        ["connector.register"] = new { label = "ChatGPT", platform = "chatgpt",
            accountLabel = "a@b.com", loginRoute = "browser-profile" },
        ["connector.list"] = null,
        ["connector.get"] = new { connectorId = seedConnId },
        ["connector.use"] = new { connectorId = seedConnId, workspaceId = seedWsId,
            taskKind = "script", estimatedCredits = 0.0 },
        ["pipeline.create"] = new { workspaceId = seedWsId, title = "P",
            materialSource = "Downloads", competitorOrNiche = "niche",
            clipSource = "claude" },
        ["task.complete"] = new { taskId = seedTaskId, completionReport = "done" },
        ["task.cancel"] = new { taskId = seedTaskId },
        ["workspace.archive"] = new { workspaceId = seedWsId },
        ["connector.remove"] = new { connectorId = seedConnId },
        ["connector.catalog"] = null,
        ["connector.connect"] = new { platform = "canva" },
        ["connector.disconnect"] = new { platform = "canva" },
        ["connector.test"] = new { platform = "canva" },
        ["connector.choose"] = new { purpose = "script" },
        ["channel.list"] = null,
        ["channel.create"] = new { name = "Remote Channel" },
        ["channel.rename"] = new { channelId = seedChannel.ChannelId,
            name = "Naya Naam" },
        ["channel.delete"] = new { channelId = seedChannel.ChannelId },
        ["channel.select"] = new { channelId = seedChannel.ChannelId },
        ["channel.calendar"] = null,
        ["voice.directPlan"] = new { channel = "Seed Channel",
            script = "salam duniya" },
        ["voice.save"] = new { channel = "Seed Channel",
            sourcePath = Path.Combine(dir, "seed-voice.mp3"),
            destinationRoot = Path.Combine(dir, "voice-save"),
            uploadDate = "2027-01-10" },
        ["health.status"] = null,
        ["health.alertAck"] = new { response = "watching" },
        ["health.settings"] = null,
        ["health.repairApprove"] = null,
        ["care.status"] = null,
        ["care.check"] = new { deep = true },
        ["care.report"] = null,
        ["care.folderReport"] = null,
        ["care.backupConfigure"] = new { folders = new[] { "C:\\Docs" },
            destination = "D:\\Backup" },
        ["care.backupRun"] = null,
        ["permission.status"] = null,
        ["permission.set"] = new { category = "apps", enabled = false },
        ["shell.chatCreate"] = new { name = "Test chat" },
        ["shell.chatList"] = null,
        ["shell.chatRename"] = new { chatId = "main", name = "Main Chat" },
        ["shell.chatArchive"] = new { chatId = "missing-chat" },
        ["shell.chatPost"] = new { chatId = "main", role = "user", text = "salam" },
        ["shell.chatHistory"] = new { chatId = "main" },
        ["shell.memoryList"] = null,
        ["shell.memorySet"] = new { key = "test_key", value = "test" },
        ["shell.goalCreate"] = new { title = "Goal", totalCount = 10 },
        ["shell.goalList"] = null,
        ["shell.goalUpdate"] = new { goalId = "missing-goal" },
        ["shell.scheduleCreate"] = new { title = "S", kind = "daily", timePkt = "06:00" },
        ["shell.scheduleList"] = null,
        ["shell.scheduleCancel"] = new { scheduleId = "missing-schedule" },
        ["shell.proactiveStatus"] = null,
        ["shell.proactiveConfigure"] = new { enabled = true },
        ["shell.approvalCreate"] = new { action = "test", detail = "d" },
        ["shell.approvalList"] = null,
        ["shell.approvalApprove"] = new { approvalId = "missing-approval" },
        ["shell.approvalDeny"] = new { approvalId = "missing-approval" },
        ["shell.progress"] = null,
        ["remoteHelp.status"] = null,
    };
    AssertEq(CommandTypes.All.Count, cases.Count, "test must cover every command type");
    foreach (var (type, parms) in cases)
    {
        var (dispatcher, os, _) = MakeDispatcher(session: LoggedInSession(),
            tasks: tasks, workspaces: workspaces, connectors: connectors);
        var result = await dispatcher.DispatchAsync(
            CommandObj.Create(type, parms, approved: true));
        // Local-only types refuse remote; missing-id shell cases 404.
        if (type is "health.settings" or "shell.memorySet" or
            "shell.proactiveConfigure" or "care.backupConfigure" or
            "permission.set" or "connector.connect" or
            "connector.disconnect" or "channel.create" or
            "channel.rename" or "channel.delete" or
            "channel.select" or "gpu.setMode" or
            "gpu.applyCapCut")
        {
            Assert(!result.Ok &&
                   result.Error!.Code == ErrorCodes.LocalOnly, type);
            continue;
        }
        if (type is "shell.chatArchive" or "shell.goalUpdate" or
            "shell.scheduleCancel" or "shell.approvalApprove" or
            "shell.approvalDeny")
        {
            Assert(!result.Ok &&
                   result.Error!.Code == ErrorCodes.NotFound, type);
            continue;
        }
        Assert(result.Ok, type + ": " + JsonSerializer.Serialize(result, JsonUtil.Options));
        // These are served from Core state, not the OS layer.
        if (type is not ("status.ping" or "agent.plan" or "security.events" or "security.ipLookup"
                or "security.evidenceExport") &&
            !type.StartsWith("task.") && !type.StartsWith("workspace.") &&
            !type.StartsWith("connector.") && !type.StartsWith("pipeline.") &&
            !type.StartsWith("channel.") &&
            !type.StartsWith("voice.") &&
            !type.StartsWith("health.") && !type.StartsWith("shell.") &&
            !type.StartsWith("care.") && !type.StartsWith("permission.") &&
            !type.StartsWith("remoteHelp."))
            Assert(os.Calls.Count > 0, type + " did not reach OS layer");
    }
});

TestAsync("dispatcher: oversized screenshot -> too_large", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    os.ScreenshotBase64 = new string('A', EnvelopeCrypto.MaxScreenshotPlaintextBytes + 10);
    var result = await dispatcher.DispatchAsync(CommandObj.Create("screen.screenshot"));
    Assert(!result.Ok && result.Error!.Code == ErrorCodes.TooLarge);
});

// ---------- update checker ----------

Test("update: semver compare", () =>
{
    Assert(SemVer.Compare("0.2.0", "0.1.0") > 0);
    Assert(SemVer.Compare("v1.0.0", "1.0.0") == 0);
    Assert(SemVer.Compare("1.0.0-beta", "1.0.0") < 0);
    Assert(SemVer.Compare("0.1.0", "0.10.0") < 0);
    Assert(SemVer.Compare("garbage", "0.1.0") < 0);
});

TestAsync("update: available / up-to-date / 404 / offline truthful states", async () =>
{
    const string releaseJson = """
        {"tag_name":"v0.2.0","assets":[
          {"name":"PcAgent-Portable.zip","browser_download_url":"https://example.invalid/p.zip"},
          {"name":"PcAgent-Setup.exe","browser_download_url":"https://example.invalid/setup.exe"}]}
        """;
    var checker = new UpdateChecker(_ => Task.FromResult((200, releaseJson)));
    var available = await checker.CheckAsync("0.1.0", forceFresh: true);
    AssertEq(UpdateState.UpdateAvailable, available.State);
    AssertEq("0.2.0", available.LatestVersion);
    AssertEq("https://example.invalid/setup.exe", available.InstallerUrl);

    var upToDate = await new UpdateChecker(_ => Task.FromResult((200, releaseJson)))
        .CheckAsync("0.2.0", forceFresh: true);
    AssertEq(UpdateState.UpToDate, upToDate.State);

    var notFound = await new UpdateChecker(
            _ => Task.FromResult((404, "")),
            fallback: _ => Task.FromResult((404, "")),
            delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.1.0", forceFresh: true);
    AssertEq(UpdateState.CheckFailed, notFound.State);

    var offline = await new UpdateChecker(
            _ => Task.FromResult((0, "")),
            fallback: _ => Task.FromResult((0, "")),
            delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.1.0", forceFresh: true);
    AssertEq(UpdateState.CheckFailed, offline.State);
});

TestAsync("update: cache TTL, force-fresh, stale cache, failure keeps last known", async () =>
{
    int fetches = 0;
    var now = DateTimeOffset.UtcNow;
    bool fail = false;
    var checker = new UpdateChecker(_ =>
    {
        fetches++;
        return Task.FromResult(fail
            ? (0, "")
            : (200, """{"tag_name":"v0.2.0","assets":[{"name":"PC-Agent-Setup.exe","browser_download_url":"https://example.com/setup.exe"}]}"""));
    }, clock: () => now,
        fallback: _ => Task.FromResult((0, "")),
        delay: (_, _) => Task.CompletedTask);

    var first = await checker.CheckAsync("0.1.0");
    Assert(!first.FromCache && fetches == 1);
    var cached = await checker.CheckAsync("0.1.0");
    Assert(cached.FromCache && fetches == 1, "within TTL must use cache");
    var forced = await checker.CheckAsync("0.1.0", forceFresh: true);
    Assert(!forced.FromCache && fetches == 2, "force must refetch");
    now = now.AddMinutes(20); // past TTL -> stale cache must not be served
    var afterTtl = await checker.CheckAsync("0.1.0");
    Assert(!afterTtl.FromCache && fetches == 3, "stale cache must refetch");
    fail = true;
    var failed = await checker.CheckAsync("0.1.0", forceFresh: true);
    AssertEq(UpdateState.CheckFailed, failed.State);
    AssertEq("0.2.0", failed.LatestVersion); // last known preserved, not claimed up-to-date
});

// ---------- activity log / settings / version ----------

TestAsync("activity log: redaction (no clipboard/typed/policy text)", async () =>
{
    var logPath = Path.Combine(TempDir("log"), "activity.jsonl");
    var log = new ActivityLog(logPath);
    var (dispatcher, _, _) = MakeDispatcher(log: log);
    await dispatcher.DispatchAsync(CommandObj.Create("clipboard.set",
        new { text = "SUPER-SECRET-CLIPBOARD" }));
    await dispatcher.DispatchAsync(CommandObj.Create("keyboard.type",
        new { text = "SUPER-SECRET-TYPED" }));
    await dispatcher.DispatchAsync(CommandObj.Create("clipboard.set",
        new { text = "paisay bhejo warna video leak kar dunga" }));
    var content = File.ReadAllText(logPath);
    Assert(!content.Contains("SUPER-SECRET"), content);
    Assert(!content.Contains("paisay bhejo"), content);
    Assert(content.Contains("clipboard.set"));
    Assert(content.Contains("blackmail_extortion")); // category only
    Assert(content.Contains(ErrorCodes.PolicyRefused));
});

Test("settings: normalize + save/load round-trip", () =>
{
    var path = Path.Combine(TempDir("settings"), "settings.json");
    var settings = new AgentSettings
    {
        StartWithWindows = true,
        PermissionMode = "bogus",
        RelayUrl = "https://relay.example/",
        DeviceId = "dev-1",
    };
    settings.Save(path);
    var loaded = AgentSettings.Load(path);
    Assert(loaded.StartWithWindows);
    AssertEq("ask", loaded.PermissionMode);
    AssertEq("https://relay.example", loaded.RelayUrl);
    AssertEq("dev-1", loaded.DeviceId);
});

Test("settings: otpEmail migrates to loginEmail, emergencyStopped round-trip", () =>
{
    var dir = TempDir("settings-migrate");
    var path = Path.Combine(dir, "settings.json");
    File.WriteAllText(path,
        "{\"otpEmail\":\"Aamir@Gmail.com\",\"emergencyStopped\":true}");
    var loaded = AgentSettings.Load(path);
    AssertEq("aamir@gmail.com", loaded.LoginEmail);
    AssertEq("", loaded.OtpEmail, "migration ke baad otpEmail saaf");
    Assert(loaded.EmergencyStopped);
    loaded.Save(path);
    var raw = File.ReadAllText(path);
    Assert(raw.Contains("\"loginEmail\": \"aamir@gmail.com\"") ||
           raw.Contains("\"loginEmail\":\"aamir@gmail.com\""), raw);
    Assert(raw.Contains("\"emergencyStopped\": true") ||
           raw.Contains("\"emergencyStopped\":true"), raw);
    // LoginEmail pehle se ho to wahi rehta hai.
    var both = new AgentSettings
    {
        LoginEmail = "pehla@gmail.com",
        OtpEmail = "doosra@gmail.com",
    };
    both.Normalize();
    AssertEq("pehla@gmail.com", both.LoginEmail);
});

TestAsync("activity log: recent work plain words, newest first", async () =>
{
    var logPath = Path.Combine(TempDir("recent-work"), "activity.jsonl");
    var log = new ActivityLog(logPath);
    var (dispatcher, _, _) = MakeDispatcher(log: log);
    await dispatcher.DispatchAsync(CommandObj.Create("app.open",
        new { target = "chrome" }));
    await dispatcher.DispatchAsync(CommandObj.Create("health.status"));
    await dispatcher.DispatchAsync(CommandObj.Create("nope.nope"));
    var recent = log.RecentWork(10);
    AssertEq(3, recent.Count);
    AssertEq("nope.nope", recent[0].Type, "newest first");
    Assert(!recent[0].Ok && recent[0].PlainText.Contains("nahi ho saka"),
        recent[0].PlainText);
    Assert(recent[1].PlainText.Contains("health"), recent[1].PlainText);
    Assert(recent[2].Ok && recent[2].PlainText.Contains("Chrome khola"),
        recent[2].PlainText);
    Assert(recent.All(r => r.TimeUtc.Length > 0 && r.TimePkt.Contains("PKT")));
    AssertEq(2, log.RecentWork(2).Count);
});

Test("version: assembly version comes from /VERSION file", () =>
{
    // Hardcode nahi: expected version repo root ki VERSION file se
    // parho, taake har bump par test khud sahi rahe.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var expected = File.ReadAllText(
        Path.Combine(dir!.FullName, "VERSION")).Trim();
    Assert(expected.Length > 0, "VERSION file khali nahi");
    AssertEq(expected, AppVersion.Current);
});


// ---------- security monitoring (additional v1 scope) ----------

Test("security: detection logging (failed pairing/auth/unknown device, IP + PKT)", () =>
{
    var logPath = Path.Combine(TempDir("seclog"), "security.jsonl");
    var monitor = new SecurityMonitor(new SecurityLog(logPath));
    monitor.FailedPairing("203.0.113.9", "Ghalat code");
    monitor.UnknownDevice("198.51.100.7", "unknown-device-id");
    monitor.AuthFailure("192.0.2.55", "MAC verify fail");
    var content = File.ReadAllText(logPath);
    Assert(content.Contains("203.0.113.9") && content.Contains("failed_pairing"));
    Assert(content.Contains("unknown_device") && content.Contains("auth_failure"));
    Assert(content.Contains("PKT"), content);
    var recent = monitor.Recent(10);
    AssertEq(3, recent.Count);
    Assert(recent.All(e => e.TimePkt.EndsWith("PKT") && e.TimeUtc.Length > 0));
    // heuristic labelled as such
    Assert(SecurityMonitor.EvaluateProcessHeuristic(
        @"C:\Users\x\AppData\Local\Temp\evil.exe", new[] { 4444 }, out var reason));
    Assert(!SecurityMonitor.EvaluateProcessHeuristic(
        @"C:\Program Files\Chrome\chrome.exe", new[] { 443 }, out _));
    Assert(!SecurityMonitor.EvaluateProcessHeuristic(
        @"C:\Users\x\AppData\Local\Temp\updater.exe", new[] { 443 }, out _));
});

Test("security: alert payload Roman Urdu + IP + PKT time + lawful guidance", () =>
{
    var monitor = new SecurityMonitor(new SecurityLog(null));
    var ev = monitor.UnknownDevice("203.0.113.9", "stranger-device");
    var alert = SecurityAlertBuilder.Build(ev);
    Assert(alert.RomanUrduText.Contains("203.0.113.9"));
    Assert(alert.RomanUrduText.Contains("PKT"));
    Assert(alert.RomanUrduText.Contains("FIA Cyber Crime Wing"));
    Assert(alert.RomanUrduText.Contains("hack-back"));
    var json = JsonSerializer.Serialize(alert.Structured, JsonUtil.Options);
    Assert(json.Contains("unknown_device") && json.Contains("203.0.113.9"));
});

Test("security: evidence export contents + hashes verify + no secrets", () =>
{
    var dir = TempDir("evidence");
    var secPath = Path.Combine(dir, "security.jsonl");
    var actPath = Path.Combine(dir, "activity.jsonl");
    var monitor = new SecurityMonitor(new SecurityLog(secPath));
    monitor.UnknownDevice("203.0.113.9", "stranger");
    monitor.FailedPairing("198.51.100.7", "ghalat code");
    File.WriteAllText(actPath, "{\"type\":\"status.ping\",\"ok\":true}\n");
    var zipPath = Path.Combine(dir, "evidence.zip");
    var result = EvidenceExporter.Export(secPath, actPath, zipPath,
        screenshotPng: new byte[] { 137, 80, 78, 71 }, deviceName: "TestPC");
    Assert(File.Exists(zipPath) && result.SizeBytes > 0);
    AssertEq(EvidenceExporter.Sha256Hex(File.ReadAllBytes(zipPath)), result.Sha256);
    var extract = Path.Combine(dir, "extracted");
    System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, extract);
    foreach (var name in new[] { "security-log.jsonl", "activity-log-excerpt.jsonl",
                 "report.txt", "hashes.txt", "screenshot.png" })
        Assert(File.Exists(Path.Combine(extract, name)), name + " missing");
    foreach (var line in File.ReadAllLines(Path.Combine(extract, "hashes.txt")))
    {
        var parts = line.Split("  ");
        AssertEq(parts[0],
            EvidenceExporter.Sha256Hex(File.ReadAllBytes(Path.Combine(extract, parts[1]))),
            "hash mismatch " + parts[1]);
    }
    var report = File.ReadAllText(Path.Combine(extract, "report.txt"));
    Assert(report.Contains("FIA Cyber Crime Wing"));
    Assert(report.Contains("203.0.113.9") && report.Contains("PKT"));
    Assert(report.Contains("CNIC: ____")); // complainant placeholder
    Assert(!report.Contains("sharedSecret"));
});

TestAsync("security: hack-back refused (shell + typed), defensive actions pass", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    foreach (var cmd in new[]
    {
        CommandObj.Create("shell.run", new { shell = "powershell", script = "hack back the attacker at 203.0.113.9" }, approved: true),
        CommandObj.Create("keyboard.type", new { text = "attacker ko hack karo aur badla lo" }, approved: true),
        CommandObj.Create("shell.run", new { shell = "cmd", script = "hping3 --flood 203.0.113.9" }, approved: true),
    })
    {
        var r = await dispatcher.DispatchAsync(cmd);
        Assert(!r.Ok && r.Error!.Code == ErrorCodes.PolicyRefused,
            JsonSerializer.Serialize(r, JsonUtil.Options));
        Assert(r.Error.Message.Contains("FIA"), "lawful alternative must be offered");
    }
    AssertEq(0, os.Calls.Count);
    foreach (var cmd in new[]
    {
        CommandObj.Create("security.blockIp", new { ip = "203.0.113.9" }, approved: true),
        CommandObj.Create("security.status"),
        CommandObj.Create("security.events", new { limit = 5 }),
        CommandObj.Create("security.evidenceExport", new { includeScreenshot = false }),
        CommandObj.Create("shell.run", new { shell = "powershell", script = "Get-NetFirewallProfile" }),
        CommandObj.Create("shell.run", new { shell = "powershell", script = "Start-MpScan -ScanType FullScan" }),
    })
    {
        var r = await dispatcher.DispatchAsync(cmd);
        Assert(r.Ok, cmd.Type + ": " + JsonSerializer.Serialize(r, JsonUtil.Options));
    }
});

TestAsync("security: blockIp sensitive gate", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var denied = await dispatcher.DispatchAsync(
        CommandObj.Create("security.blockIp", new { ip = "203.0.113.9" }));
    Assert(!denied.Ok && denied.Error!.Code == ErrorCodes.ApprovalRequired);
    AssertEq(0, os.Calls.Count);
    var allowed = await dispatcher.DispatchAsync(
        CommandObj.Create("security.blockIp", new { ip = "203.0.113.9" }, approved: true));
    Assert(allowed.Ok);
    var badIp = await dispatcher.DispatchAsync(
        CommandObj.Create("security.blockIp", new { ip = "not-an-ip" }, approved: true));
    Assert(!badIp.Ok && badIp.Error!.Code == ErrorCodes.InvalidCommand);
});

TestAsync("security: ip lookup approximate + offline + private IP", async () =>
{
    var online = new IpLookupClient((ip, ct) => Task.FromResult((200,
        """{"city":"Lahore","region":"Punjab","country_name":"Pakistan","org":"Example ISP"}""")));
    var result = await online.LookupAsync("203.0.113.9");
    Assert(result.LookupOk && result.Approximate);
    AssertEq("Lahore", result.City);
    AssertEq("Example ISP", result.Isp);
    Assert(result.Note.Contains("police/court"));

    var offline = new IpLookupClient((ip, ct) => Task.FromResult((0, "")));
    var failed = await offline.LookupAsync("203.0.113.9");
    Assert(!failed.LookupOk);

    var priv = await online.LookupAsync("192.168.1.5");
    Assert(!priv.LookupOk && priv.Note.Contains("local/private"));
});

// ---------- voice rule + Gmail login session ----------

(string Type, object Params, string Category)[] voiceCases =
{
    ("file.delete", new { path = "C:\\x.txt" }, "voice_sensitive:file.delete"),
    ("process.kill", new { pid = 123 }, "voice_sensitive:process.kill"),
    ("power.shutdown", new { }, "voice_sensitive:power.shutdown"),
    ("power.lock", new { }, "voice_sensitive:power.lock"),
    ("shell.run", new { shell = "powershell", script = "Remove-Item C:\\x -Recurse -Force" }, "voice_sensitive:destructive_shell"),
    ("security.blockIp", new { ip = "203.0.113.9" }, "voice_security"),
    ("security.status", new { }, "voice_security"),
    ("security.events", new { limit = 5 }, "voice_security"),
    ("security.evidenceExport", new { }, "voice_security"),
    ("security.ipLookup", new { ip = "203.0.113.9" }, "voice_security"),
};
foreach (var (type, parms, category) in voiceCases)
{
    var capturedType = type; var capturedParams = parms;
    TestAsync($"voice: refuses {capturedType} even approved", async () =>
    {
        var (dispatcher, os, _) = MakeDispatcher();
        var result = await dispatcher.DispatchAsync(CommandObj.Create(
            capturedType, capturedParams, approved: true, origin: "voice"));
        Assert(!result.Ok && result.Error!.Code == ErrorCodes.VoiceRefused,
            JsonSerializer.Serialize(result, JsonUtil.Options));
        Assert(result.Error!.Message.Contains("Voice"), result.Error.Message);
        AssertEq(0, os.Calls.Count, "OS layer must not be touched");
    });
}

TestAsync("login gate: voice normal work blocked without login, ping/health allowed", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher(session: new LoginSessionState());
    var dir = TempDir("voice-login-gate");
    var mkdir = await dispatcher.DispatchAsync(CommandObj.Create(
        "file.mkdir", new { path = Path.Combine(dir, "CapCut") }, origin: "voice"));
    Assert(!mkdir.Ok && mkdir.Error!.Code == ErrorCodes.LoginRequired,
        JsonSerializer.Serialize(mkdir, JsonUtil.Options));
    Assert(mkdir.Error!.Message.Contains("Gmail+password"), mkdir.Error.Message);
    var ping = await dispatcher.DispatchAsync(
        CommandObj.Create("status.ping", origin: "voice"));
    Assert(ping.Ok);
    var health = await dispatcher.DispatchAsync(
        CommandObj.Create("health.status", origin: "voice"));
    Assert(health.Ok, JsonSerializer.Serialize(health, JsonUtil.Options));
    AssertEq(0, os.Calls.Count(c => c == "file.mkdir"));
});

TestAsync("login gate: voice normal work passes after login", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher(session: LoggedInSession());
    var dir = TempDir("voice-ok");
    var mkdir = await dispatcher.DispatchAsync(CommandObj.Create(
        "file.mkdir", new { path = Path.Combine(dir, "CapCut") }, origin: "voice"));
    Assert(mkdir.Ok, JsonSerializer.Serialize(mkdir, JsonUtil.Options));
    var open = await dispatcher.DispatchAsync(CommandObj.Create(
        "app.open", new { target = "chrome" }, origin: "voice"));
    Assert(open.Ok);
    Assert(os.Calls.Count >= 2);
});

TestAsync("login gate: local quick actions need login, local health allowed", async () =>
{
    var session = new LoginSessionState();
    var (dispatcher, os, _) = MakeDispatcher(session: session);
    var quick = await dispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "capcut" }, origin: "local"),
        local: true);
    Assert(!quick.Ok && quick.Error!.Code == ErrorCodes.LoginRequired,
        JsonSerializer.Serialize(quick, JsonUtil.Options));
    var health = await dispatcher.DispatchAsync(
        CommandObj.Create("health.status", origin: "local"), local: true);
    Assert(health.Ok, JsonSerializer.Serialize(health, JsonUtil.Options));
    var ping = await dispatcher.DispatchAsync(
        CommandObj.Create("status.ping", origin: "local"), local: true);
    Assert(ping.Ok);
    // Login ke baad quick action chalega.
    var now = DateTimeOffset.UtcNow;
    session.MarkLoggedIn("s", now, now.AddHours(8), now.AddMinutes(30),
        "aa***@gmail.com");
    var after = await dispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "capcut" }, origin: "local"),
        local: true);
    Assert(after.Ok, JsonSerializer.Serialize(after, JsonUtil.Options));
});

TestAsync("voice: policy-refused category still refused", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var result = await dispatcher.DispatchAsync(CommandObj.Create(
        "clipboard.set", new { text = "send money or I will leak your photos" },
        approved: true, origin: "voice"));
    Assert(!result.Ok && result.Error!.Code == ErrorCodes.PolicyRefused);
    AssertEq(0, os.Calls.Count);
});

TestAsync("login gate: logged-out chat blocks work, ping allowed + login fields", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher(session: new LoginSessionState());
    var ping = await dispatcher.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(ping.Ok);
    var data = JsonSerializer.Serialize(ping.Data, JsonUtil.Options);
    Assert(data.Contains("\"loggedIn\":false"), data);
    Assert(data.Contains("\"loginConfigured\":true"), data);
    Assert(data.Contains("\"loginEmailMasked\":\"aa***@gmail.com\""), data);
    Assert(!data.Contains("otpEmail"), data);
    var work = await dispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "chrome" }));
    Assert(!work.Ok && work.Error!.Code == ErrorCodes.LoginRequired,
        JsonSerializer.Serialize(work, JsonUtil.Options));
    Assert(work.Error!.Message.Contains("chat mein kabhi nahi"), work.Error.Message);
    AssertEq(0, os.Calls.Count);
});

TestAsync("login gate: logged-in chat allows normal + sensitive fresh", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher(session: LoggedInSession(fresh: true));
    var work = await dispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "chrome" }));
    Assert(work.Ok);
    var sensitive = await dispatcher.DispatchAsync(CommandObj.Create(
        "security.blockIp", new { ip = "203.0.113.9" }, approved: true));
    Assert(sensitive.Ok, JsonSerializer.Serialize(sensitive, JsonUtil.Options));
    Assert(os.Calls.Contains("security.blockIp"));
});

TestAsync("login gate: stale (not fresh) login blocks sensitive, normal allowed", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher(session: LoggedInSession(fresh: false));
    var work = await dispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "chrome" }));
    Assert(work.Ok);
    var sensitive = await dispatcher.DispatchAsync(CommandObj.Create(
        "file.delete", new { path = "C:\\x.txt" }, approved: true));
    Assert(!sensitive.Ok && sensitive.Error!.Code == ErrorCodes.LoginFreshRequired,
        JsonSerializer.Serialize(sensitive, JsonUtil.Options));
    Assert(!os.Calls.Contains("file.delete"));
});

TestAsync("login gate: expired session blocks chat work", async () =>
{
    var now = DateTimeOffset.UtcNow;
    var session = new LoginSessionState();
    session.MarkLoggedIn("s", now.AddHours(-9), now.AddMinutes(-10),
        now.AddHours(-8), "aa***@gmail.com");
    var (dispatcher, os, _) = MakeDispatcher(session: session);
    var work = await dispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "chrome" }));
    Assert(!work.Ok && work.Error!.Code == ErrorCodes.LoginRequired);
    AssertEq(0, os.Calls.Count);
});

TestAsync("login: remote login/settings/pairing refused local-only", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    foreach (var type in new[] { "settings.set", "session.emailSet", "login.setup", "login.login", "pairing.start" })
    {
        var result = await dispatcher.DispatchAsync(CommandObj.Create(type,
            new { loginEmail = "attacker@gmail.com" }, approved: true));
        Assert(!result.Ok && result.Error!.Code == ErrorCodes.LocalOnly,
            type + ": " + JsonSerializer.Serialize(result, JsonUtil.Options));
    }
    AssertEq(0, os.Calls.Count);
});

TestAsync("login: password/OTP material in command params refused", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    foreach (var parms in new object[]
    {
        new { text = "hello", otp = "123456" },
        new { text = "hello", password = "secret123" },
    })
    {
        var result = await dispatcher.DispatchAsync(CommandObj.Create(
            "keyboard.type", parms));
        Assert(!result.Ok && result.Error!.Code == ErrorCodes.LocalOnly,
            JsonSerializer.Serialize(result, JsonUtil.Options));
    }
    AssertEq(0, os.Calls.Count);
});

TestAsync("origin: remote local claim + envelope origin tamper rejected", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var localClaim = await dispatcher.DispatchAsync(CommandObj.Create(
        "security.status", origin: "local"));
    Assert(!localClaim.Ok && localClaim.Error!.Code == ErrorCodes.LocalOnly);
    var localOk = await dispatcher.DispatchAsync(
        CommandObj.Create("security.status", origin: "local"), local: true);
    Assert(localOk.Ok);

    var secret = RandomNumberGenerator.GetBytes(32);
    var cmd = CommandObj.Create("file.delete",
        new { path = "C:\\x.txt" }, approved: true, origin: "voice");
    var env = EnvelopeCrypto.Encrypt("command", cmd.Id, "device-1",
        JsonSerializer.Serialize(cmd, JsonUtil.Options), secret, origin: "voice");
    var tampered = EnvelopeCrypto.Deserialize(EnvelopeCrypto.Serialize(env));
    tampered.Origin = "chat"; // flip voice->chat in transit
    AssertThrows(() => EnvelopeCrypto.Decrypt(tampered, secret));
    var processor = new EnvelopeProcessor(dispatcher, () => secret, "device-1");
    var (resultJson, error) = await processor.HandleAsync(
        EnvelopeCrypto.Serialize(tampered));
    Assert(resultJson is null && error == "decrypt_failed", error ?? "null");
    Assert(!os.Calls.Contains("file.delete"));
});


Test("login service: setup validates Gmail/password, auto-login, hash only stored", () =>
{
    var dir = TempDir("login-setup");
    var path = Path.Combine(dir, "login.json");
    var events = new List<string>();
    var login = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        logEvent: (evt, detail) => events.Add(evt + "|" + detail));
    Assert(!login.IsConfigured);
    AssertEq("", login.MaskedEmail);
    var notConfigured = login.LoginLocal("aamir@gmail.com", "password123");
    Assert(!notConfigured.Ok && notConfigured.ErrorCode == "login_not_configured");

    var badGmail = login.SetupLocal("aamir@example.com", "password123", "password123");
    Assert(!badGmail.Ok && badGmail.ErrorCode == "gmail_required", badGmail.Message);
    Assert(badGmail.Message.Contains("@gmail.com"), badGmail.Message);
    var shortPw = login.SetupLocal("aamir@gmail.com", "short", "short");
    Assert(!shortPw.Ok && shortPw.ErrorCode == "password_too_short");
    var mismatch = login.SetupLocal("aamir@gmail.com", "password123", "password124");
    Assert(!mismatch.Ok && mismatch.ErrorCode == "password_mismatch");
    Assert(!login.IsConfigured && !login.Session.IsLoggedIn());

    var ok = login.SetupLocal(" Aamir@Gmail.com ", "password123", "password123");
    Assert(ok.Ok, ok.Message);
    Assert(login.IsConfigured);
    AssertEq("aa***@gmail.com", login.MaskedEmail);
    Assert(login.Session.IsLoggedIn() && login.Session.IsFresh(),
        "setup ke baad auto login (fresh)");
    var snap = JsonSerializer.Serialize(login.Session.Snapshot(), JsonUtil.Options);
    Assert(snap.Contains("\"loggedIn\":true") && snap.Contains("\"verified\":true")
        && snap.Contains("\"fresh\":true") && snap.Contains("\"loggedInAt\"")
        && snap.Contains("\"remainingSec\""), snap);

    // Sirf salt+hash store hota hai, plain password kahin nahi.
    var raw = File.ReadAllText(path);
    Assert(!raw.Contains("password123"), "plain password must never be stored");
    var doc = JsonSerializer.Deserialize<LoginCredentialDocument>(raw, JsonUtil.Options)!;
    AssertEq("aamir@gmail.com", doc.Email);
    AssertEq(16, Convert.FromBase64String(doc.SaltB64).Length);
    Assert(doc.Iterations >= 210_000, "PBKDF2 iterations " + doc.Iterations);
    Assert(events.All(e => !e.Contains("password123")),
        "password must never be logged");

    var again = login.SetupLocal("doosra@gmail.com", "password123", "password123");
    Assert(!again.Ok && again.ErrorCode == "login_already_configured");
});

Test("login service: login/logout, wrong tries, 5 wrong = 5 minute lockout", () =>
{
    var dir = TempDir("login-lockout");
    var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
    var login = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(
            Path.Combine(dir, "login.json")),
        clock: () => now);
    Assert(login.SetupLocal("aamir@gmail.com", "password123", "password123").Ok);
    login.Logout("test logout");
    Assert(!login.Session.IsLoggedIn());

    var wrongEmail = login.LoginLocal("koi@gmail.com", "password123");
    Assert(!wrongEmail.Ok && wrongEmail.ErrorCode == "login_wrong");
    for (int i = 0; i < 3; i++)
        Assert(!login.LoginLocal("aamir@gmail.com", "ghalat-password").Ok);
    var fifth = login.LoginLocal("aamir@gmail.com", "ghalat-password");
    Assert(!fifth.Ok && fifth.ErrorCode == "login_locked_out", fifth.Message);
    Assert(login.LockoutUntil is not null &&
           login.LockoutUntil.Value == now.AddMinutes(5));
    // Lockout mein sahi password bhi nahi chalega.
    var duringLock = login.LoginLocal("aamir@gmail.com", "password123");
    Assert(!duringLock.Ok && duringLock.ErrorCode == "login_locked_out");
    Assert(!login.Session.IsLoggedIn());

    now = now.AddMinutes(5).AddSeconds(1);
    var ok = login.LoginLocal("aamir@gmail.com", "password123");
    Assert(ok.Ok, ok.Message);
    Assert(login.Session.IsLoggedIn() && login.Session.IsFresh());
    Assert(login.LockoutUntil is null, "sahi login par lockout saaf");
    // Session 15 ghante (Aamir order 2026-12-30), fresh sirf 30 minute.
    AssertEq(TimeSpan.FromHours(15), LoginService.SessionTtl);
    AssertEq(TimeSpan.FromMinutes(30), LoginService.FreshTtl);
    Assert(ok.Message.Contains("15 ghante"), ok.Message);
    now = now.AddMinutes(31);
    Assert(login.Session.IsLoggedIn(now) && !login.Session.IsFresh(now),
        "fresh 30 minute baad khatam, session barqarar");
    now = now.AddHours(8);
    Assert(login.Session.IsLoggedIn(now),
        "8 ghante par bhi logged in (purani hadd khatam)");
    now = now.AddHours(7);
    Assert(!login.Session.IsLoggedIn(now), "15 ghante baad session khatam");
});

Test("login service: change password + reset, credential survives restart", () =>
{
    var dir = TempDir("login-change-reset");
    var path = Path.Combine(dir, "login.json");
    var login = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path));
    Assert(login.SetupLocal("aamir@gmail.com", "password123", "password123").Ok);

    var wrongCurrent = login.ChangePasswordLocal(
        "ghalat-password", "nayapassword1", "nayapassword1");
    Assert(!wrongCurrent.Ok && wrongCurrent.ErrorCode == "login_wrong");
    var changed = login.ChangePasswordLocal(
        "password123", "nayapassword1", "nayapassword1");
    Assert(changed.Ok, changed.Message);
    Assert(login.Session.IsFresh(), "password change = fresh login");
    login.Logout();
    Assert(!login.LoginLocal("aamir@gmail.com", "password123").Ok,
        "purana password nahi chalega");
    Assert(login.LoginLocal("aamir@gmail.com", "nayapassword1").Ok);

    // Restart simulation (v0.10.4): mehfooz session wapas aata hai,
    // dobara login nahi mangta; fresh nahi milta.
    var restarted = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path));
    Assert(restarted.IsConfigured && restarted.Session.IsLoggedIn(),
        "update/restart par session mehfooz");
    Assert(!restarted.Session.IsFresh(),
        "restart par sensitive fresh password dobara lagega");
    Assert(restarted.LoginLocal("aamir@gmail.com", "nayapassword1").Ok);
    Assert(restarted.Session.IsFresh());

    var reset = restarted.ResetLocal();
    Assert(reset.Ok);
    Assert(!restarted.IsConfigured && !restarted.Session.IsLoggedIn());
    Assert(!restarted.LoginLocal("aamir@gmail.com", "nayapassword1").Ok);
    Assert(restarted.SetupLocal("aamir@gmail.com", "password123", "password123").Ok,
        "reset ke baad nayi setup ho sakti hai");
});

Test("login v0.10.4: session restart mehfooz, wajah saaf, lockout barqarar", () =>
{
    var dir = TempDir("login-v0104");
    var path = Path.Combine(dir, "login.json");
    var now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
    var login = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(login.SetupLocal("aamir@gmail.com", "password123", "password123").Ok);
    // Update/restart: nayi service wahi file, login barqarar, fresh nahi.
    now = now.AddHours(2);
    var restarted = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(restarted.Session.IsLoggedIn(), "restart par dobara login nahi");
    Assert(!restarted.Session.IsFresh(), "sensitive fresh dobara password");
    AssertEq("aamir@gmail.com", restarted.ConfiguredEmail);
    // Wajah saaf: ghalat Gmail alag, ghalat password alag, khali alag.
    restarted.Logout();
    var wrongGmail = restarted.LoginLocal("koi@gmail.com", "password123");
    Assert(!wrongGmail.Ok && wrongGmail.Message.Contains("Yeh Gmail set nahi"),
        wrongGmail.Message);
    var wrongPw = restarted.LoginLocal("aamir@gmail.com", "ghalat-password");
    Assert(!wrongPw.Ok && wrongPw.Message.Contains("Password ghalat hai"),
        wrongPw.Message);
    Assert(restarted.LoginLocal("", "password123").Message.Contains("Gmail khali"));
    Assert(restarted.LoginLocal("aamir@gmail.com", "").Message.Contains("Password khali"));
    // Logout ke baad restart par session wapas nahi.
    var afterLogout = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(!afterLogout.Session.IsLoggedIn(), "logout mehfooz session saaf");
    // Lockout restart par bhi barqarar (3 ghalat ho chuke, 2 aur).
    Assert(!afterLogout.LoginLocal("aamir@gmail.com", "ghalat-password").Ok);
    Assert(!afterLogout.LoginLocal("aamir@gmail.com", "ghalat-password").Ok);
    var fifth = afterLogout.LoginLocal("aamir@gmail.com", "ghalat-password");
    Assert(!fifth.Ok && fifth.ErrorCode == "login_locked_out", fifth.Message);
    var lockedRestart = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    var during = lockedRestart.LoginLocal("aamir@gmail.com", "password123");
    Assert(!during.Ok && during.ErrorCode == "login_locked_out" &&
           during.Message.Contains("Login band hai"), during.Message);
    // Session waqt khatam: 15 ghante baad restore nahi.
    now = now.AddMinutes(6);
    Assert(lockedRestart.LoginLocal("aamir@gmail.com", "password123").Ok);
    now = now.AddHours(16);
    var expired = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(!expired.Session.IsLoggedIn(), "waqt khatam session wapas nahi");
});

Test("login v0.10.8: purana 8h session 15h migration, expired zinda nahi", () =>
{
    var dir = TempDir("login-v0108-migration");
    var path = Path.Combine(dir, "login.json");
    var t0 = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
    var now = t0;
    var login = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(login.SetupLocal("aamir@gmail.com", "password123", "password123").Ok);
    // Purani v0.10.7 halat banao: persisted expiry loggedInAt+8h.
    var store = new ProtectedJsonStore<LoginCredentialDocument>(path);
    var doc = store.Load();
    doc.SessionLoggedInAtUtc = t0.ToString("o");
    doc.SessionExpiresAtUtc = t0.AddHours(8).ToString("o");
    Assert(store.Save(doc));
    // Update ke 7 ghante baad restart: session valid hai, expiry
    // loggedInAt+15h tak barh jaye aur persisted bhi update ho.
    now = t0.AddHours(7);
    var migrated = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(migrated.Session.IsLoggedIn(), "migration par dobara login nahi");
    AssertEq(t0.AddHours(15), migrated.Session.ExpiresAt!.Value);
    Assert(!migrated.Session.IsFresh(), "restart par fresh nahi milta");
    var saved = new ProtectedJsonStore<LoginCredentialDocument>(path).Load();
    AssertEq(t0.AddHours(15).ToString("o"), saved.SessionExpiresAtUtc);
    // 8 ghante wali purani hadd guzarne ke baad bhi restart par login.
    now = t0.AddHours(10);
    var stillIn = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(stillIn.Session.IsLoggedIn(), "10 ghante par bhi logged in");
    // 15 ghante baad khatam, restore nahi.
    now = t0.AddHours(15).AddMinutes(1);
    var expired = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(!expired.Session.IsLoggedIn(), "15 ghante baad session khatam");
    // Jo session pehle hi expire ho chuka ho (purani 8h expiry guzar
    // gayi) use migration zinda nahi karti.
    var doc2 = new ProtectedJsonStore<LoginCredentialDocument>(path).Load();
    doc2.SessionId = "purana-session";
    doc2.SessionLoggedInAtUtc = t0.ToString("o");
    doc2.SessionExpiresAtUtc = t0.AddHours(8).ToString("o");
    Assert(new ProtectedJsonStore<LoginCredentialDocument>(path).Save(doc2));
    now = t0.AddHours(9);
    var notRevived = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        clock: () => now);
    Assert(!notRevived.Session.IsLoggedIn(),
        "expire ho chuka purana session zinda nahi hota");
});

TestAsync("login v0.10.4: STOP pehle se ON ho to status login revoke nahi", async () =>
{
    var session = LoggedInSession();
    var stop = new EmergencyStopState(initiallyStopped: true);
    var (dispatcher, _, _) = MakeDispatcher(session: session, stop: stop);
    var ping = await dispatcher.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(ping.Ok && session.IsLoggedIn(),
        "STOP mein login/status session khatam na kare");
    var click = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new { x = 1, y = 2, button = "left", count = 1 }));
    Assert(!click.Ok && click.Error!.Code == ErrorCodes.Stopped);
    Assert(session.IsLoggedIn(), "STOP kaam roke, login nahi khatam kare");
    stop.ReEnableLocal();
    var click2 = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new { x = 1, y = 2, button = "left", count = 1 }));
    Assert(click2.Ok, "Dobara ON par wahi login chalega");
});

Test("password focus v0.10.4: patti/overlay focus nahi chheenegi", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    var pill = Read("src", "PcAgent.App", "StatusPillForm.cs");
    Assert(pill.Contains("0x08000000") &&
           pill.Contains("WS_EX_NOACTIVATE"),
        "patti NOACTIVATE, keyboard focus nahi chheenegi");
    Assert(!pill.Contains("if (Visible) TopMost = true;"),
        "har tick TopMost focus nahi chheenega");
    var floating = Read("src", "PcAgent.App", "FloatingAssistantForm.cs");
    Assert(floating.Contains("WsExNoActivate") &&
           floating.Contains("SetNoActivate(true)") &&
           floating.Contains("SetNoActivate(false)"),
        "gol button NOACTIVATE, panel par hi activate");
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(main.Contains("box.ReadOnly = false") &&
           main.Contains("box.TabStop = true") &&
           main.Contains("lab.Click") &&
           main.Contains("_loginPwBox.Focus()"),
        "password khana enabled, click/label par focus+cursor");
    Assert(main.Contains("void Vis(Control? c, bool v)"),
        "refresh parent card bila wajah nahi chhooyega");
});

TestAsync("stop persistence: STOP restart par bhi ON, session revoke, local re-enable", async () =>
{
    var dir = TempDir("stop-persist");
    var settingsPath = Path.Combine(dir, "settings.json");
    var settings = new AgentSettings { LoginEmail = "aamir@gmail.com" };
    settings.Save(settingsPath);

    // App STOP dabata hai: persist settings mein likhta hai.
    var stop = new EmergencyStopState(settings.EmergencyStopped, stopped =>
    {
        settings.EmergencyStopped = stopped;
        settings.Save(settingsPath);
    });
    stop.Stop();
    Assert(stop.IsStopped);
    Assert(AgentSettings.Load(settingsPath).EmergencyStopped,
        "STOP settings file mein save hona chahiye");

    // Restart simulation: stored true se nayi state — stopped hi rahegi,
    // khud ON kabhi nahi hogi.
    var loaded = AgentSettings.Load(settingsPath);
    var restartedStop = new EmergencyStopState(loaded.EmergencyStopped,
        stopped =>
        {
            loaded.EmergencyStopped = stopped;
            loaded.Save(settingsPath);
        });
    Assert(restartedStop.IsStopped, "restart par STOP ON rehna chahiye");

    // Dispatcher: STOP mein sirf ping/health.status pass, kaam band.
    // v0.10.4: pehle se ON STOP login revoke nahi karta (login
    // STOP mein bhi ho sakta hai, kaam Dobara ON ke baad).
    var session = LoggedInSession();
    var (dispatcher, os, _) = MakeDispatcher(session: session);
    // MakeDispatcher apna stop banata hai; is test ke liye wahi istemal
    // karne ke bajaye naya dispatcher restartedStop ke saath:
    var stopDispatcher = new CommandDispatcher(new DispatcherOptions
    {
        Os = os,
        Settings = () => loaded,
        IsPaired = () => true,
        DeviceName = "TestPC",
        Stop = restartedStop,
        Session = session,
    });
    var work = await stopDispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "chrome" }));
    Assert(!work.Ok && work.Error!.Code == ErrorCodes.Stopped);
    Assert(session.IsLoggedIn(), "pehle se ON STOP login revoke nahi karega");
    var ping = await stopDispatcher.DispatchAsync(
        CommandObj.Create("status.ping"));
    Assert(ping.Ok && DataJson(ping).Contains("\"stopped\":true"), DataJson(ping));
    var health = await stopDispatcher.DispatchAsync(
        CommandObj.Create("health.status"));
    Assert(health.Ok, JsonSerializer.Serialize(health, JsonUtil.Options));

    // Sirf local re-enable: persist false. v0.10.4: pehle se ON
    // STOP ne login revoke nahi kiya, wahi session chalega.
    restartedStop.ReEnableLocal();
    Assert(!restartedStop.IsStopped);
    Assert(!AgentSettings.Load(settingsPath).EmergencyStopped);
    var afterStop = await stopDispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "chrome" }));
    Assert(afterStop.Ok,
        "Dobara ON par mehfooz login chalega: " +
        JsonSerializer.Serialize(afterStop, JsonUtil.Options));
});



// ---------- task checkpoints / resume / workspaces / connectors / pipeline ----------

TaskCheckpointManager MakeTasks(string dir, Func<DateTimeOffset>? clock = null) =>
    new(new ProtectedJsonStore<TaskStoreDocument>(Path.Combine(dir, "tasks.json")),
        clock);
WorkspaceManager MakeWorkspaces(string dir) => new(
    new ProtectedJsonStore<WorkspaceStoreDocument>(Path.Combine(dir, "ws.json")), dir);
ConnectorRegistry MakeConnectors(string dir) => new(
    new ProtectedJsonStore<ConnectorStoreDocument>(Path.Combine(dir, "conn.json")));

static string DataJson(ResultObj r) => JsonSerializer.Serialize(r.Data, JsonUtil.Options);
static string? DataString(ResultObj r, string prop) =>
    r.Data?[prop]?.GetValue<string>();

Test("checkpoint: save/load across restart + redaction", () =>
{
    var dir = TempDir("ckpt-restart");
    var tasks = MakeTasks(dir);
    var task = tasks.Create("Video edit",
        "OTP code 123456 hai, password=hunter2, api key sk-abcdefghijklmnop1234",
        "chat", "", new[]
        {
            new TaskStep { Title = "Clips import" },
            new TaskStep { Title = "Export" },
        });
    tasks.Checkpoint(task.TaskId, 0, "complete", null, null,
        "CapCut khula hai", null, null, null, null, null,
        "screenshot " + new string('A', 300));
    // Simulate app/PC restart: brand-new manager over the same file.
    var reloaded = MakeTasks(dir).Get(task.TaskId);
    Assert(reloaded is not null);
    AssertEq(StepStatuses.Done, reloaded!.Steps[0].Status);
    AssertEq(1, reloaded.CurrentStepIndex);
    var raw = File.ReadAllText(Path.Combine(dir, "tasks.json"));
    Assert(!raw.Contains("123456") && !raw.Contains("hunter2") &&
           !raw.Contains("sk-abcdefghijklmnop") && !raw.Contains(new string('A', 300)),
        "checkpoint file must never contain OTP/password/key/screenshot blob");
    Assert(raw.Contains("[redacted]"));
});

TestAsync("resume rule: expiry mid-video-edit -> approved task COMPLETES", async () =>
{
    var dir = TempDir("expiry-complete");
    var tasks = MakeTasks(dir);
    var workspaces = MakeWorkspaces(dir);
    var connectors = MakeConnectors(dir);
    connectors.CreateChannel("Channel A");
    var (dispatcher, os, _) = MakeDispatcher(
        session: LoggedInSession(), tasks: tasks,
        workspaces: workspaces, connectors: connectors);
    var ws = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "Channel A" }));
    Assert(ws.Ok, DataJson(ws));
    var wsId = DataString(ws, "workspaceId")!;
    var created = await dispatcher.DispatchAsync(CommandObj.Create(
        "pipeline.create",
        new { workspaceId = wsId, title = "Video 1", materialSource = "Downloads",
              competitorOrNiche = "tech shorts", clipSource = "claude",
              approvedCostCredits = 100.0 },
        approved: true));
    Assert(created.Ok, DataJson(created));
    var taskId = created.Data!["task"]!["taskId"]!.GetValue<string>();
    var expiryChannelFolder = created.Data!["dateFolder"]!
        .GetValue<string>();

    // User unavailable ~1 hour: session expires. New dispatcher, unverified.
    var (expired, os2, _) = MakeDispatcher(
        session: new LoginSessionState(), tasks: tasks,
        workspaces: workspaces, connectors: connectors);
    // Bound in-scope work continues: open CapCut for step 7, checkpoint it.
    var open = await expired.DispatchAsync(CommandObj.Create(
        "app.open", new { target = "capcut", taskId, stepIndex = 7 }));
    Assert(open.Ok, "in-scope running task work must continue: " + DataJson(open));
    // Remaining steps complete in order, still unverified (in scope).
    // v0.6.8 workflow 16 steps; gates start par approved scope mein.
    for (int i = 0; i <= 15; i++)
    {
        var ckpt = await expired.DispatchAsync(CommandObj.Create(
            "task.checkpoint",
            new
            {
                taskId, stepIndex = i, stepAction = "complete",
                source = i == 8 ? "chatgpt" : i >= 14 ? "pc-folder" : null,
                gateApproved = true,
                policyChecklist = i == 5
                    ? VideoPipelineTemplate.PolicyChecklistItems : null,
                outputPath = i is 12 or 14 or 15
                    ? Path.Combine(expiryChannelFolder,
                        i == 12 ? "clips" : "video.mp4") : null,
                note = i == 13 ? "export verify ho gaya" : null,
            }));
        Assert(ckpt.Ok, $"step {i}: " +
            JsonSerializer.Serialize(ckpt, JsonUtil.Options));
    }
    var done = await expired.DispatchAsync(CommandObj.Create(
        "task.complete",
        new { taskId, completionReport = "Video tayyar hai, export verify ho gaya." }));
    Assert(done.Ok, DataJson(done));
    AssertEq(TaskStatuses.Completed, tasks.Get(taskId)!.Status);
    Assert(tasks.Get(taskId)!.ReportQueued, "report queued for user return");
    var ping = await expired.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(DataJson(ping).Contains("Video tayyar hai"), DataJson(ping));
});

TestAsync("resume rule: expiry blocks NEW task/command, running task not paused", async () =>
{
    var dir = TempDir("expiry-new-blocked");
    var tasks = MakeTasks(dir);
    var (dispatcher, _, _) = MakeDispatcher(session: LoggedInSession(), tasks: tasks);
    var created = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.create", new { title = "Edit", steps = new[] { "a", "b" } }));
    var taskId = DataString(created, "taskId")!;
    var (expired, os, _) = MakeDispatcher(session: new LoginSessionState(), tasks: tasks);
    var newTask = await expired.DispatchAsync(CommandObj.Create(
        "task.create", new { title = "Naya kaam", steps = new[] { "x" } }));
    Assert(!newTask.Ok && newTask.Error!.Code == ErrorCodes.LoginRequired);
    var unbound = await expired.DispatchAsync(CommandObj.Create(
        "app.open", new { target = "chrome" }));
    Assert(!unbound.Ok && unbound.Error!.Code == ErrorCodes.LoginRequired);
    AssertEq(TaskStatuses.Active, tasks.Get(taskId)!.Status,
        "expiry must NOT pause the running approved task");
    AssertEq(0, os.Calls.Count);
});

TestAsync("resume rule: out-of-scope sensitive step pauses for fresh login", async () =>
{
    var dir = TempDir("out-of-scope");
    var tasks = MakeTasks(dir);
    var (dispatcher, _, _) = MakeDispatcher(session: LoggedInSession(), tasks: tasks);
    var created = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.create", new { title = "Edit", steps = new[] { "a", "b" } }));
    var taskId = DataString(created, "taskId")!;
    // Session expires; a sensitive delete was NOT in the approved scope.
    var (expired, os, _) = MakeDispatcher(session: new LoginSessionState(), tasks: tasks);
    var del = await expired.DispatchAsync(CommandObj.Create(
        "file.delete", new { path = "C:\\x.txt", taskId, stepIndex = 1 },
        approved: true));
    Assert(!del.Ok && del.Error!.Code == ErrorCodes.LoginRequired, DataJson(del));
    var task = tasks.Get(taskId)!;
    AssertEq(TaskStatuses.Paused, task.Status);
    Assert(task.PendingApproval.Contains("fresh login"), task.PendingApproval);
    Assert(!os.Calls.Contains("file.delete"));
});

TestAsync("resume: crash -> checkpoint, fresh login resumes exact step, done not repeated", async () =>
{
    var dir = TempDir("crash-resume");
    var tasks = MakeTasks(dir);
    var (dispatcher, _, _) = MakeDispatcher(session: LoggedInSession(), tasks: tasks);
    var created = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.create",
        new { title = "Pipeline", steps = new[] { "script", "clips", "export" } }));
    var taskId = DataString(created, "taskId")!;
    await dispatcher.DispatchAsync(CommandObj.Create("task.checkpoint",
        new { taskId, stepIndex = 0, stepAction = "complete",
              stateSummary = "screen 1920x1080; windows: CapCut" }));
    await dispatcher.DispatchAsync(CommandObj.Create("task.checkpoint",
        new { taskId, stepIndex = 1, stepAction = "begin" }));
    // Crash/restart: new manager + recovery.
    var tasks2 = MakeTasks(dir);
    var recovered = tasks2.RecoverInterrupted();
    AssertEq(1, recovered.Count);
    AssertEq(TaskStatuses.Paused, tasks2.Get(taskId)!.Status);
    AssertEq(StepStatuses.Uncertain, tasks2.Get(taskId)!.Steps[1].Status,
        "begun-but-unfinished step is uncertain, not blindly repeated");
    // Resume blocked unverified, and blocked with stale (not fresh) session.
    var (unverified, _, _) = MakeDispatcher(session: new LoginSessionState(), tasks: tasks2);
    var blocked = await unverified.DispatchAsync(CommandObj.Create(
        "task.resume", new { taskId }));
    Assert(!blocked.Ok && blocked.Error!.Code == ErrorCodes.LoginRequired);
    var (stale, _, _) = MakeDispatcher(
        session: LoggedInSession(fresh: false), tasks: tasks2);
    var staleBlocked = await stale.DispatchAsync(CommandObj.Create(
        "task.resume", new { taskId }));
    Assert(!staleBlocked.Ok &&
           staleBlocked.Error!.Code == ErrorCodes.LoginFreshRequired, DataJson(staleBlocked));
    // Fresh login: resume returns exact step + recheck + uncertain flag.
    var (fresh, _, _) = MakeDispatcher(session: LoggedInSession(), tasks: tasks2);
    var resumed = await fresh.DispatchAsync(CommandObj.Create(
        "task.resume", new { taskId }));
    Assert(resumed.Ok, DataJson(resumed));
    var json = DataJson(resumed);
    Assert(json.Contains("\"resumeFromStepIndex\":1"), json);
    Assert(json.Contains("\"requiresStateRecheck\":true"), json);
    Assert(json.Contains("\"completedStepIndexes\":[0]"), json);
    Assert(json.Contains("\"uncertainStepIndexes\":[1]"), json);
    AssertEq(TaskStatuses.Active, tasks2.Get(taskId)!.Status);
    // Completed step can never be re-begun.
    var repeat = await fresh.DispatchAsync(CommandObj.Create("task.checkpoint",
        new { taskId, stepIndex = 0, stepAction = "begin" }));
    Assert(!repeat.Ok, "done step must not repeat");
    // Ping reports paused tasks after another pause.
    await fresh.DispatchAsync(CommandObj.Create("task.pause",
        new { taskId, reason = "awaiting_decision" }));
    var ping = await fresh.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(DataJson(ping).Contains("pausedTasks"), DataJson(ping));
    Assert(DataJson(ping).Contains(taskId), DataJson(ping));
});

TestAsync("resume: voice may resume normal task, never sensitive task", async () =>
{
    var dir = TempDir("voice-resume");
    var tasks = MakeTasks(dir);
    var (dispatcher, _, _) = MakeDispatcher(session: LoggedInSession(), tasks: tasks);
    var normal = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.create", new { title = "Folder banao", steps = new[] { "mkdir" } }));
    var normalId = DataString(normal, "taskId")!;
    await dispatcher.DispatchAsync(CommandObj.Create(
        "task.pause", new { taskId = normalId, reason = "crash_or_restart" }));
    var sensitive = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.create",
        new
        {
            title = "Cleanup",
            steps = new object[]
            {
                new { title = "delete purani files", commandType = "file.delete",
                      sensitive = true },
            },
        }, approved: true));
    var sensitiveId = DataString(sensitive, "taskId")!;
    await dispatcher.DispatchAsync(CommandObj.Create(
        "task.pause", new { taskId = sensitiveId, reason = "crash_or_restart" }));
    // Login ke baghair voice resume bhi band hai.
    var (loggedOut, _, _) = MakeDispatcher(session: new LoginSessionState(), tasks: tasks);
    var blockedResume = await loggedOut.DispatchAsync(CommandObj.Create(
        "task.resume", new { taskId = normalId }, origin: "voice"));
    Assert(!blockedResume.Ok &&
           blockedResume.Error!.Code == ErrorCodes.LoginRequired,
        DataJson(blockedResume));
    // Fresh login ke saath voice normal task resume kar sakti hai.
    var (voice, _, _) = MakeDispatcher(session: LoggedInSession(), tasks: tasks);
    var okResume = await voice.DispatchAsync(CommandObj.Create(
        "task.resume", new { taskId = normalId }, origin: "voice"));
    Assert(okResume.Ok, DataJson(okResume));
    var refused = await voice.DispatchAsync(CommandObj.Create(
        "task.resume", new { taskId = sensitiveId }, origin: "voice"));
    Assert(!refused.Ok && refused.Error!.Code == ErrorCodes.VoiceRefused);
    AssertEq(TaskStatuses.Paused, tasks.Get(sensitiveId)!.Status);
});

Test("checkpoint: retention expiry after 7 days", () =>
{
    var dir = TempDir("retention");
    var now = DateTimeOffset.UtcNow;
    var tasks = MakeTasks(dir, () => now);
    var task = tasks.Create("Purana kaam", "", "chat", "",
        new[] { new TaskStep { Title = "a" } });
    tasks.Pause(task.TaskId, "awaiting_decision");
    now = now.AddDays(8);
    Assert(tasks.Get(task.TaskId) is null, "7-day retention must expire checkpoint");
});

TestAsync("stop: halts immediately and pauses running task", async () =>
{
    var dir = TempDir("stop-pause");
    var tasks = MakeTasks(dir);
    var (dispatcher, os, stop) = MakeDispatcher(
        session: LoggedInSession(), tasks: tasks);
    var created = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.create", new { title = "Edit", steps = new[] { "a" } }));
    var taskId = DataString(created, "taskId")!;
    stop.Stop();
    var blocked = await dispatcher.DispatchAsync(CommandObj.Create(
        "app.open", new { target = "capcut", taskId, stepIndex = 0 }));
    Assert(!blocked.Ok && blocked.Error!.Code == ErrorCodes.Stopped);
    AssertEq(TaskStatuses.Paused, tasks.Get(taskId)!.Status);
    AssertEq(0, os.Calls.Count);
});

TestAsync("workspace: isolation of tasks, outputs and activity logs", async () =>
{
    var dir = TempDir("ws-isolation");
    var tasks = MakeTasks(dir);
    var workspaces = MakeWorkspaces(dir);
    var (dispatcher, _, _) = MakeDispatcher(
        session: LoggedInSession(), tasks: tasks, workspaces: workspaces);
    var a = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "Channel A" }));
    var b = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "Channel B" }));
    var aId = DataString(a, "workspaceId")!;
    var bId = DataString(b, "workspaceId")!;
    var taskA = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.create", new { title = "A video", workspaceId = aId,
                             steps = new[] { "x" } }));
    Assert(taskA.Ok, DataJson(taskA));
    var listB = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.list", new { workspaceId = bId }));
    Assert(!DataJson(listB).Contains("A video"),
        "workspace B must not see workspace A tasks: " + DataJson(listB));
    var listA = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.list", new { workspaceId = aId }));
    Assert(DataJson(listA).Contains("A video"));
    // Output path escaping into the other workspace is refused.
    var bFolder = workspaces.FolderPath(workspaces.Get(bId)!);
    var escape = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.create",
        new
        {
            title = "Escape", workspaceId = aId, steps = new[] { "x" },
            paths = new object[]
            {
                new { kind = "output", path = Path.Combine(bFolder, "out.mp4") },
            },
        }));
    Assert(!escape.Ok && escape.Error!.Code == ErrorCodes.PolicyRefused,
        DataJson(escape));
    // Per-workspace activity log exists only in A.
    var aFolder = workspaces.FolderPath(workspaces.Get(aId)!);
    Assert(File.Exists(Path.Combine(aFolder, "activity.jsonl")));
    Assert(!File.Exists(Path.Combine(bFolder, "activity.jsonl")));
    // Switch + archive.
    var switched = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.switch", new { workspaceId = bId }));
    Assert(switched.Ok && DataJson(switched).Contains("\"active\":true"));
    var archived = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.archive", new { workspaceId = bId }));
    Assert(archived.Ok);
    var voiceArchive = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.archive", new { workspaceId = aId }, origin: "voice"));
    Assert(!voiceArchive.Ok && voiceArchive.Error!.Code == ErrorCodes.VoiceRefused);
});

TestAsync("connector: registry redaction, attestation, permissions, cost gate", async () =>
{
    var dir = TempDir("connectors");
    var tasks = MakeTasks(dir);
    var workspaces = MakeWorkspaces(dir);
    var connectors = MakeConnectors(dir);
    connectors.CreateChannel("Videos Channel");
    var (dispatcher, _, _) = MakeDispatcher(session: LoggedInSession(),
        tasks: tasks, workspaces: workspaces, connectors: connectors);
    var ws = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "Videos" }));
    var wsId = DataString(ws, "workspaceId")!;
    // Secret material in params is refused, never stored.
    var secretAttempt = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.register",
        new { label = "EL", platform = "elevenlabs", loginRoute = "api-key-secure-entry",
              apiKey = "sk-should-never-store" }));
    Assert(!secretAttempt.Ok, DataJson(secretAttempt));
    var registered = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.register",
        new { label = "ElevenLabs main", platform = "elevenlabs",
              accountLabel = "aamir@example.com",
              loginRoute = "api-key-secure-entry",
              allowedTasks = new[] { "voice" },
              creditCostNotes = "paid plan", workspaceId = wsId }));
    Assert(registered.Ok, DataJson(registered));
    Assert(DataJson(registered).Contains("aa***@example.com"), DataJson(registered));
    Assert(!File.ReadAllText(Path.Combine(dir, "conn.json"))
        .Contains("aamir@example.com"), "full account label must not be stored");
    var connectorId = DataString(registered, "connectorId")!;
    // Second account on same platform needs attestation.
    var second = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.register",
        new { label = "EL doosra", platform = "elevenlabs",
              accountLabel = "other@example.com", loginRoute = "browser-profile" }));
    Assert(!second.Ok && second.Error!.Code == ErrorCodes.PolicyRefused,
        DataJson(second));
    var secondAttested = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.register",
        new { label = "EL work paid", platform = "elevenlabs",
              accountLabel = "work@example.com", loginRoute = "browser-profile",
              policyAttestation = true }));
    Assert(secondAttested.Ok, DataJson(secondAttested));
    // Cost gate: credits without approval refused; approved passes.
    var noApproval = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.use",
        new { connectorId, workspaceId = wsId, taskKind = "voice",
              estimatedCredits = 50.0 }));
    Assert(!noApproval.Ok &&
           noApproval.Error!.Code == ErrorCodes.ApprovalRequired, DataJson(noApproval));
    var approved = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.use",
        new { connectorId, workspaceId = wsId, taskKind = "voice",
              estimatedCredits = 50.0 }, approved: true));
    Assert(approved.Ok, DataJson(approved));
    // Wrong workspace / wrong task kind refused.
    var ws2 = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "Doosra" }));
    var wrongWs = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.use",
        new { connectorId, workspaceId = DataString(ws2, "workspaceId"),
              taskKind = "voice", estimatedCredits = 0.0 }, approved: true));
    Assert(!wrongWs.Ok && wrongWs.Error!.Code == ErrorCodes.PolicyRefused);
    var wrongKind = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.use",
        new { connectorId, workspaceId = wsId, taskKind = "music",
              estimatedCredits = 0.0 }, approved: true));
    Assert(!wrongKind.Ok && wrongKind.Error!.Code == ErrorCodes.PolicyRefused);
    // Voice can never use connectors (spending/external accounts).
    var voiceUse = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.use",
        new { connectorId, workspaceId = wsId, taskKind = "voice",
              estimatedCredits = 0.0 }, origin: "voice"));
    Assert(!voiceUse.Ok && voiceUse.Error!.Code == ErrorCodes.VoiceRefused);
});

TestAsync("elevenlabs: account rotation / limit evasion refused", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    foreach (var text in new[]
    {
        "ElevenLabs ke liye 5 gmail bana kar free voice lo",
        "quota khatam ho to account badal do",
        "rotate account when credits exhaust",
    })
    {
        var result = await dispatcher.DispatchAsync(CommandObj.Create(
            "keyboard.type", new { text }));
        Assert(!result.Ok && result.Error!.Code == ErrorCodes.PolicyRefused,
            text + " -> " + DataJson(result));
        Assert(result.Error!.Message.Contains("paid plan"), result.Error.Message);
    }
    var legit = await dispatcher.DispatchAsync(CommandObj.Create(
        "keyboard.type", new { text = "ElevenLabs paid plan se voice banao" }));
    Assert(legit.Ok);
    Assert(os.Calls.Contains("keyboard.type"));
});

TestAsync("pipeline: ordering, thumbnail ChatGPT-only, script checklist, resume mid-pipeline", async () =>
{
    var dir = TempDir("pipeline");
    var tasks = MakeTasks(dir);
    var workspaces = MakeWorkspaces(dir);
    var connectors = MakeConnectors(dir);
    connectors.CreateChannel("YT Channel");
    var (dispatcher, _, _) = MakeDispatcher(session: LoggedInSession(),
        tasks: tasks, workspaces: workspaces, connectors: connectors);
    var ws = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "YT Channel" }));
    var wsId = DataString(ws, "workspaceId")!;
    var created = await dispatcher.DispatchAsync(CommandObj.Create(
        "pipeline.create",
        new { workspaceId = wsId, title = "Video 1",
              materialSource = "Downloads folder",
              competitorOrNiche = "competitor tech channel",
              clipSource = "claude", approvedCostCredits = 200.0 },
        approved: true));
    Assert(created.Ok, JsonSerializer.Serialize(created, JsonUtil.Options));
    var taskId = created.Data!["task"]!["taskId"]!.GetValue<string>();
    Assert(DataJson(created).Contains("reused-content"), DataJson(created));
    // Out-of-order completion refused.
    var outOfOrder = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.checkpoint",
        new { taskId, stepIndex = 3, stepAction = "complete", source = "chatgpt" }));
    Assert(!outOfOrder.Ok, "steps must complete in order");
    // Tartib: 0 material, 1 title search, 2 title analyze,
    // 3 cloud title (title-ok gate), 4 script analyze,
    // 5 cloud script (checklist + script-ok), 6 prompts,
    // 7 clips (paid gate), 8 thumbnail ChatGPT-only.
    foreach (var i in new[] { 0, 1, 2 })
    {
        var r = await dispatcher.DispatchAsync(CommandObj.Create(
            "task.checkpoint", new { taskId, stepIndex = i, stepAction = "complete" }));
        Assert(r.Ok, DataJson(r));
    }
    var noGate = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.checkpoint", new { taskId, stepIndex = 3, stepAction = "complete" }));
    Assert(!noGate.Ok &&
           noGate.Error!.Code == ErrorCodes.ApprovalRequired, DataJson(noGate));
    var titleOk = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.checkpoint",
        new { taskId, stepIndex = 3, stepAction = "complete",
              source = "claude", gateApproved = true }));
    Assert(titleOk.Ok, DataJson(titleOk));
    var scriptAnalyze = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.checkpoint", new { taskId, stepIndex = 4, stepAction = "complete" }));
    Assert(scriptAnalyze.Ok, DataJson(scriptAnalyze));
    var noChecklist = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.checkpoint",
        new { taskId, stepIndex = 5, stepAction = "complete",
              gateApproved = true }));
    Assert(!noChecklist.Ok, DataJson(noChecklist));
    var script = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.checkpoint",
        new { taskId, stepIndex = 5, stepAction = "complete", source = "claude",
              gateApproved = true,
              policyChecklist = VideoPipelineTemplate.PolicyChecklistItems }));
    Assert(script.Ok, DataJson(script));
    foreach (var i in new[] { 6, 7 })
    {
        var r = await dispatcher.DispatchAsync(CommandObj.Create(
            "task.checkpoint",
            new { taskId, stepIndex = i, stepAction = "complete",
                  gateApproved = true }));
        Assert(r.Ok, DataJson(r));
    }
    // Thumbnail from any source other than ChatGPT refused.
    var wrongThumb = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.checkpoint",
        new { taskId, stepIndex = 8, stepAction = "complete", source = "claude" }));
    Assert(!wrongThumb.Ok &&
           wrongThumb.Error!.Code == ErrorCodes.PolicyRefused, DataJson(wrongThumb));
    var thumb = await dispatcher.DispatchAsync(CommandObj.Create(
        "task.checkpoint",
        new { taskId, stepIndex = 8, stepAction = "complete", source = "chatgpt",
              outputPath = Path.Combine(
                  workspaces.FolderPath(workspaces.Get(wsId)!), "thumb.png") }));
    Assert(thumb.Ok, DataJson(thumb));
    // Crash mid-pipeline -> resume exactly at stock step (9).
    var tasks2 = MakeTasks(dir);
    tasks2.RecoverInterrupted();
    var (fresh, _, _) = MakeDispatcher(session: LoggedInSession(),
        tasks: tasks2, workspaces: workspaces);
    var resumed = await fresh.DispatchAsync(CommandObj.Create(
        "task.resume", new { taskId }));
    Assert(resumed.Ok, DataJson(resumed));
    Assert(DataJson(resumed).Contains("\"resumeFromStepIndex\":9"),
        DataJson(resumed));
    Assert(DataJson(resumed).Contains(
        "\"completedStepIndexes\":[0,1,2,3,4,5,6,7,8]"),
        DataJson(resumed));
});



Test("connectors v0.6.7: catalog har platform maqsad/connect/free-paid", () =>
{
    var expected = new[]
    {
        "anyvoicelab", "canva", "capcut", "chatgpt", "claude",
        "elevenlabs",
        "facebook", "gemini", "google-drive", "ideogram", "leonardo",
        "pexels", "pixabay", "suno", "udio", "youtube",
    };
    AssertEq(string.Join(",", expected),
        string.Join(",", ConnectorCatalog.All.Select(e => e.Platform)),
        "catalog dictionary tartib mein, sab platforms");
    foreach (var entry in ConnectorCatalog.All)
    {
        Assert(ConnectorPlatforms.All.Contains(entry.Platform),
            entry.Platform);
        Assert(entry.Purposes.Length > 0 &&
               entry.Purposes.All(p => ConnectorPurposes.All.Contains(p)),
            entry.Platform + " maqsad");
        Assert(ConnectorLoginRoutes.All.Contains(entry.ConnectMethod),
            entry.Platform + " connect tareeqa");
        Assert(entry.ConnectUrl.StartsWith("https://"),
            entry.Platform + " connect url https");
        Assert(entry.CostNote.Length > 5 &&
               (entry.CostNote.Contains("Free") ||
                entry.CostNote.Contains("free") ||
                entry.CostNote.Contains("Credits") ||
                entry.CostNote.Contains("credits")),
            entry.Platform + " free/paid saaf: " + entry.CostNote);
        AssertEq(entry.CostTier,
            ZeroCostPolicy.DefaultTier(entry.Platform),
            entry.Platform + " zero-cost default tier");
    }
    // Maqsad routing pin: jo cheez jis kaam ke liye, wahi se.
    AssertEq("claude", ConnectorCatalog
        .PlatformsForPurpose("script")[0]);
    AssertEq("claude", ConnectorCatalog
        .PlatformsForPurpose("title")[0]);
    AssertEq("claude", ConnectorCatalog
        .PlatformsForPurpose("description")[0]);
    AssertEq("chatgpt", ConnectorCatalog
        .PlatformsForPurpose("thumbnail")[0]);
    AssertEq("canva", ConnectorCatalog
        .PlatformsForPurpose("design")[0]);
    AssertEq("anyvoicelab", ConnectorCatalog
        .PlatformsForPurpose("voice")[0]);
    AssertEq("elevenlabs", ConnectorCatalog
        .PlatformsForPurpose("voice")[1]);
    // AnyVoiceLab terms note saaf: free commercial mana.
    var avl = ConnectorCatalog.Find("anyvoicelab")!;
    Assert(avl.CostNote.Contains("commercial use mana") &&
           avl.CostNote.Contains("Premium"), avl.CostNote);
    Assert(avl.ConnectUrl.Contains("anyvoicelab.com"));
    AssertEq("suno", ConnectorCatalog
        .PlatformsForPurpose("music")[0]);
    AssertEq("pexels", ConnectorCatalog
        .PlatformsForPurpose("stock")[0]);
    AssertEq("capcut", ConnectorCatalog
        .PlatformsForPurpose("edit")[0]);
    AssertEq("youtube", ConnectorCatalog
        .PlatformsForPurpose("upload")[0]);
    AssertEq("google-drive", ConnectorCatalog
        .PlatformsForPurpose("storage")[0]);
});

TestAsync("connectors v0.6.7: halat, connect local-only, test, choose", async () =>
{
    var dir = TempDir("connectors-v067");
    var connectors = MakeConnectors(dir);
    var v067Channel = connectors.CreateChannel("Main Channel");
    var (dispatcher, _, _) = MakeDispatcher(connectors: connectors);

    var catalog = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.catalog", new { }));
    Assert(catalog.Ok, DataJson(catalog));
    foreach (var name in new[] { "Claude (Cloud AI)", "ChatGPT",
                 "Canva", "CapCut", "ElevenLabs", "YouTube",
                 "Facebook", "Google Drive", "Gemini", "Leonardo",
                 "Ideogram", "Pexels", "Pixabay", "Suno", "Udio" })
        Assert(DataJson(catalog).Contains(name), name);
    Assert(DataJson(catalog).Contains("\"connected\":false"),
        DataJson(catalog));
    Assert(DataJson(catalog).Contains("password/OTP kabhi nahi"),
        DataJson(catalog));

    // Connect tasdeeq remote/chat se mana — sirf app se.
    var remote = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.connect", new { platform = "claude" }));
    Assert(!remote.Ok &&
           remote.Error!.Code == ErrorCodes.LocalOnly,
        DataJson(remote));
    var remoteOff = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.disconnect", new { platform = "claude" }));
    Assert(!remoteOff.Ok &&
           remoteOff.Error!.Code == ErrorCodes.LocalOnly);

    // App (local) se connect: record catalog se banta hai, koi
    // secret nahi, account masked.
    var local = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.connect",
        new { platform = "claude", accountLabel = "aamir@gmail.com" },
        origin: "local"), local: true);
    Assert(local.Ok, DataJson(local));
    Assert(DataJson(local).Contains("\"connected\":true"),
        DataJson(local));
    Assert(!DataJson(local).Contains("aamir@gmail.com"),
        "account masked hi save ho");
    var claude = connectors.List("claude").Single();
    Assert(claude.AllowedTasks.Contains("script") &&
           claude.AllowedTasks.Contains("title") &&
           claude.AllowedTasks.Contains("description"));
    AssertEq("browser-profile", claude.LoginRoute);
    AssertEq("free", claude.CostTier);

    // Choose: script Claude (connect, free), voice AnyVoiceLab
    // free pehle — connect nahi to needsConnect, approval nahi.
    var script = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.choose", new { purpose = "script" }));
    Assert(script.Ok && DataJson(script).Contains("\"claude\"") &&
           DataJson(script).Contains("\"connected\":true") &&
           DataJson(script).Contains("\"needsApproval\":false"),
        DataJson(script));
    var voice = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.choose", new { purpose = "voice" }));
    Assert(voice.Ok &&
           DataJson(voice).Contains("\"anyvoicelab\"") &&
           DataJson(voice).Contains("\"connected\":false") &&
           DataJson(voice).Contains("\"needsApproval\":false"),
        DataJson(voice));

    // Test: connect na ho to saaf wajah, connect ho to natija save.
    var testOff = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.test", new { platform = "canva" }));
    Assert(testOff.Ok &&
           DataJson(testOff).Contains("\"connected\":false") &&
           DataJson(testOff).Contains("connect nahi hai"),
        DataJson(testOff));
    var testOn = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.test", new { platform = "claude" }));
    Assert(testOn.Ok &&
           DataJson(testOn).Contains("\"connected\":true") &&
           DataJson(testOn).Contains("lastTestResult"),
        DataJson(testOn));
    Assert(connectors.List("claude").Single()
        .LastTestedAtUtc.Length > 0);

    // Paid connector connect ho to choose approval mangta hai.
    connectors.MarkConnected("elevenlabs", v067Channel);
    var paidVoice = ConnectorCatalog.ChooseForPurpose("voice",
        connectors.List(), v067Channel);
    Assert(paidVoice.Connected && paidVoice.NeedsApproval);

    // Disconnect sirf local; halat saaf, record rehta hai.
    var off = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.disconnect", new { platform = "claude" },
        origin: "local"), local: true);
    Assert(off.Ok, DataJson(off));
    Assert(!connectors.List("claude").Single().Connected);

    // Pipeline steps mein connector routing nazar aye (v0.6.8 tartib).
    var steps = VideoPipelineTemplate.Steps("Downloads", "niche", "");
    AssertEq(16, steps.Count);
    Assert(steps.Any(st => st.CommandType == "pipeline.stock" &&
                            st.Source == "pexels"));
    Assert(steps.Any(st => st.CommandType == "pipeline.music" &&
                            st.Source == "suno"));
    Assert(steps.Any(st => st.CommandType == "pipeline.thumbnail" &&
                            st.Source == "chatgpt"));
    Assert(steps.Any(st => st.CommandType == "pipeline.assembly" &&
                            st.Detail.Contains("animation/effect")));
});

Test("workflow v0.6.8: tartib, gates, destination, checkpoint resume", () =>
{
    var steps = VideoPipelineTemplate.Steps("Downloads", "tech shorts", "");
    // Tartib pin: title search -> analyze -> cloud OK -> script
    // analyze -> cloud script -> prompts -> clips/thumbnail ->
    // clips folder -> CapCut -> destination -> deliver.
    AssertEq(string.Join(",", VideoPipelineTemplate.WorkflowOrder),
        string.Join(",", steps.Select(st => st.CommandType)));
    AssertEq("pipeline.titleSearch", steps[1].CommandType);
    AssertEq("analyze-tools", steps[2].Source);
    AssertEq("claude", steps[3].Source);
    AssertEq(ApprovalGates.TitleOk, steps[3].ApprovalGate);
    AssertEq("analyze-tools", steps[4].Source);
    AssertEq("claude", steps[5].Source);
    AssertEq(ApprovalGates.ScriptOk, steps[5].ApprovalGate);
    AssertEq("claude", steps[6].Source); // har cheez ke prompts
    AssertEq("clips", steps[7].ConnectorPurpose);
    AssertEq(ApprovalGates.PaidApproval, steps[7].ApprovalGate);
    AssertEq("chatgpt", steps[8].Source); // thumbnail prompt ChatGPT ko
    AssertEq("agent", steps[12].Source); // clips folder agent save
    AssertEq("capcut", steps[13].Source);
    AssertEq(ApprovalGates.DestinationChoice, steps[14].ApprovalGate);
    Assert(!steps[14].GateApproved, "destination pehle se select nahi");
    // Har step ka connector maqsad hai.
    Assert(steps.All(st => st.ConnectorPurpose.Length > 0));

    // Destination pehle select ho to gate approved + source wahi.
    var pre = VideoPipelineTemplate.Steps("", "niche", "", "google-drive");
    Assert(pre[14].GateApproved && pre[14].Source == "google-drive");
    AssertEq("google-drive", pre[15].Source);
    var badDest = VideoPipelineTemplate.Steps("", "niche", "", "mars");
    Assert(!badDest[14].GateApproved, "ghalat destination qabool nahi");

    // Checkpoint: gates approval ke baghair complete nahi, resume wahin se.
    var dir = TempDir("workflow068");
    var mgr = new TaskCheckpointManager(
        new ProtectedJsonStore<TaskStoreDocument>(
            Path.Combine(dir, "tasks.bin")));
    var task = mgr.Create("Video", "workflow", "chat", "ws1", steps);
    void Done(int i, string? source = null, bool? gate = null,
        List<string>? checklist = null) =>
        mgr.Checkpoint(task.TaskId, i, "complete", null, null, null,
            null, source, null, null, checklist, "ok", gate);
    Done(0); Done(1); Done(2);
    // Title-ok gate: approval ke baghair rukega.
    var gateErr = "";
    try { Done(3); } catch (AgentException ex) { gateErr = ex.Code; }
    AssertEq(ErrorCodes.ApprovalRequired, gateErr);
    Assert(mgr.Get(task.TaskId)!.PendingApproval.Contains("Title OK"),
        mgr.Get(task.TaskId)!.PendingApproval);
    Done(3, gate: true);
    Done(4);
    // Script: checklist + script-ok dono lazmi.
    gateErr = "";
    try { Done(5, checklist: VideoPipelineTemplate.PolicyChecklistItems.ToList()); }
    catch (AgentException ex) { gateErr = ex.Code; }
    AssertEq(ErrorCodes.ApprovalRequired, gateErr);
    Done(5, gate: true,
        checklist: VideoPipelineTemplate.PolicyChecklistItems.ToList());
    Done(6);
    // Paid gate clips par.
    gateErr = "";
    try { Done(7); } catch (AgentException ex) { gateErr = ex.Code; }
    AssertEq(ErrorCodes.ApprovalRequired, gateErr);
    Done(7, gate: true);
    Done(8); Done(9);
    // Pause + resume: agla step music (10), done steps dobara nahi.
    mgr.Pause(task.TaskId, "test_pause");
    var resumed = mgr.MarkResumed(task.TaskId);
    AssertEq(10, resumed.CurrentStepIndex);
    AssertEq(StepStatuses.Done, resumed.Steps[9].Status);
    Done(10, gate: true); Done(11, gate: true);
    Done(12); Done(13);
    // Destination ghalat jagah qabool nahi, sahi jagah gate ke saath.
    gateErr = "";
    try { Done(14, source: "mars", gate: true); }
    catch (AgentException ex) { gateErr = ex.Code; }
    AssertEq(ErrorCodes.InvalidCommand, gateErr);
    Done(14, source: "youtube", gate: true);
    Done(15, source: "youtube");
    var final = mgr.Get(task.TaskId)!;
    Assert(final.Steps.All(st => st.Status == StepStatuses.Done));
    AssertEq("", final.PendingApproval);
});

// ---------- health monitor: 3 alerts, auto-shutdown, boot repair ----------

TestAsync("health: minor problem alert-only, never shutdown", async () =>
{
    var h = new HealthHarness(TempDir("health-minor"));
    h.Snapshot = new HealthSignalSnapshot(CpuTempC: 88, RamUsedPercent: 92,
        FirewallEnabled: false);
    await h.Monitor.CheckOnceAsync();
    AssertEq(1, h.Alerts.Count, "one warning alert");
    Assert(h.Alerts[0].RomanUrduText.Contains("PC band nahi hoga"),
        h.Alerts[0].RomanUrduText);
    h.AdvanceMinutes(10);
    await h.Monitor.TickAsync();
    await h.Monitor.CheckOnceAsync();
    AssertEq(0, h.Shutdowns);
    AssertEq(1, h.Alerts.Count, "cooldown: no alert spam");
});

TestAsync("health: critical -> exactly 3 alerts 5min apart -> countdown -> shutdown once", async () =>
{
    var h = new HealthHarness(TempDir("health-critical"));
    h.Snapshot = new HealthSignalSnapshot(CpuTempC: 105);
    await h.Monitor.CheckOnceAsync();
    AssertEq(1, h.Alerts.Count);
    Assert(h.Alerts[0].RomanUrduText.Contains("1/3"), h.Alerts[0].RomanUrduText);
    Assert(h.Alerts[0].RomanUrduText.Contains("Mein dekh raha hoon"));
    Assert(h.Alerts[0].RomanUrduText.Contains("Band mat karo"));
    Assert(h.Alerts[0].RomanUrduText.Contains("Abhi band karo"));
    h.AdvanceMinutes(4);
    await h.Monitor.TickAsync();
    AssertEq(1, h.Alerts.Count, "no early alert 2");
    h.AdvanceMinutes(1);
    await h.Monitor.TickAsync();
    AssertEq(2, h.Alerts.Count);
    Assert(h.Alerts[1].RomanUrduText.Contains("2/3"));
    h.AdvanceMinutes(5);
    await h.Monitor.TickAsync();
    AssertEq(3, h.Alerts.Count);
    Assert(h.Alerts[2].RomanUrduText.Contains("3/3"));
    AssertEq("countdown", h.Monitor.State);
    AssertEq(0, h.Shutdowns);
    h.AdvanceMinutes(1);
    await h.Monitor.TickAsync();
    AssertEq(0, h.Shutdowns, "countdown still running");
    h.AdvanceMinutes(1);
    await h.Monitor.TickAsync();
    AssertEq(1, h.Shutdowns, "shutdown exactly once");
    AssertEq(3, h.Alerts.Count, "exactly 3 alerts");
    AssertEq(3, h.Email.HealthAlerts.Count, "email per alert");
    AssertEq(1, h.EvidenceExports);
    Assert(h.Order.IndexOf("checkpoint") < h.Order.IndexOf("shutdown"),
        string.Join(",", h.Order));
    var doc = h.StateStore.Load();
    Assert(doc.LastShutdownReason.Contains("3 health alerts"), doc.LastShutdownReason);
});

TestAsync("health: response at alert 1/2/3 and during countdown cancels", async () =>
{
    foreach (var stage in new[] { 1, 2, 3, 4 })
    {
        var h = new HealthHarness(TempDir("health-cancel-" + stage));
        h.Snapshot = new HealthSignalSnapshot(CpuTempC: 105); // extreme
        await h.Monitor.CheckOnceAsync();
        if (stage >= 2) { h.AdvanceMinutes(5); await h.Monitor.TickAsync(); }
        if (stage >= 3) { h.AdvanceMinutes(5); await h.Monitor.TickAsync(); }
        if (stage == 4) { h.AdvanceMinutes(1); await h.Monitor.TickAsync(); }
        var result = await h.Monitor.RespondAsync("watching",
            CommandOrigin.Chat, verifiedSession: true);
        Assert(result.Cancelled, "stage " + stage);
        h.AdvanceMinutes(30);
        await h.Monitor.TickAsync();
        AssertEq(0, h.Shutdowns, "stage " + stage);
    }
    // Local app button also cancels; chat without verified session refused.
    var h2 = new HealthHarness(TempDir("health-cancel-local"));
    h2.Snapshot = new HealthSignalSnapshot(CpuTempC: 105);
    await h2.Monitor.CheckOnceAsync();
    var refused = false;
    try
    {
        await h2.Monitor.RespondAsync("dont_shutdown",
            CommandOrigin.Chat, verifiedSession: false);
    }
    catch (AgentException ex) { refused = ex.Code == ErrorCodes.LoginRequired; }
    Assert(refused, "unverified chat ack refused");
    var local = await h2.Monitor.RespondAsync("dont_shutdown",
        CommandOrigin.Local, verifiedSession: false, local: true);
    Assert(local.Cancelled);
});

TestAsync("health: serious BSOD/disk problems solve+alert, NEVER shutdown", async () =>
{
    // User rule 2026-12-24: shutdown only for very big danger; a problem
    // found must be solved instead. Repeated BSOD history (the live case
    // that shut the PC down) + disk SMART + RAM pressure: repair attempt
    // + alert + approval-pending report, PC stays on, work continues.
    var h = new HealthHarness(TempDir("health-serious-solve"));
    h.Snapshot = new HealthSignalSnapshot(BsodPatternCountRecent: 3,
        DiskSmartFailurePredicted: true, RamUsedPercent: 99,
        FirewallEnabled: false);
    await h.Monitor.CheckOnceAsync();
    AssertEq("normal", h.Monitor.State, "serious never enters shutdown flow");
    AssertEq(1, h.Alerts.Count, "one solve+alert");
    Assert(h.Alerts[0].RomanUrduText.Contains("PC band nahi hoga"),
        h.Alerts[0].RomanUrduText);
    Assert(h.Alerts[0].RomanUrduText.Contains("Solve ki koshish"),
        h.Alerts[0].RomanUrduText);
    Assert(h.Order.Contains("repair.restart_failed_services"),
        "safe repair attempted: " + string.Join(",", h.Order));
    Assert(h.Order.Contains("repair.reenable_defender_firewall"),
        string.Join(",", h.Order));
    Assert(!h.Order.Contains("repair.driver_install"),
        "driver install needs approval, must not auto-run");
    Assert(h.Alerts[0].RomanUrduText.Contains("approval"),
        "approval-pending step reported: " + h.Alerts[0].RomanUrduText);
    Assert(h.StateStore.Load().PendingRepairApprovals
        .Contains("driver_install"), "pending approval recorded");
    Assert(!h.Monitor.ResumeBlocked(out _), "work continues");
    h.AdvanceMinutes(20); // inside 30-min cooldown
    await h.Monitor.TickAsync();
    await h.Monitor.CheckOnceAsync();
    AssertEq(0, h.Shutdowns, "serious problem never shuts down");
    AssertEq(1, h.Alerts.Count, "cooldown: no alert/repair spam");

    // Stored old "serious" threshold must not re-enable shutdown.
    var h2 = new HealthHarness(TempDir("health-serious-old-threshold"));
    h2.Settings.HealthShutdownSeverityThreshold = "serious";
    h2.Settings.Normalize();
    AssertEq("critical", h2.Settings.HealthShutdownSeverityThreshold);
    h2.Snapshot = new HealthSignalSnapshot(BsodPatternCountRecent: 2);
    await h2.Monitor.CheckOnceAsync();
    h2.AdvanceMinutes(30);
    await h2.Monitor.TickAsync();
    AssertEq(0, h2.Shutdowns, "old serious threshold ignored");
    AssertEq("normal", h2.Monitor.State);
});

TestAsync("health: emergency malware isolates network + checkpoints first", async () =>
{
    var h = new HealthHarness(TempDir("health-emergency"));
    h.Tasks.Create("Kaam", "goal", "chat", "",
        new List<TaskStep> { new() { Title = "Step" } });
    h.Snapshot = new HealthSignalSnapshot(ActiveMalwareDetected: true);
    await h.Monitor.CheckOnceAsync();
    h.AdvanceMinutes(10);
    await h.Monitor.TickAsync();
    h.AdvanceMinutes(2);
    await h.Monitor.TickAsync();
    AssertEq(1, h.Shutdowns);
    AssertEq(1, h.Isolations);
    Assert(!h.Order.Contains("video_wait"), "emergency skips video wait");
    Assert(h.Order.IndexOf("isolate") < h.Order.IndexOf("checkpoint"),
        string.Join(",", h.Order));
    AssertEq(1, h.Tasks.Paused().Count, "task checkpointed/paused");
    AssertEq("Wi-Fi", h.StateStore.Load().IsolatedAdapters[0]);
});

TestAsync("health: disabled auto-shutdown + critical threshold are alert-only", async () =>
{
    var h = new HealthHarness(TempDir("health-disabled"));
    h.Settings.HealthAutoShutdownEnabled = false;
    h.Snapshot = new HealthSignalSnapshot(CpuTempC: 105);
    await h.Monitor.CheckOnceAsync();
    h.AdvanceMinutes(30);
    await h.Monitor.TickAsync();
    AssertEq(0, h.Shutdowns);
    AssertEq(1, h.Alerts.Count);

    var h2 = new HealthHarness(TempDir("health-threshold"));
    h2.Settings.HealthShutdownSeverityThreshold = "critical";
    h2.Snapshot = new HealthSignalSnapshot(CpuTempC: 96); // serious only
    await h2.Monitor.CheckOnceAsync();
    h2.AdvanceMinutes(30);
    await h2.Monitor.TickAsync();
    AssertEq(0, h2.Shutdowns, "serious overheat solve+alert, no shutdown");
});

TestAsync("health: settings remote refused, voice ack refused, voice status ok, ping summary", async () =>
{
    var h = new HealthHarness(TempDir("health-gates"));
    h.Snapshot = new HealthSignalSnapshot(CpuTempC: 105);
    var (dispatcher, os, _) = MakeDispatcher(health: h.Monitor, tasks: h.Tasks);
    os.HealthSnapshot = h.Snapshot;

    var remoteSettings = await dispatcher.DispatchAsync(
        CommandObj.Create("health.settings", new { enabled = false }));
    Assert(!remoteSettings.Ok &&
           remoteSettings.Error!.Code == ErrorCodes.LocalOnly,
        DataJson(remoteSettings));

    await h.Monitor.CheckOnceAsync();
    var voiceAck = await dispatcher.DispatchAsync(CommandObj.Create(
        "health.alertAck", new { response = "dont_shutdown" }, origin: "voice"));
    Assert(!voiceAck.Ok && voiceAck.Error!.Code == ErrorCodes.VoiceRefused,
        DataJson(voiceAck));

    var voiceStatus = await dispatcher.DispatchAsync(
        CommandObj.Create("health.status", origin: "voice"));
    Assert(voiceStatus.Ok, DataJson(voiceStatus));
    Assert(DataJson(voiceStatus).Contains("alerting"), DataJson(voiceStatus));

    var ping = await dispatcher.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(DataJson(ping).Contains("\"health\""), DataJson(ping));
    Assert(DataJson(ping).Contains("1/3"), DataJson(ping));

    var chatAck = await dispatcher.DispatchAsync(CommandObj.Create(
        "health.alertAck", new { response = "watching" }));
    Assert(chatAck.Ok && DataJson(chatAck).Contains("\"cancelled\":true"),
        DataJson(chatAck));
});

TestAsync("boot: shutdown -> boot health ok -> fresh login -> exact-step resume, no repeat", async () =>
{
    var dir = TempDir("health-boot-resume");
    var h = new HealthHarness(dir);
    var task = h.Tasks.Create("CapCut video", "video edit", "chat", "",
        new List<TaskStep>
        {
            new() { Title = "Clips" },
            new() { Title = "Voice sync" },
            new() { Title = "Export" },
        });
    h.Tasks.Checkpoint(task.TaskId, 0, "complete", null, null, null, null, null, null, null, null, null);
    h.Tasks.Checkpoint(task.TaskId, 1, "begin", null, null, null, null, null, null, null, null, null);
    h.Snapshot = new HealthSignalSnapshot(CpuTempC: 105); // extreme danger
    await h.Monitor.CheckOnceAsync();
    h.AdvanceMinutes(12);
    await h.Monitor.TickAsync();
    h.AdvanceMinutes(2);
    await h.Monitor.TickAsync();
    AssertEq(1, h.Shutdowns);
    AssertEq(TaskStatuses.Paused, h.Tasks.Get(task.TaskId)!.Status);

    // PC on again: new monitor, cooling fixed (health ok).
    var boot = new HealthHarness(dir);
    boot.Tasks = h.Tasks;
    boot.Snapshot = new HealthSignalSnapshot();
    var bootPayload = JsonSerializer.Serialize(
        await boot.Monitor.BootCheckAsync(), JsonUtil.Options);
    Assert(bootPayload.Contains("\"bootHealthSafe\":true"), bootPayload);
    Assert(bootPayload.Contains("3 health alerts"), bootPayload);
    Assert(!boot.Monitor.ResumeBlocked(out _));

    var (dispatcher, _, _) = MakeDispatcher(health: boot.Monitor, tasks: h.Tasks);
    var resumed = await dispatcher.DispatchAsync(
        CommandObj.Create("task.resume", new { taskId = task.TaskId }));
    Assert(resumed.Ok, DataJson(resumed));
    Assert(DataJson(resumed).Contains("\"resumeFromStepIndex\":1"),
        DataJson(resumed));
    Assert(DataJson(resumed).Contains("\"completedStepIndexes\":[0]"),
        DataJson(resumed));
});

TestAsync("boot: repair success -> verify -> resume allowed", async () =>
{
    var dir = TempDir("health-boot-repair");
    var h = new HealthHarness(dir);
    var task = h.Tasks.Create("Kaam", "goal", "chat", "",
        new List<TaskStep> { new() { Title = "Step 1" } });
    h.Tasks.PauseActive("health_auto_shutdown");
    // Protection off during attack signs = critical at boot.
    h.Snapshot = new HealthSignalSnapshot(FirewallEnabled: false,
        DefenderEnabled: false, UnauthorizedLoginAttemptsRecent: 12);
    h.RepairHandler = code =>
    {
        if (code == "reenable_defender_firewall")
            h.Snapshot = new HealthSignalSnapshot(
                FirewallEnabled: true, DefenderEnabled: true,
                DefenderRealTimeProtection: true);
        return new HealthRepairActionResult(true, "fake repair ok");
    };
    var payload = JsonSerializer.Serialize(
        await h.Monitor.BootCheckAsync(), JsonUtil.Options);
    Assert(payload.Contains("\"bootHealthSafe\":true"), payload);
    Assert(!h.Monitor.ResumeBlocked(out _), "repair solved, resume open");
    Assert(h.Order.Contains("repair.reenable_defender_firewall"),
        string.Join(",", h.Order));
    Assert(h.Order.Contains("repair.defender_scan_quarantine"),
        string.Join(",", h.Order));
    Assert(h.StateStore.Load().RepairLog.Count > 0);
});

TestAsync("boot: hardware fault alerts exact cause, work continues (not extreme)", async () =>
{
    var dir = TempDir("health-boot-hardware");
    var h = new HealthHarness(dir);
    var task = h.Tasks.Create("Kaam", "goal", "chat", "",
        new List<TaskStep> { new() { Title = "Step 1" } });
    h.Tasks.PauseActive("health_auto_shutdown");
    h.Snapshot = new HealthSignalSnapshot(DiskSmartFailurePredicted: true);
    var payload = JsonSerializer.Serialize(
        await h.Monitor.BootCheckAsync(), JsonUtil.Options);
    Assert(payload.Contains("backup"), payload);
    Assert(payload.Contains("hardware"), payload);
    AssertEq(0, h.Shutdowns, "disk SMART never shuts down");
    Assert(!h.Monitor.ResumeBlocked(out _),
        "serious/hardware problem: solve+alert, work continues");
    var (dispatcher, _, _) = MakeDispatcher(health: h.Monitor, tasks: h.Tasks);
    var resumed = await dispatcher.DispatchAsync(
        CommandObj.Create("task.resume", new { taskId = task.TaskId }));
    Assert(resumed.Ok, DataJson(resumed));
});

TestAsync("boot: destructive repair blocked without approval, then approved succeeds", async () =>
{
    var dir = TempDir("health-boot-approval");
    var h = new HealthHarness(dir);
    h.Snapshot = new HealthSignalSnapshot(DiskFreePercent: 1.0);
    // Temp-only repair does not free enough; user-files step pending.
    var payload = JsonSerializer.Serialize(
        await h.Monitor.BootCheckAsync(), JsonUtil.Options);
    Assert(!h.Monitor.ResumeBlocked(out _),
        "serious disk-full: solve+alert, work continues");
    Assert(!h.Order.Contains("repair.free_disk_user_files"),
        "destructive step must not run without approval");

    var refused = false;
    try
    {
        await h.Monitor.ApprovePendingRepairsAsync(CommandOrigin.Chat,
            freshSession: false, approved: true);
    }
    catch (AgentException ex) { refused = ex.Code == ErrorCodes.LoginFreshRequired; }
    Assert(refused, "fresh login required");
    refused = false;
    try
    {
        await h.Monitor.ApprovePendingRepairsAsync(CommandOrigin.Chat,
            freshSession: true, approved: false);
    }
    catch (AgentException ex) { refused = ex.Code == ErrorCodes.ApprovalRequired; }
    Assert(refused, "approval required");
    refused = false;
    try
    {
        await h.Monitor.ApprovePendingRepairsAsync(CommandOrigin.Voice,
            freshSession: true, approved: true);
    }
    catch (AgentException ex) { refused = ex.Code == ErrorCodes.VoiceRefused; }
    Assert(refused, "voice refused");

    h.RepairHandler = code =>
    {
        if (code == "free_disk_user_files")
            h.Snapshot = new HealthSignalSnapshot(DiskFreePercent: 25);
        return new HealthRepairActionResult(true, "fake repair ok");
    };
    var result = await h.Monitor.ApprovePendingRepairsAsync(
        CommandOrigin.Chat, freshSession: true, approved: true);
    Assert(result.Accepted, result.Message);
    Assert(!h.Monitor.ResumeBlocked(out _), "verified ok, resume open");
});

TestAsync("boot: repair failure reported honestly, work stays paused", async () =>
{
    var dir = TempDir("health-boot-repair-fail");
    var h = new HealthHarness(dir);
    h.Snapshot = new HealthSignalSnapshot(FirewallEnabled: false,
        ActiveIntrusionDetected: true);
    h.RepairHandler = _ => new HealthRepairActionResult(false, "admin chahiye");
    var payload = JsonSerializer.Serialize(
        await h.Monitor.BootCheckAsync(), JsonUtil.Options);
    Assert(payload.Contains("\"bootHealthSafe\":false"), payload);
    Assert(payload.Contains("solve nahi"), payload);
    Assert(h.Monitor.ResumeBlocked(out _));
    Assert(!payload.Contains("\"bootHealthSafe\":true"), payload);
});

TestAsync("boot: completed task shows queued completion report", async () =>
{
    var dir = TempDir("health-boot-report");
    var h = new HealthHarness(dir);
    var task = h.Tasks.Create("Video", "video edit", "chat", "",
        new List<TaskStep> { new() { Title = "Export" } });
    h.Tasks.Complete(task.TaskId, "Video mukammal export ho gaya",
        queueReport: true);
    h.Snapshot = new HealthSignalSnapshot();
    await h.Monitor.BootCheckAsync();
    var (dispatcher, _, _) = MakeDispatcher(health: h.Monitor, tasks: h.Tasks);
    var ping = await dispatcher.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(DataJson(ping).Contains("Video mukammal export ho gaya"),
        DataJson(ping));
    Assert(!h.Monitor.ResumeBlocked(out _));
});



// ---------- Muse-like shell ----------
Test("shell: chat isolation, rename, archive, main chat", () =>
{
    var dir = TempDir("shell-chats");
    var shell = new ShellManager(
        new ProtectedJsonStore<ShellStoreDocument>(Path.Combine(dir, "shell.json")),
        dir);
    var a = shell.CreateChat("Video kaam");
    var b = shell.CreateChat("PC theek karo");
    shell.PostChatMessage(a.ChatId, "user", "video wala secret plan");
    shell.PostChatMessage(b.ChatId, "user", "pc slow hai");
    Assert(shell.ChatHistory(a.ChatId)[0].Text.Contains("video"));
    Assert(!shell.ChatHistory(b.ChatId)
        .Any(m => m.Text.Contains("video")), "chats must not mix");
    Assert(shell.ListChats().Any(c => c.IsMain && c.Name == "Main Chat"));
    shell.RenameChat(a.ChatId, "YouTube Videos");
    AssertEq("YouTube Videos",
        shell.ListChats().First(c => c.ChatId == a.ChatId).Name);
    shell.ArchiveChat(b.ChatId);
    Assert(!shell.ListChats().Any(c => c.ChatId == b.ChatId));
    Assert(shell.ListChats(includeArchived: true)
        .Any(c => c.ChatId == b.ChatId));
});

TestAsync("shell: memory redaction + local-only edit", async () =>
{
    var dir = TempDir("shell-memory");
    var shell = new ShellManager(
        new ProtectedJsonStore<ShellStoreDocument>(Path.Combine(dir, "shell.json")),
        dir);
    Assert(shell.ListMemory().Any(m => m.Key == "language"));
    shell.SetMemoryLocal("pasandeeda_waqt", "subah 5 baje");
    var refused = false;
    try { shell.SetMemoryLocal("mera_password", "abc123"); }
    catch (AgentException) { refused = true; }
    Assert(refused, "secret memory key refused");
    shell.SetMemoryLocal("note", "otp code is 123456 kabhi mat likho");
    Assert(!shell.ListMemory().First(m => m.Key == "note").Value
        .Contains("123456"), "OTP redacted from memory");
    var (dispatcher, _, _) = MakeDispatcher(shell: shell);
    var remote = await dispatcher.DispatchAsync(CommandObj.Create(
        "shell.memorySet", new { key = "x", value = "y" }));
    Assert(!remote.Ok && remote.Error!.Code == ErrorCodes.LocalOnly,
        DataJson(remote));
});

Test("shell: goals progress counts + blocked-on", () =>
{
    var dir = TempDir("shell-goals");
    var shell = new ShellManager(
        new ProtectedJsonStore<ShellStoreDocument>(Path.Combine(dir, "shell.json")),
        dir);
    var goal = shell.CreateGoal("Videos", 2000, "Batch 1");
    shell.UpdateGoal(goal.GoalId, completedCount: 33,
        blockedOn: "Aamir ki approval", nextStep: "Batch 2");
    var listed = shell.ListGoals()[0];
    AssertEq(33L, listed.CompletedCount);
    AssertEq(2000L, listed.TotalCount);
    AssertEq("Aamir ki approval", listed.BlockedOn);
});

Test("shell: schedule due, missed catch-up once, cancel, stale once skipped", () =>
{
    var dir = TempDir("shell-schedules");
    var now = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero); // 05:00 PKT
    var shell = new ShellManager(
        new ProtectedJsonStore<ShellStoreDocument>(Path.Combine(dir, "shell.json")),
        dir, clock: () => now);
    var daily = shell.CreateSchedule("Subah report", "daily", "06:00", 1, 60,
        "", approvedScope: true, sensitive: false);
    AssertEq(0, shell.TickSchedules(now).Count, "not due yet");
    // Missed by 3 days: fires once, advances to future.
    var due = shell.TickSchedules(now.AddDays(3));
    AssertEq(1, due.Count);
    AssertEq(0, shell.TickSchedules(now.AddDays(3)).Count,
        "catch-up fires once, no burst");
    var once = shell.CreateSchedule("Ek dafa", "once", "07:00", 1, 60,
        "", approvedScope: true, sensitive: false);
    shell.CancelSchedule(once.ScheduleId);
    Assert(!shell.ListSchedules().Any(s => s.ScheduleId == once.ScheduleId));
    var stale = shell.CreateSchedule("Purana", "once", "08:00", 1, 60,
        "", approvedScope: true, sensitive: false);
    AssertEq(0, shell.TickSchedules(now.AddDays(2))
        .Count(s => s.ScheduleId == stale.ScheduleId),
        "stale one-time skipped");
});

Test("shell: proactive quiet hours, slots, no-spam, STOP", () =>
{
    var dir = TempDir("shell-proactive");
    var shell = new ShellManager(
        new ProtectedJsonStore<ShellStoreDocument>(Path.Combine(dir, "shell.json")),
        dir);
    // 03:00 PKT = quiet hours.
    var quiet = new DateTimeOffset(2026, 12, 23, 22, 0, 0, TimeSpan.Zero);
    Assert(!shell.ShouldSendProactive("summary-a", stopped: false, quiet));
    // 08:00 PKT morning slot.
    var morning = new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero);
    Assert(shell.ShouldSendProactive("summary-a", stopped: false, morning));
    Assert(!shell.ShouldSendProactive("summary-a", stopped: false, morning),
        "same slot/summary = no spam");
    var afternoon = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    Assert(!shell.ShouldSendProactive("summary-a", stopped: false, afternoon),
        "unchanged summary = no spam");
    Assert(shell.ShouldSendProactive("summary-b", stopped: false, afternoon));
    var evening = new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);
    Assert(!shell.ShouldSendProactive("summary-c", stopped: true, evening),
        "STOP respected");
    shell.ConfigureProactiveLocal(false, "23:00", "07:00");
    Assert(!shell.ShouldSendProactive("summary-d", stopped: false, evening),
        "user off respected");
});

Test("shell: approval expiry, deny, sensitive needs fresh login", () =>
{
    var dir = TempDir("shell-approvals");
    var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
    var shell = new ShellManager(
        new ProtectedJsonStore<ShellStoreDocument>(Path.Combine(dir, "shell.json")),
        dir, clock: () => now);
    var a = shell.CreateApproval("file.delete", "purani file delete",
        sensitive: true, expiresMinutes: 30);
    var refused = false;
    try { shell.DecideApproval(a.ApprovalId, true, freshSession: false, local: false); }
    catch (AgentException ex) { refused = ex.Code == ErrorCodes.LoginFreshRequired; }
    Assert(refused);
    var denied = shell.DecideApproval(a.ApprovalId, false,
        freshSession: false, local: false);
    AssertEq("denied", denied.Status);
    var b = shell.CreateApproval("power.shutdown", "PC band",
        sensitive: true, expiresMinutes: 10);
    now = now.AddMinutes(11);
    AssertEq(0, shell.ListApprovals().Count, "expired swept");
    AssertEq("expired",
        shell.ListApprovals(pendingOnly: false)
            .First(x => x.ApprovalId == b.ApprovalId).Status);
});

TestAsync("shell: voice restrictions (approval/sensitive schedule), progress payload", async () =>
{
    var dir = TempDir("shell-voice");
    var shell = new ShellManager(
        new ProtectedJsonStore<ShellStoreDocument>(Path.Combine(dir, "shell.json")),
        dir);
    var (dispatcher, _, _) = MakeDispatcher(shell: shell);
    var voiceApprove = await dispatcher.DispatchAsync(CommandObj.Create(
        "shell.approvalApprove", new { approvalId = "x" }, origin: "voice"));
    Assert(!voiceApprove.Ok &&
           voiceApprove.Error!.Code == ErrorCodes.VoiceRefused,
        DataJson(voiceApprove));
    var voiceSchedule = await dispatcher.DispatchAsync(CommandObj.Create(
        "shell.scheduleCreate",
        new { title = "scan", kind = "daily", timePkt = "06:00",
              sensitive = true, approvedScope = true },
        origin: "voice"));
    Assert(!voiceSchedule.Ok &&
           voiceSchedule.Error!.Code == ErrorCodes.VoiceRefused,
        DataJson(voiceSchedule));
    var normalSchedule = await dispatcher.DispatchAsync(CommandObj.Create(
        "shell.scheduleCreate",
        new { title = "subah report", kind = "daily", timePkt = "06:00" },
        origin: "voice"));
    Assert(normalSchedule.Ok, DataJson(normalSchedule));
    var progress = await dispatcher.DispatchAsync(
        CommandObj.Create("shell.progress"));
    Assert(progress.Ok && DataJson(progress).Contains("queuedReports"),
        DataJson(progress));
});


// ---------- zero-cost ----------
TestAsync("zero-cost: paid connector blocked without approval, free fallback first", async () =>
{
    var dir = TempDir("zero-cost");
    var connectors = MakeConnectors(dir);
    connectors.CreateChannel("ZC Channel");
    var workspaces = MakeWorkspaces(dir);
    var (dispatcher, _, _) = MakeDispatcher(
        connectors: connectors, workspaces: workspaces);
    var ws = await dispatcher.DispatchAsync(
        CommandObj.Create("workspace.create", new { name = "ZC" }));
    var wsId = DataString(ws, "workspaceId")!;
    var paid = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.register",
        new { label = "ElevenLabs", platform = "elevenlabs",
              accountLabel = "a@b.com", loginRoute = "browser-profile",
              allowedTasks = new[] { "voice" }, workspaceId = wsId }));
    Assert(paid.Ok, DataJson(paid));
    Assert(DataJson(paid).Contains("\"costTier\":\"credits\""), DataJson(paid));
    var paidId = DataString(paid, "connectorId")!;
    var blocked = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.use",
        new { connectorId = paidId, workspaceId = wsId, taskKind = "voice",
              estimatedCredits = 10.0 }));
    Assert(!blocked.Ok &&
           blocked.Error!.Code == ErrorCodes.ApprovalRequired,
        DataJson(blocked));
    Assert(blocked.Error!.Message.Contains("local TTS"),
        blocked.Error.Message);
    // Free/local connector selected by default when none named.
    var free = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.register",
        new { label = "Windows TTS", platform = "website",
              accountLabel = "local", loginRoute = "desktop-app",
              allowedTasks = new[] { "voice" }, workspaceId = wsId,
              costTier = "local" }));
    Assert(free.Ok, DataJson(free));
    var used = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.use",
        new { workspaceId = wsId, taskKind = "voice",
              estimatedCredits = 0.0 }));
    Assert(used.Ok, DataJson(used));
    Assert(DataJson(used).Contains("Kharcha: 0"), DataJson(used));
    var ping = await dispatcher.DispatchAsync(CommandObj.Create("status.ping"));
    Assert(DataJson(ping).Contains("Kharcha: 0"), DataJson(ping));
});

Test("zero-cost: no purchase path, purchase text refused", () =>
{
    Assert(ZeroCostPolicy.PurchaseRefusal(
        "ElevenLabs ka pro plan buy kar do") is not null);
    Assert(ZeroCostPolicy.PurchaseRefusal(
        "auto-upgrade kar do") is not null);
    Assert(ZeroCostPolicy.PurchaseRefusal(
        "CapCut mein video banao") is null);
    Assert(!CommandTypes.All.Any(t =>
        t.Contains("buy") || t.Contains("purchase") ||
        t.Contains("subscribe") || t.Contains("upgrade")),
        "no purchase command type exists");
});

// ---------- v0.1.1 speed/stability: app resolver + screenshot defaults ----------

Test("app resolver: CapCut/Chrome known paths, registry, shortcut, unknown", () =>
{
    var env = new Dictionary<string, string>
    {
        ["LOCALAPPDATA"] = @"C:\Users\SR\AppData\Local",
        ["APPDATA"] = @"C:\Users\SR\AppData\Roaming",
        ["PROGRAMFILES"] = @"C:\Program Files",
        ["PROGRAMFILESX86"] = @"C:\Program Files (x86)",
        ["SYSTEMROOT"] = @"C:\Windows",
        ["USERPROFILE"] = @"C:\Users\SR",
    };
    var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        @"C:\Users\SR\AppData\Local\CapCut\Apps\CapCut.exe",
        @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        @"C:\Windows\System32\notepad.exe",
        @"D:\Tools\Zoom.exe",
    };
    AssertEq(@"C:\Users\SR\AppData\Local\CapCut\Apps\CapCut.exe",
        AppResolver.Resolve("CapCut", env, existing.Contains));
    AssertEq(@"C:\Program Files\Google\Chrome\Application\chrome.exe",
        AppResolver.Resolve("chrome", env, existing.Contains));
    AssertEq(@"C:\Windows\System32\notepad.exe",
        AppResolver.Resolve("Notepad", env, existing.Contains));
    // Registry App Paths fallback when known locations miss.
    AssertEq(@"D:\Tools\Zoom.exe", AppResolver.Resolve("Zoom", env,
        existing.Contains, exe => exe == "Zoom.exe" ? @"D:\Tools\Zoom.exe" : null));
    // Start Menu shortcut fallback (exact, then partial).
    AssertEq(@"C:\Menu\My Editor.lnk", AppResolver.Resolve("My Editor", env,
        _ => false, null, new[] { @"C:\Menu\Other.lnk", @"C:\Menu\My Editor.lnk" }));
    AssertEq(@"C:\Menu\CapCut Video Editor.lnk", AppResolver.Resolve("CapCut", env,
        _ => false, null, new[] { @"C:\Menu\CapCut Video Editor.lnk" }));
    // Explicit path/URL passes through; unknown name resolves to null.
    AssertEq(@"E:\Apps\thing.exe",
        AppResolver.Resolve(@"E:\Apps\thing.exe", env, _ => false));
    AssertEq("https://example.com",
        AppResolver.Resolve("https://example.com", env, _ => false));
    Assert(AppResolver.Resolve("NoSuchAppXYZ", env, _ => false) is null);
    AssertEq("capcut", AppResolver.Normalize(" CapCut.exe "));
});

TestAsync("screenshot: default scaled JPEG, full/png opt-in, bad format refused", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var def = await dispatcher.DispatchAsync(CommandObj.Create("screen.screenshot"));
    Assert(def.Ok, JsonSerializer.Serialize(def, JsonUtil.Options));
    AssertEq(1280, os.LastScreenshotMaxWidth ?? -1);
    AssertEq("jpeg", os.LastScreenshotOptions!.NormalizedFormat);
    AssertEq(70, os.LastScreenshotOptions.NormalizedQuality);

    var full = await dispatcher.DispatchAsync(CommandObj.Create("screen.screenshot",
        new { full = true, format = "png" }));
    Assert(full.Ok);
    Assert(os.LastScreenshotMaxWidth is null, "full must not downscale");
    AssertEq("png", os.LastScreenshotOptions!.NormalizedFormat);

    var custom = await dispatcher.DispatchAsync(CommandObj.Create("screen.screenshot",
        new { maxWidth = 800, quality = 50 }));
    Assert(custom.Ok);
    AssertEq(800, os.LastScreenshotMaxWidth ?? -1);
    AssertEq(50, os.LastScreenshotOptions!.NormalizedQuality);

    var bad = await dispatcher.DispatchAsync(CommandObj.Create("screen.screenshot",
        new { format = "gif" }));
    Assert(!bad.Ok, "gif format must be refused");
});

TestAsync("app.open: launched path reported", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var result = await dispatcher.DispatchAsync(
        CommandObj.Create("app.open", new { target = "CapCut" }));
    Assert(result.Ok, JsonSerializer.Serialize(result, JsonUtil.Options));
    AssertEq("CapCut", os.LastAppTarget);
    Assert(JsonSerializer.Serialize(result.Data, JsonUtil.Options)
        .Contains("launched"));
});



// ---------- v0.2.0 design: sidebar sections + no-cutoff layout ----------

Test("ui: all sidebar sections present in order", () =>
{
    var ids = UiLayout.Sections.Select(s => s.Id).ToArray();
    AssertEq("home,pairing,otp,health,khyal,ijazat,connectors,security,kaam,chats,settings,log",
        string.Join(",", ids));
    Assert(UiLayout.Sections.All(s => s.Label.Length > 0));
});

Test("ui: content fits without cutoff at 100/125/150% scaling", () =>
{
    foreach (var scale in new[] { 1.0, 1.25, 1.5 })
    {
        // Default and minimum window widths, scaled like Windows DPI.
        Assert(UiLayout.FitsWithoutCutoff(
            (int)(UiLayout.DefaultWindowWidth * scale), scale),
            $"default width at {scale}");
        Assert(UiLayout.FitsWithoutCutoff(
            (int)(UiLayout.MinWindowWidth * scale), scale),
            $"min width at {scale}");
        Assert(UiLayout.ContentWidth(
            (int)(UiLayout.DefaultWindowWidth * scale), scale) > 600);
    }
    // Sidebar never eats the whole window.
    Assert(UiLayout.CompactSidebarWidth < UiLayout.MinWindowWidth / 3);
    Assert(UiLayout.StopButtonHeight is >= 46 and <= 52,
        "STOP saaf magar normal size");
    Assert(UiLayout.PrimaryButtonHeight is >= 40 and <= 44,
        "primary button normal size");
});

Test("ui: palette contrast (light sidebar, light content, readable ink)", () =>
{
    // v0.6.9 Muse-jaisa: sidebar bhi halka cream, ink us par saaf.
    Assert(UiLayout.Luminance(UiLayout.SidebarTop) > 0.8, "sidebar light");
    Assert(UiLayout.Luminance(UiLayout.SidebarBottom) > 0.75, "sidebar bottom light");
    Assert(UiLayout.Luminance(UiLayout.ContentBg) > 0.8, "content light");
    Assert(UiLayout.Luminance(UiLayout.CardBg) > 0.95, "cards white");
    Assert(UiLayout.Luminance(UiLayout.Ink) < 0.25, "ink dark on light");
    Assert(UiLayout.Luminance(UiLayout.Danger) < 0.55, "STOP red readable");
});


Test("ui: professional polish constants (nav 44, radius, type scale)", () =>
{
    AssertEq(40, UiLayout.NavItemHeight);
    AssertEq(14, UiLayout.ButtonRadius);
    Assert(UiLayout.PageTitlePt >= 20 && UiLayout.PageTitlePt <= 22);
    Assert(UiLayout.CardTitlePt >= 13 && UiLayout.CardTitlePt <= 14);
    AssertEq(18, UiLayout.CardPadding);
    AssertEq(8, UiLayout.SpacingUnit);
});

Test("design v0.6.9: Muse-jaisa halka design pin", () =>
{
    // Halki cream satah, halka sidebar, gol konay, garam ink,
    // terracotta accent — previews docs/mockups/design-v069/.
    AssertEq("#EEF2FF", UiLayout.ContentBg);
    AssertEq("#E0E7FF", UiLayout.SidebarTop);
    AssertEq("#FFFFFF", UiLayout.CardBg);
    AssertEq("#16213A", UiLayout.Ink);
    AssertEq("#4F46E5", UiLayout.Primary);
    AssertEq(18, UiLayout.CardRadius);
    AssertEq(18, UiLayout.BubbleRadius);
    Assert(UiLayout.Luminance(UiLayout.SoftSurface) > 0.8,
        "user bubble/selected nav halki satah");
    Assert(UiLayout.Luminance(UiLayout.AccentBg) > 0.8,
        "icon tile halki satah");
    // Hero rang-daar gradient nahi: soft tints hi hain.
    foreach (var hero in UiLayout.PageHeroes)
    {
        Assert(UiLayout.Luminance(hero.From) < 0.75, hero.Id + " hero rang-daar, safed text saaf");
        Assert(UiLayout.Luminance(hero.To) < 0.75, hero.Id + " hero rang-daar 2");
    }
    // 150% scaling par bhi content usable, kuch kata nahi.
    Assert(UiLayout.FitsWithoutCutoff(1920, 1.5), "1920 150% fits");
    Assert(UiLayout.ResponsiveFor(1920, 1.5).Mode ==
        UiLayout.SidebarMode.Full, "1920 150% full sidebar");
});

Test("design v0.7.0: same-to-same Muse shell pin", () =>
{
    // Bayein halki sidebar: logo+naam, New chat, nav list, neeche
    // profile row; darmiyan halka header + gol composer.
    AssertEq(64, UiLayout.BrandHeight);
    AssertEq(40, UiLayout.NewChatHeight);
    AssertEq(48, UiLayout.ProfileRowHeight);
    AssertEq(64, UiLayout.HeaderHeight);
    AssertEq(24, UiLayout.ComposerRadius);
    Assert(UiLayout.ComposerHeight >= 76, "gol composer bara");
    Assert(UiLayout.ChatColumnMaxWidth is >= 720 and <= 900);
    // 1920x1080 150% par 12 nav + New chat + profile sab fit,
    // kuch kata nahi; 100% par bhi.
    Assert(UiLayout.SidebarFit(1080, 1.5, 12).AllFit,
        "1080p 150% sidebar fit");
    Assert(UiLayout.SidebarFit(1080, 1.0, 12).AllFit,
        "1080p 100% sidebar fit");
    Assert(UiLayout.SidebarFit(1080, 1.75, 12).AllFit,
        "1080p 175% sidebar fit");
    Assert(UiLayout.FitsWithoutCutoff(1920, 1.5));
});

Test("design v0.8.0: same-to-same Muse har button/feature/chat/setting", () =>
{
    // Sidebar: search + chats list; chat: copy/edit action;
    // settings: Muse-jaisi rows. Constants pin.
    AssertEq(40, UiLayout.SidebarSearchHeight);
    AssertEq(36, UiLayout.SidebarChatRowHeight);
    AssertEq(32, UiLayout.MessageActionHeight);
    AssertEq(56, UiLayout.SettingsRowHeight);
    // 1080p har scaling par search+nav+profile fit, kata nahi.
    foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75 })
    {
        var fit = UiLayout.SidebarFit(1080, scale, 12);
        Assert(fit.AllFit, $"v0.8.0 sidebar fit @{scale}");
        Assert(fit.NavItemHeight >= 30, $"nav parhna @{scale}");
    }
    var fit150 = UiLayout.SidebarFit(1080, 1.5, 12);
    Assert(fit150.SearchHeight > 0, "150% par search dikhe");
    Assert(fit150.NewChatHostHeight > 0, "new chat host");
    // Tang height par search chhup jata hai, nav phir bhi fit.
    AssertEq(0, UiLayout.SidebarFit(860, 1.5, 11).SearchHeight);
    Assert(UiLayout.SidebarFit(860, 1.5, 11).AllFit);
    // Source pin: sidebar search/chats, message copy/edit,
    // settings rows aur page-link button asal code mein hain.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var root = dir!.FullName;
    var main = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "MainForm.cs"));
    foreach (var needle in new[]
             {
                 "Chats search karo", "RefreshSidebarChats",
                 "OpenSidebarChat", "RenameChatDialog",
                 "Copy ho gaya", "SettingRow(\"Relay URL\"",
                 "Pairing Kholo", "Update Check Karo",
                 "Chat Ka Naam Badlo", "Chat Archive Karo",
             })
        Assert(main.Contains(needle), "v0.8.0 code: " + needle);
    var theme = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "Theme.cs"));
    Assert(theme.Contains("class SidebarChatRow"),
        "sidebar chat row control");
});

Test("design v0.8.1: screenshot kata text fix pin", () =>
{
    // User screenshot: 1920x1080 150% maximized, client ~1040px.
    // Activity Log aadha kata tha — ab 12 nav bina scroll fit,
    // search + profile bhi dikhte hain.
    foreach (var heightPx in new[] { 1016, 1040, 1080 })
    {
        var fit = UiLayout.SidebarFit(heightPx, 1.5, 12);
        Assert(fit.AllFit, $"v0.8.1 sidebar fit {heightPx}px 150%");
        Assert(fit.SearchHeight > 0, "search dikhe");
        Assert(fit.ProfileHeight > 0, "profile dikhe");
        Assert(fit.NavItemHeight * 1.5 >=
            UiLayout.MinTextHeightPx(10.5, 1.5), "nav text fit");
        // Poora hisaab budget ke andar (padding/margin samet).
        var total = fit.BrandHeight + fit.NewChatHostHeight +
            fit.SearchHeight + fit.NavTopPadding +
            12 * (fit.NavItemHeight + 2) + fit.BottomHeight;
        Assert(total <= heightPx / 1.5 + 0.5,
            $"sidebar total {total} <= {heightPx / 1.5}");
    }
    // Hero/tile/button height 150% par text se bari.
    Assert(UiLayout.PageHeroHeight * 1.5 >=
        10 * 1.5 + UiLayout.MinTextHeightPx(16, 1.5) +
        UiLayout.MinTextHeightPx(10, 1.5), "hero subtitle fit");
    Assert(UiLayout.StatusTileHeight * 1.5 >=
        10 * 1.5 + UiLayout.MinTextHeightPx(8.5, 1.5) +
        UiLayout.MinTextHeightPx(13, 1.5), "tile value fit");
    // Floating orb chhota + page neeche safe jagah.
    AssertEq(56, FloatingAssistant.BubbleSize);
    Assert(UiLayout.ContentBottomSafePadding >=
        FloatingAssistant.BubbleSize + FloatingAssistant.EdgeMargin,
        "orb content na dhake");
    // Source pin: detached page DPI fix + Fill height scale.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var root = dir!.FullName;
    var theme = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "Theme.cs"));
    Assert(theme.Contains("AppScale"), "detached DPI fix");
    var main = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "MainForm.cs"));
    Assert(main.Contains("ContentBottomSafePadding"),
        "orb safe padding");
    Assert(main.Contains("Theme.AppScale = scale"),
        "app scale set");
});

Test("design v0.9.0: Muse web layout same-to-same pin", () =>
{
    // Patli icon rail Muse wali tartib mein, har icon asal
    // page/action se jura hai.
    AssertEq(72, UiLayout.RailWidth);
    AssertEq(64, UiLayout.RailButtonSize);
    AssertEq(312, UiLayout.RightPanelWidth);
    var railIds = UiLayout.RailItems.Select(r => r.Id).ToArray();
    AssertEq("chat,search,spaces,ideas,tasks,connectors,goals," +
        "library,add,download,menu", string.Join(",", railIds));
    foreach (var item in UiLayout.RailItems)
        Assert(item.Label.Length > 0, item.Id + " label");
    // Settings modal list Muse web walay naam/tartib mein.
    var menuIds = UiLayout.SettingsMenuItems
        .Select(m => m.Id).ToArray();
    AssertEq("general,browser,connectors,wallet,secure," +
        "permissions,messaging,devices,data,help,legal",
        string.Join(",", menuIds));
    AssertEq("General", UiLayout.SettingsMenuItems[0].Label);
    AssertEq("Legal info", UiLayout.SettingsMenuItems[^1].Label);
    // 1920x1080 150% par rail + right panel + darmiyan chat
    // sab fit, kata nahi; tang window par right panel chhup
    // jata hai, rail phir bhi rehti hai.
    var shell = UiLayout.ShellLayoutFor(1920, 1.5);
    Assert(shell.RightPanelVisible, "150% right panel dikhe");
    AssertEq(72, shell.RailLogical);
    AssertEq(312, shell.RightPanelLogical);
    AssertEq(896, shell.CenterLogical);
    Assert(!UiLayout.ShellLayoutFor(960, 1.5).RightPanelVisible,
        "tang window right panel chhupe");
    AssertEq(72, UiLayout.ShellLayoutFor(960, 1.5).RailLogical);
    // Modal har scaling par window ke andar fit.
    foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75 })
    {
        var (mw, mh) = UiLayout.SettingsModalSizeFor(
            1920, 1040, scale);
        Assert(mw * scale <= 1920 - 24, $"modal width @{scale}");
        Assert(mh * scale <= 1040 - 24, $"modal height @{scale}");
        Assert(mw >= 320 && mh >= 320, $"modal size @{scale}");
    }
    // Source pin: rail/right panel/modal/back/mic asal code mein.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var root = dir!.FullName;
    var main = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "MainForm.cs"));
    foreach (var needle in new[]
             {
                 "BuildRightPanel", "OpenSettingsModal",
                 "CloseSettingsModal", "SelectSettingsItem",
                 "RefreshRightPanel", "RailClicked",
                 "Bol kar likho (voice typing)",
                 "Log out", "Today",
             })
        Assert(main.Contains(needle), "v0.9.0 code: " + needle);
    var theme = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "Theme.cs"));
    Assert(theme.Contains("class RailButton"), "rail button");
    Assert(theme.Contains("class SettingsMenuButton"),
        "settings menu button");
});

Test("floating v0.7.1: gol button, panel, halat aur jagah pin", () =>
{
    // Size: gol button, Muse-jaisi chhoti panel, gol konay.
    AssertEq(56, FloatingAssistant.BubbleSize);
    AssertEq(380, FloatingAssistant.PanelWidth);
    AssertEq(540, FloatingAssistant.PanelHeight);
    AssertEq(24, FloatingAssistant.PanelRadius);
    // Right-click menu user tartib mein.
    AssertEq("App kholo", FloatingAssistant.MenuItems[0]);
    AssertEq("Assistant chhupao", FloatingAssistant.MenuItems[1]);
    AssertEq("STOP", FloatingAssistant.MenuItems[2]);
    AssertEq("Assistant dikhao", FloatingAssistant.MenuShowLabel);
    // Halat: STOP sab se pehle (laal), phir login, phir tayyar.
    AssertEq(FloatingAssistant.State.Stopped,
        FloatingAssistant.StateFor(stopped: true, loggedIn: true));
    AssertEq(FloatingAssistant.State.Stopped,
        FloatingAssistant.StateFor(stopped: true, loggedIn: false));
    AssertEq(FloatingAssistant.State.LoginNeeded,
        FloatingAssistant.StateFor(stopped: false, loggedIn: false));
    AssertEq(FloatingAssistant.State.Ready,
        FloatingAssistant.StateFor(stopped: false, loggedIn: true));
    Assert(!FloatingAssistant.CanSend(
        FloatingAssistant.State.Stopped), "STOP par kaam band");
    Assert(!FloatingAssistant.CanSend(
        FloatingAssistant.State.LoginNeeded), "login baghair band");
    Assert(FloatingAssistant.CanSend(
        FloatingAssistant.State.Ready));
    AssertEq("#DC2626", FloatingAssistant.DotColor(
        FloatingAssistant.State.Stopped));
    Assert(FloatingAssistant.HintText(
        FloatingAssistant.State.LoginNeeded).Contains("Login page"),
        "login na ho to login page ki taraf ishara");
    // Default jagah neeche-dayein kona (1920x1080, taskbar ke
    // upar wali working area 1040 height farz).
    var (dx, dy) = FloatingAssistant.DefaultPosition(
        0, 0, 1920, 1040, 96, 36); // 150% par 64->96, 24->36
    AssertEq(1920 - 96 - 36, dx);
    AssertEq(1040 - 96 - 36, dy);
    // Yaad rakhi jagah screen se bahar ho to andar clamp.
    var (cx, cy) = FloatingAssistant.ClampToWorkArea(
        5000, -300, 96, 96, 0, 0, 1920, 1040);
    AssertEq(1920 - 96, cx);
    AssertEq(0, cy);
    // Panel size: 150% par poora scale, chhoti screen par fit.
    var (pw, ph) = FloatingAssistant.PanelSizeFor(1920, 1040, 1.5);
    AssertEq(570, pw);
    AssertEq(810, ph);
    var (sw, sh) = FloatingAssistant.PanelSizeFor(800, 600, 1.5);
    Assert(sw <= 800 - 27 && sh <= 600 - 27,
        "chhoti screen par panel kata nahi");
    // Panel button ke paas: neeche-dayein button -> panel
    // upar, dayein kinara align, poora screen ke andar.
    var (px, py) = FloatingAssistant.PanelPosition(
        dx, dy, 96, pw, ph, 18, 0, 0, 1920, 1040);
    AssertEq(dx + 96 - pw, px);
    Assert(py + ph <= dy, "panel button ke upar khulta hai");
    Assert(px >= 0 && py >= 0, "panel screen ke andar");
    // Upar-bayein button -> panel neeche khulta hai.
    var (qx, qy) = FloatingAssistant.PanelPosition(
        24, 24, 64, 380, 540, 12, 0, 0, 1920, 1040);
    AssertEq(24, qx);
    AssertEq(24 + 64 + 12, qy);
    // Drag ya click: thora hilna click, zyada drag.
    Assert(!FloatingAssistant.IsDrag(3, -4, 5));
    Assert(FloatingAssistant.IsDrag(6, 0, 5));
    // Settings: default ON, jagah yaad rehti hai, kharab
    // jagah default par wapas.
    var dir = TempDir("floating-settings");
    var path = Path.Combine(dir, "settings.json");
    var fresh = new AgentSettings();
    Assert(fresh.FloatingAssistantEnabled, "default ON");
    AssertEq(-1, fresh.FloatingAssistantX);
    fresh.FloatingAssistantX = 1700;
    fresh.FloatingAssistantY = 900;
    fresh.Save(path);
    var loaded = AgentSettings.Load(path);
    Assert(loaded.FloatingAssistantEnabled);
    AssertEq(1700, loaded.FloatingAssistantX);
    AssertEq(900, loaded.FloatingAssistantY);
    loaded.FloatingAssistantEnabled = false;
    loaded.FloatingAssistantX = 999999;
    loaded.Save(path);
    var reloaded = AgentSettings.Load(path);
    Assert(!reloaded.FloatingAssistantEnabled, "off yaad raha");
    AssertEq(-1, reloaded.FloatingAssistantX);
});

Test("ui: every section has a drawn vector icon kind (no font glyphs)", () =>
{
    // Section id aur icon kind alag ho sakte hain (otp->login,
    // connectors->plug): har section ka hero/nav icon drawn hai.
    foreach (var sec in UiLayout.Sections)
    {
        var icon = sec.Id switch
        {
            "otp" => "login", "connectors" => "plug",
            _ => sec.Id,
        };
        Assert(UiLayout.IconKinds.Contains(icon), sec.Id);
    }
    Assert(UiLayout.IconKinds.Contains("stop"));
    AssertEq(UiLayout.IconKinds.Length,
        UiLayout.IconKinds.Distinct().Count());
});

Test("ui: home quick actions are real commands, uncrowded 2-col", () =>
{
    AssertEq(4, UiLayout.QuickActions.Length);
    AssertEq(2, UiLayout.QuickActionColumns);
    foreach (var a in UiLayout.QuickActions)
    {
        Assert(a.Label.Length > 0 && a.Subtitle.Length > 0, a.Id);
        Assert(UiLayout.IconKinds.Contains(a.Icon), a.Icon);
        Assert(CommandTypes.All.Contains(a.Command), a.Command);
    }
    AssertEq("capcut,chrome,health,screenshot",
        string.Join(",", UiLayout.QuickActions.Select(a => a.Id)));
    Assert(UiLayout.HeroCardHeight >= 140, "hero device card prominent");
    Assert(UiLayout.QuickActionCardHeight >= 72, "quick cards tappable");
});

Test("ui: live steps plain words, never raw command names", () =>
{
    AssertEq("CapCut kholo", UiLayout.QuickActions[0].Label);
    Assert(PlainActivity.Describe("app.open", true).Contains("App kholi"));
    Assert(PlainActivity.Describe("screen.screenshot", true)
        .Contains("tasveer"));
    Assert(PlainActivity.Describe("health.status", false)
        .Contains("nahi ho saka"));
    foreach (var type in CommandTypes.All)
    {
        var words = PlainActivity.Describe(type, true);
        Assert(words.Length > 0 && !words.Contains(type),
            type + " -> " + words);
    }
    Assert(UiLayout.MaxLiveSteps is >= 5 and <= 12, "step list short");
});

Test("ui: chat composer + bubbles (user right, assistant left)", () =>
{
    Assert(UiLayout.BubbleOnRight("user"));
    Assert(!UiLayout.BubbleOnRight("assistant"));
    Assert(!UiLayout.BubbleOnRight("system"));
    Assert(UiLayout.ComposerHeight >= 56, "composer bara");
    Assert(UiLayout.BubbleMaxWidthPercent is >= 60 and <= 80);
    foreach (var icon in new[] { "capcut", "chrome", "camera", "send",
             "check", "clock", "alert" })
        Assert(UiLayout.IconKinds.Contains(icon), icon);
});

Test("ui: content best design (max-width, tiles, hierarchy, switches)", () =>
{
    // Content column capped + centered, sidebar untouched width
    Assert(UiLayout.ContentMaxWidth is >= 1100 and <= 1400);
    AssertEq(UiLayout.ContentMaxWidth,
        UiLayout.CenteredContentWidth(2000));
    AssertEq(700, UiLayout.CenteredContentWidth(700));
    // v0.3.1 layout matrix: har scaling x window par sidebar/nav/
    // content/card overlap ya cutoff nahi (user screenshot regression).
    foreach (var scale in new[] { 1.0, 1.25, 1.5 })
    foreach (var logicalW in new[] { 1080, 1180, 1280, 1400, 1920 })
    {
        var clientW = (int)(logicalW * scale);
        var m = UiLayout.LayoutFor(clientW, scale);
        var resp = UiLayout.ResponsiveFor(clientW, scale);
        AssertEq(resp.SidebarPx, m.SidebarPx);
        AssertEq(resp.Mode, m.Mode);
        Assert(m.NavButtonPx <= m.SidebarPx -
            (int)Math.Round((resp.Mode == UiLayout.SidebarMode.Full
                ? 24 : 16) * scale),
            $"nav button sidebar ke andar {logicalW}@{scale}");
        Assert(m.StackPx <= m.ContentAvailPx,
            $"stack avail se zyada nahi {logicalW}@{scale}");
        Assert(m.StackPx >= Math.Min(m.ContentAvailPx,
            (int)Math.Round(700 * scale)),
            $"stack sikda hua nahi {logicalW}@{scale}: {m.StackPx}");
        Assert(m.StackXPx + m.StackPx <= clientW,
            $"stack right cutoff nahi {logicalW}@{scale}");
        Assert(m.CardInnerPx >= (int)Math.Round(560 * scale),
            $"card inner usable {logicalW}@{scale}: {m.CardInnerPx}");
        Assert(m.QuickCardPx >= (int)Math.Round(260 * scale),
            $"quick card usable {logicalW}@{scale}: {m.QuickCardPx}");
        foreach (var label in new[]
                 { "Home", "Pairing", "Login", "PC Health", "Security",
                   "Kaam", "Chats", "Settings", "Activity Log" })
            Assert(UiLayout.NavLabelFits(label, scale),
                $"nav label fit {label}@{scale}");
    }
    // Tang jagah par bhi available se zyada width kabhi nahi.
    AssertEq(200, UiLayout.CenteredContentWidth(200));
    AssertEq(0, UiLayout.CenteredContentWidth(0));
    AssertEq(260, UiLayout.SidebarWidth);
    AssertEq(40, UiLayout.InputHeight);
    AssertEq(18, UiLayout.CardPadding);
    // Har page ki subtitle hai
    foreach (var sec in UiLayout.Sections)
        Assert(UiLayout.PageSubtitle(sec.Id).Length > 0, sec.Id);
    // Button hierarchy complete, danger secondary weight
    AssertEq("primary,secondary,success,danger,ghost",
        string.Join(",", UiLayout.ButtonVariants));
    Assert(UiLayout.DangerButtonHeight < UiLayout.PrimaryButtonHeight);
    // Health/Security tiles + icons drawn kinds mein hain
    AssertEq("bsod,defender,firewall,halat",
        string.Join(",", UiLayout.HealthTiles.Select(t => t.Id)));
    AssertEq("defender,firewall,realtime",
        string.Join(",", UiLayout.SecurityTiles.Select(t => t.Id)));
    foreach (var t in UiLayout.HealthTiles.Concat(UiLayout.SecurityTiles))
        Assert(UiLayout.IconKinds.Contains(t.Icon), t.Icon);
    foreach (var icon in new[] { "mail", "refresh", "trash", "save",
             "folder", "target", "calendar", "eye", "power", "info",
             "wifi", "plug", "pause", "archive", "swap", "file", "bell",
             "user" })
        Assert(UiLayout.IconKinds.Contains(icon), icon);
    Assert(UiLayout.StatusTileHeight >= 72, "tiles parhne mein asaan");
    Assert(UiLayout.ToggleSwitchWidth >= 40, "switch tappable");
});

Test("ui: task progress + log filters + session remaining", () =>
{
    AssertEq(0, UiLayout.ProgressPercent(0, 0));
    AssertEq(0, UiLayout.ProgressPercent(0, 4));
    AssertEq(50, UiLayout.ProgressPercent(2, 4));
    AssertEq(100, UiLayout.ProgressPercent(9, 4));
    AssertEq("health,kaam,sab,security",
        string.Join(",", UiLayout.LogFilters.Select(f => f.Id)));
    Assert(UiLayout.LogMatches("sab", "app.open"));
    Assert(UiLayout.LogMatches("security", "security.status"));
    Assert(!UiLayout.LogMatches("security", "app.open"));
    Assert(UiLayout.LogMatches("health", "health.status"));
    Assert(UiLayout.LogMatches("kaam", "app.open"));
    Assert(!UiLayout.LogMatches("kaam", "health.status"));
    Assert(UiLayout.FormatRemaining(TimeSpan.FromMinutes(12.5))
        .Contains("12 minute"));
    Assert(UiLayout.FormatRemaining(TimeSpan.FromSeconds(30))
        .Contains("second baqi"));
    AssertEq("khatam", UiLayout.FormatRemaining(TimeSpan.Zero));
});

Test("ui: har page ka hero banner (design har page par)", () =>
{
    // Home ke ilawa har section ka hero hai, icon drawn kinds mein hai,
    // gradient rang valid hex hain aur dono mukhtalif hain.
    foreach (var sec in UiLayout.Sections.Where(s => s.Id != "home"))
    {
        var (icon, from, to) = UiLayout.PageHero(sec.Id);
        Assert(UiLayout.IconKinds.Contains(icon), sec.Id + " icon");
        Assert(from.Length == 7 && from[0] == '#', sec.Id + " from");
        Assert(to.Length == 7 && to[0] == '#', sec.Id + " to");
        Assert(from != to, sec.Id + " gradient");
    }
    AssertEq(12, UiLayout.PageHeroes.Length);
    Assert(UiLayout.PageHeroHeight >= 84, "hero nazar aane wala");
    Assert(UiLayout.CardAccentWidth >= 4, "card accent patti");
});

Test("ui: responsive auto-fit har screen/scaling par (v0.3.2)", () =>
{
    // Chhoti screen/window: icon-only sidebar, tiles 2x2, kata nahi.
    foreach (var (w, scale) in new[]
             { (1366, 1.0), (1366, 1.25), (1280, 1.0), (1280, 1.5),
               (960, 1.0), (683, 1.0), (960, 1.5), (800, 1.25) })
    {
        var r = UiLayout.ResponsiveFor(w, scale);
        AssertEq(UiLayout.SidebarMode.IconOnly, r.Mode);
        AssertEq(UiLayout.CompactSidebarWidth, r.SidebarLogical);
        Assert(r.TileColumns <= 2, $"tiles 2x2 {w}@{scale}");
        Assert(r.StackPx <= w, $"stack window ke andar {w}@{scale}");
        Assert(r.StackXPx + r.StackPx <= w + 2,
            $"right cutoff nahi {w}@{scale}");
        Assert(r.CardInnerLogical >= 300,
            $"card usable {w}@{scale}: {r.CardInnerLogical}");
        Assert(!r.HeaderChipsVisible, $"chips tang par chhupay {w}");
    }
    // 1366/1280 par quick cards 2 column, aadhi snap par bhi usable.
    AssertEq(2, UiLayout.ResponsiveFor(1366, 1.0).QuickColumns);
    AssertEq(2, UiLayout.ResponsiveFor(1366, 1.0).TileColumns);
    AssertEq(2, UiLayout.ResponsiveFor(960, 1.0).TileColumns);
    // Darmiyani: poora sidebar labels ke saath, har scaling par.
    foreach (var (w, scale) in new[]
             { (1600, 1.0), (1600, 1.25), (1920, 1.0), (1920, 1.25),
               (1920, 1.5) })
    {
        var r = UiLayout.ResponsiveFor(w, scale);
        AssertEq(UiLayout.SidebarMode.Full, r.Mode);
        AssertEq(260, r.SidebarLogical);
        Assert(r.HeaderChipsVisible, $"chips nazar {w}@{scale}");
        Assert(r.StackXPx + r.StackPx <= w + 2, $"cutoff nahi {w}");
        foreach (var label in new[] { "Home", "Pairing", "Login",
                 "PC Health", "Security", "Kaam", "Chats", "Settings",
                 "Activity Log" })
            Assert(UiLayout.NavLabelFits(label, scale),
                $"label fit {label}@{scale}");
    }
    AssertEq(4, UiLayout.ResponsiveFor(1920, 1.0).TileColumns);
    AssertEq(2, UiLayout.ResponsiveFor(1920, 1.0).QuickColumns);
    // Bari/ultrawide: content cap centered, phaila nahi.
    foreach (var w in new[] { 2560, 3440, 5120 })
    {
        var r = UiLayout.ResponsiveFor(w, 1.0);
        AssertEq(UiLayout.SidebarMode.Full, r.Mode);
        AssertEq(UiLayout.ContentMaxWidth, r.StackLogical);
        var leftGap = r.StackXPx - r.SidebarPx;
        var rightGap = w - (r.StackXPx + r.StackPx);
        Assert(Math.Abs(leftGap - rightGap) <= 2,
            $"centered {w}: {leftGap}/{rightGap}");
    }
    // Bohat tang: ek column, form stacked, phir bhi kata nahi.
    var tiny = UiLayout.ResponsiveFor(640, 1.0);
    AssertEq(1, tiny.TileColumns);
    Assert(tiny.FormStacked);
    Assert(tiny.StackXPx + tiny.StackPx <= 642);
    Assert(UiLayout.MinWindowWidth <= 683, "aadhi snap chalegi");
    Assert(UiLayout.BodyPt >= UiLayout.MinBodyPt, "font parhna asaan");
    AssertEq(1, UiLayout.ColumnsFor(4, 1));
    AssertEq(3, UiLayout.ColumnsFor(3, 4));
});


Test("ui: text height math har scaling par kata nahi (v0.4.1 video)", () =>
{
    // User video (150% scaling): font pt se barha, control height
    // logical reh gayi, har title/label neeche se kata. Ab har text
    // control ki logical height font line-height + padding se
    // barhi hai, aur tree DeviceDpi se scale hota hai — scaled
    // height har scaling par min text height se kam nahi.
    foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75 })
    foreach (var (name, pt, height, lines) in UiLayout.TextHeights)
    {
        var scaled = (int)Math.Ceiling(height * scale);
        var min = UiLayout.MinTextHeightPx(pt, scale, lines);
        Assert(scaled >= min,
            $"{name} {pt}pt @{scale}: height {scaled} < min {min}");
        Assert(UiLayout.TextLineHeightPx(pt, scale) >=
            pt * 96.0 / 72.0 * scale,
            $"{name} line height em se kam nahi @{scale}");
    }
    // Brand: title+sub brand panel ke andar, sidebar width mein
    // logo + text dono fit (video mein sirf "PC" nazar aata tha).
    Assert(UiLayout.BrandTitleHeight + UiLayout.BrandSubHeight + 8 <=
        UiLayout.BrandHeight, "brand text panel ke andar");
    Assert(84 + 150 <= UiLayout.SidebarWidth,
        "brand logo+text sidebar mein fit");
    // Header: pill header panel ke andar.
    Assert(UiLayout.HeaderPillHeight + 14 <= UiLayout.HeaderHeight,
        "header pill panel ke andar");
    // Card header: heading+sub card header ke andar.
    Assert(UiLayout.CardHeadingHeight + UiLayout.CardSubHeight <=
        UiLayout.CardHeaderHeight, "card heading+sub andar");
    // Sidebar bottom: STOP + ON + hint sab fit.
    Assert(UiLayout.StopButtonHeight + UiLayout.PrimaryButtonHeight +
        UiLayout.SidebarHintHeight + 24 <=
        UiLayout.SidebarBottomHeight, "sidebar bottom sab fit");
    // Hero: device+online+meta+chips hero card ke andar.
    Assert(UiLayout.HeroDeviceHeight + UiLayout.HeroOnlineHeight +
        UiLayout.HeroMetaHeight + UiLayout.ChipHeight + 40 <=
        UiLayout.HeroCardHeight, "hero sab fit");
    // Care tile: value(2) + detail(4) + action(2) tile ke andar.
    foreach (var scale in new[] { 1.0, 1.5, 1.75 })
    {
        var need = (int)Math.Ceiling(UiLayout.TileTextTop * scale) +
            UiLayout.MinTextHeightPx(13, scale, lines: 2) +
            UiLayout.MinTextHeightPx(9.5, scale, lines: UiLayout.TileDetailLines) +
            UiLayout.MinTextHeightPx(9.5, scale, lines: 2) +
            (int)Math.Ceiling(16 * scale);
        Assert((int)Math.Ceiling(UiLayout.CareTileHeight * scale) >= need,
            $"care tile text fit @{scale}");
    }
});


// ---------- care guardian (har cheez ka khyal, v0.4.0) ----------

CareManager MakeCare(DateTimeOffset now, CareSnapshot snap,
    bool stopped = false, List<string>? approvals = null,
    List<string>? repairs = null, int paused = 0)
{
    return new CareManager(new CareManagerOptions
    {
        Settings = () => new AgentSettings(),
        Clock = () => now,
        IsStopped = () => stopped,
        PausedTaskCount = () => paused,
        ReadSignalsAsync = (deep, _) =>
            Task.FromResult(snap with { Deep = deep }),
        RunRepairAsync = (code, _) =>
        {
            repairs?.Add(code);
            return Task.FromResult(
                new HealthRepairActionResult(true, "fake ok"));
        },
        CreateApproval = (title, detail) =>
        {
            approvals?.Add(title);
            return true;
        },
        FolderReportAsync = _ => Task.FromResult(
            new List<(string, string, long?)>
                { ("Documents", "C:\\Docs", 2048L) }),
        RunBackupAsync = (config, _) =>
            Task.FromResult((true, "fake", 5, 4096L)),
    });
}

CareSnapshot CareSnap(HealthSignalSnapshot? h = null,
    CareExtraSignals? x = null) => new(
    h ?? new HealthSignalSnapshot(
        CpuTempC: 55, CpuLoadPercent: 20, RamUsedPercent: 40,
        DiskFreePercent: 50, DiskFreeBytes: 100L << 30,
        DiskSmartFailurePredicted: false, BatteryPercent: 80,
        FirewallEnabled: true, DefenderEnabled: true,
        DefenderRealTimeProtection: true),
    x ?? new CareExtraSignals(
        WindowsUpdatePending: 0, DriverProblemCount: 0,
        DriverOldCount: 0, StartupEntryCount: 8, InternetOnline: true,
        TempBytes: 1024, RecycleBinBytes: 0, DefenderScanAgeDays: 1),
    DateTimeOffset.UtcNow.ToString("o"), false);

Test("care: tiles har cheez + score, maloom nahi par jhoota dawa nahi", () =>
{
    var tiles = CareEvaluator.Tiles(CareSnap(), new AgentSettings());
    AssertEq(11, tiles.Count);
    Assert(tiles.All(t => t.Status == CareStatus.Theek),
        string.Join(",", tiles.Select(t => t.Id + "=" + t.Status)));
    AssertEq(100, CareEvaluator.Score(tiles));
    // Sensors bilkul na hon to sab maloom nahi, score null.
    var empty = CareEvaluator.Tiles(
        new CareSnapshot(new HealthSignalSnapshot(),
            new CareExtraSignals(), "2026-12-24T00:00:00Z", false),
        new AgentSettings());
    Assert(empty.All(t => t.Status == CareStatus.MaloomNahi ||
        t.Id == "crashes"));
    Assert(empty.Any(t => t.Value == "Maloom nahi"));
    // Khyal section + tiles UI layout mein hain, icons drawn kinds mein.
    Assert(UiLayout.Sections.Any(s => s.Id == "khyal"));
    AssertEq(13, UiLayout.CareTiles.Length);
    foreach (var t in UiLayout.CareTiles)
        Assert(UiLayout.IconKinds.Contains(t.Icon), t.Icon);
    Assert(UiLayout.PageHeroes.Any(h => h.Id == "khyal"));
});

TestAsync("care: masla mile to safe solve khud, approval wala queue mein", async () =>
{
    var approvals = new List<string>();
    var repairs = new List<string>();
    var snap = CareSnap(
        new HealthSignalSnapshot(
            DiskFreePercent: 1, DiskFreeBytes: 1L << 30,
            FirewallEnabled: false, DefenderEnabled: true,
            DefenderRealTimeProtection: true, BsodPatternCountRecent: 3),
        new CareExtraSignals(WindowsUpdatePending: 4,
            DriverProblemCount: 2, InternetOnline: false,
            TempBytes: 3L << 30, RecycleBinBytes: 6L << 30));
    var care = MakeCare(new DateTimeOffset(2026, 12, 24, 10, 0, 0,
        TimeSpan.Zero), snap, approvals: approvals, repairs: repairs);
    var r = await care.CheckAsync(deep: true);
    Assert(r.Solved.Count > 0, "safe solve hona chahiye");
    Assert(repairs.Contains("reenable_defender_firewall"), "defender repair");
    Assert(repairs.Contains("free_disk_temp_only"), "temp disk repair");
    Assert(approvals.Any(a => a.Contains("Windows Update")), "update approval");
    Assert(approvals.Any(a => a.Contains("Driver")), "driver approval");
    Assert(approvals.Any(a => a.Contains("Recycle Bin")), "recycle approval");
    Assert(r.Score is < 100);
    Assert(r.Alerts.Any(a => a.Contains("Internet")), "internet alert");
    // Dobara check: approval dedupe (24h cooldown), bar bar nahi.
    var before = approvals.Count;
    await care.CheckAsync(deep: true);
    AssertEq(before, approvals.Count);
});

TestAsync("care: STOP par auto check/backup band, halat phir bhi dikhti hai", async () =>
{
    var care = MakeCare(DateTimeOffset.UtcNow, CareSnap(), stopped: true);
    var r = await care.CheckAsync(deep: false);
    Assert(r.SkippedStopped);
    var (ok, msg) = await care.RunBackupAsync();
    Assert(!ok && msg.Contains("STOP"));
    var status = JsonSerializer.Serialize(care.Status(), JsonUtil.Options);
    Assert(status.Contains("\"stopped\":true"), status);
    await care.TickAsync(); // STOP par tick kuch nahi karta, crash nahi
});

TestAsync("care: backup sirf user choice par, ghalat jagah mana", async () =>
{
    var care = MakeCare(DateTimeOffset.UtcNow, CareSnap());
    var (ok0, msg0) = await care.RunBackupAsync();
    Assert(!ok0 && msg0.Contains("set nahi"), msg0);
    var (okBad, _) = care.ConfigureBackupLocal(
        new[] { "/tmp/docs" }, "/tmp/docs/backup", "rozana");
    Assert(!okBad, "source ke andar destination mana");
    var (ok, _) = care.ConfigureBackupLocal(
        new[] { "/tmp/docs" }, "/tmp/backup-drive", "rozana");
    Assert(ok);
    var (okRun, msgRun) = await care.RunBackupAsync();
    Assert(okRun && msgRun.Contains("Backup ho gaya"), msgRun);
    var report = JsonSerializer.Serialize(
        await care.FolderReportAsync(), JsonUtil.Options);
    Assert(report.Contains("Documents") && report.Contains("sirf size"),
        report);
});

TestAsync("care: roz subah report + crash peshkash + periodic tick", async () =>
{
    // 2026-12-24 02:00 UTC = 07:00 PKT, report due.
    var now = new DateTimeOffset(2026, 12, 24, 2, 0, 0, TimeSpan.Zero);
    var care = MakeCare(now, CareSnap(), paused: 1);
    Assert(care.DailyReportDue());
    await care.TickAsync(); // gehra check + report
    Assert(!care.DailyReportDue(), "ek din mein ek hi report");
    var text = care.State.DailyReportText;
    Assert(text.Contains("PC ka khyal") && text.Contains("Theek hai"),
        text);
    Assert(care.State.LastDeepCheckUtc is not null);
    // Crash peshkash: saaf exit na ho to agli start par pending.
    var care2 = MakeCare(now, CareSnap());
    Assert(!care2.NoteStartup(), "pehli start crash nahi");
    Assert(care2.NoteStartup(), "saaf band na hui to crash peshkash");
    Assert(care2.State.CrashOfferPending);
    care2.MarkCleanExit();
    Assert(!care2.NoteStartup(), "saaf exit ke baad crash nahi");
});

TestAsync("care: dispatcher gates — status exempt, backupRun sensitive+voice mana, configure local-only", async () =>
{
    var (dispatcher, os, stop) = MakeDispatcher(
        session: new LoginSessionState()); // logged out
    var status = await dispatcher.DispatchAsync(
        CommandObj.Create("care.status"));
    Assert(status.Ok, "care.status login ke baghair halat dikhaye");
    var check = await dispatcher.DispatchAsync(
        CommandObj.Create("care.check"));
    Assert(!check.Ok && check.Error!.Code == ErrorCodes.LoginRequired,
        "care.check login mangta hai");
    var configure = await dispatcher.DispatchAsync(CommandObj.Create(
        "care.backupConfigure",
        new { folders = new[] { "C:\\Docs" }, destination = "D:\\Backup" }));
    Assert(!configure.Ok &&
        configure.Error!.Code == ErrorCodes.LocalOnly,
        "backup configure remote se kabhi nahi");
    var (d2, _, stop2) = MakeDispatcher(); // logged in fresh
    var voice = await d2.DispatchAsync(CommandObj.Create(
        "care.backupRun", null, approved: true, origin: "voice"));
    Assert(!voice.Ok && voice.Error!.Code == ErrorCodes.VoiceRefused,
        "voice par backup nahi");
    var noApproval = await d2.DispatchAsync(
        CommandObj.Create("care.backupRun"));
    Assert(!noApproval.Ok &&
        noApproval.Error!.Code == ErrorCodes.ApprovalRequired,
        "backupRun approval mangta hai");
    var okCheck = await d2.DispatchAsync(
        CommandObj.Create("care.check", new { deep = true }));
    Assert(okCheck.Ok, "login ke baad care.check chale");
    // STOP: care.status phir bhi, care.check band.
    stop2.Stop();
    Assert((await d2.DispatchAsync(
        CommandObj.Create("care.status"))).Ok);
    var stoppedCheck = await d2.DispatchAsync(
        CommandObj.Create("care.check"));
    Assert(!stoppedCheck.Ok &&
        stoppedCheck.Error!.Code == ErrorCodes.Stopped);
});


// ---------- v0.5.0 permission center (Ijazat) ----------

Test("ijazat: catalog default sab ON, label/tafseel/icon mukammal", () =>
{
    var settings = new AgentSettings();
    AssertEq(10, PermissionCatalog.All.Length);
    foreach (var category in PermissionCatalog.All)
    {
        Assert(settings.IsPermissionEnabled(category.Id), category.Id);
        Assert(category.Label.Length > 0, category.Id);
        Assert(category.Description.Length > 20, category.Id);
        Assert(UiLayout.IconKinds.Contains(category.Icon), category.Icon);
    }
    AssertEq(
        "video_editing,profiles_pages_view,comment_reply,pc_settings," +
        "pc_power,files_folders,apps,chrome_web,downloads_uploads," +
        "system_repair",
        string.Join(",", PermissionCatalog.All.Select(c => c.Id)));
    // Hamesha-mana catalog mein toggle category nahi hai.
    foreach (var (id, label, description) in
             PermissionCatalog.AlwaysForbidden)
    {
        Assert(!PermissionCatalog.IsKnown(id), id);
        Assert(label.Length > 0 && description.Length > 0, id);
    }
    AssertEq(5, PermissionCatalog.AlwaysForbidden.Length);
});

Test("ijazat: settings save/load OFF barqarar, unknown hata", () =>
{
    var path = Path.Combine(TempDir("ijazat-settings"), "settings.json");
    var settings = new AgentSettings();
    Assert(settings.SetPermission("video_editing", false));
    Assert(!settings.SetPermission("bogus_category", true));
    settings.Permissions["bogus_category"] = true;
    settings.Save(path);
    var loaded = AgentSettings.Load(path);
    Assert(!loaded.IsPermissionEnabled("video_editing"));
    Assert(loaded.IsPermissionEnabled("comment_reply"));
    Assert(!loaded.Permissions.ContainsKey("bogus_category"));
    Assert(!loaded.IsPermissionEnabled("bogus_category"),
        "unknown category fail-closed");
});

TestAsync("ijazat: har category OFF mana + wajah, ON kaam", async () =>
{
    var cases = new (string Category, Func<CommandObj> Make)[]
    {
        ("video_editing", () => CommandObj.Create("app.open",
            new { target = "CapCut" })),
        ("profiles_pages_view", () => CommandObj.Create("mouse.click",
            new { x = 10, y = 10, purpose = "profile dekho" })),
        ("comment_reply", () => CommandObj.Create("keyboard.type",
            new { text = "Bohat shukriya, aap ka sawal acha hai!",
                  replyText = "Bohat shukriya, aap ka sawal acha hai!" })),
        ("pc_settings", () => CommandObj.Create("shell.run",
            new { shell = "powershell", script = "Get-Date" }, approved: true)),
        ("pc_power", () => CommandObj.Create("power.sleep",
            approved: true)),
        ("files_folders", () => CommandObj.Create("file.list",
            new { path = tempRoot })),
        ("apps", () => CommandObj.Create("app.open",
            new { target = "Notepad" })),
        ("chrome_web", () => CommandObj.Create("app.open",
            new { target = "Chrome" })),
        ("downloads_uploads", () => CommandObj.Create("shell.run",
            new { shell = "powershell", script = "curl https://example.com/file.zip" },
            approved: true)),
        ("system_repair", () => CommandObj.Create("system.info")),
    };
    foreach (var (category, make) in cases)
    {
        // OFF: saaf mana, error permission_off, Ijazat page ka ishara.
        var offSettings = new AgentSettings();
        offSettings.SetPermission(category, false);
        var (offDispatcher, _, _) = MakeDispatcher(settings: offSettings);
        var refused = await offDispatcher.DispatchAsync(make());
        Assert(!refused.Ok, category + " OFF par mana");
        AssertEq(ErrorCodes.PermissionOff, refused.Error!.Code, category);
        Assert(refused.Error.Message.Contains("Ijazat"), category);
        // ON (default): kaam chale.
        var (onDispatcher, _, _) = MakeDispatcher();
        var ok = await onDispatcher.DispatchAsync(make());
        Assert(ok.Ok, category + " ON par kaam: " +
            (ok.Error?.Code + " " + ok.Error?.Message));
    }
});

TestAsync("ijazat: explicit category exact, unknown ignore", async () =>
{
    var settings = new AgentSettings();
    settings.SetPermission("apps", false);
    var (dispatcher, _, _) = MakeDispatcher(settings: settings);
    // Controller ne apps kaha to CapCut bhi apps gate se ruke.
    var refused = await dispatcher.DispatchAsync(CommandObj.Create(
        "app.open", new { target = "CapCut", permissionCategory = "apps" }));
    Assert(!refused.Ok &&
        refused.Error!.Code == ErrorCodes.PermissionOff);
    // Unknown category ignore: asal pehchan (video) lagti hai, ON hai.
    var ok = await dispatcher.DispatchAsync(CommandObj.Create(
        "app.open",
        new { target = "CapCut", permissionCategory = "bogus" }));
    Assert(ok.Ok, "unknown category ignore ho");
});

TestAsync("ijazat: hamesha-mana sab ON par bhi mana", async () =>
{
    var (dispatcher, _, _) = MakeDispatcher();
    foreach (var title in new[]
             {
                 "gmail login karo",
                 "facebook page access do dusri profile ko",
                 "password dalo login page par",
                 "jazzcash payment karo",
                 "us ko blackmail karo paisay ke liye",
             })
    {
        var result = await dispatcher.DispatchAsync(
            CommandObj.Create("task.create", new { title }));
        Assert(!result.Ok, title);
        AssertEq(ErrorCodes.PolicyRefused, result.Error!.Code, title);
    }
});

TestAsync("ijazat: permission.status login baghair, set remote/voice mana",
    async () =>
{
    var (dispatcher, _, _) = MakeDispatcher(
        session: new LoginSessionState());
    var status = await dispatcher.DispatchAsync(
        CommandObj.Create("permission.status"));
    Assert(status.Ok, "halat login ke baghair dikhe");
    var json = JsonSerializer.Serialize(status.Data, JsonUtil.Options);
    Assert(json.Contains("video_editing") && json.Contains("Ijazat"),
        json);
    Assert(json.Contains("alwaysForbidden"), json);
    var remoteSet = await dispatcher.DispatchAsync(
        CommandObj.Create("permission.set",
            new { category = "apps", enabled = false }));
    Assert(!remoteSet.Ok &&
        remoteSet.Error!.Code == ErrorCodes.LocalOnly,
        "remote set mana");
    var (voiceDispatcher, _, _) = MakeDispatcher();
    var voiceSet = await voiceDispatcher.DispatchAsync(
        CommandObj.Create("permission.set",
            new { category = "apps", enabled = false }, origin: "voice"));
    Assert(!voiceSet.Ok, "voice set mana");
    // Ping mein bhi ijazat halat aati hai.
    var ping = await dispatcher.DispatchAsync(
        CommandObj.Create("status.ping"));
    Assert(ping.Ok);
    Assert(JsonSerializer.Serialize(ping.Data, JsonUtil.Options)
        .Contains("permissions"));
});

Test("ijazat: comment reply policy (spam/link/dawa/duplicate/rate)", () =>
{
    var now = DateTimeOffset.UtcNow;
    var guard = new CommentReplyGuard(clock: () => now);
    Assert(guard.Check("Bohat shukriya, aap ka sawal acha hai!").Allowed);
    foreach (var (reply, category) in new[]
             {
                 ("visit www.example.com for more", "comment_link_spam"),
                 ("follow karo please, like karo", "comment_cta_spam"),
                 ("whatsapp par rabta karo 03001234567",
                     "comment_contact_spam"),
                 ("100% guarantee result milega", "comment_false_claim"),
                 ("tum bewakoof ho", "comment_abuse"),
                 ("", "comment_empty"),
             })
    {
        var decision = guard.Check(reply);
        Assert(!decision.Allowed, reply);
        AssertEq(category, decision.Category, reply);
    }
    // Duplicate + milta julta mana, rate gap mana.
    Assert(guard.CheckAndRecord(
        "Shukriya! Video ka agla hissa kal aayega.").Allowed);
    var duplicate = guard.Check(
        "Shukriya! Video ka agla hissa kal aayega.");
    Assert(!duplicate.Allowed &&
        duplicate.Category == "comment_duplicate");
    var tooFast = guard.Check("Bilkul alag jawab hai yeh wala.");
    Assert(!tooFast.Allowed &&
        tooFast.Category == "comment_rate_limit");
    now = now.AddSeconds(30);
    Assert(guard.Check("Bilkul alag jawab hai yeh wala.").Allowed);
    // Ghante ki had.
    var hourGuard = new CommentReplyGuard(clock: () => now);
    for (int i = 0; i < CommentReplyGuard.MaxPerHour; i++)
    {
        now = now.AddSeconds(30);
        Assert(hourGuard.CheckAndRecord(
            $"Jawab number {i} bilkul mukhtalif alfaaz ke saath hai.")
            .Allowed, "reply " + i);
    }
    now = now.AddSeconds(30);
    var overLimit = hourGuard.Check("Ek aur jawab had ke baad.");
    Assert(!overLimit.Allowed &&
        overLimit.Category == "comment_rate_limit");
});

Test("ijazat: comment store mein sirf hash, reply text nahi", () =>
{
    var path = Path.Combine(TempDir("ijazat-comment"), "replies.json");
    var guard = new CommentReplyGuard(storePath: path);
    Assert(guard.CheckAndRecord(
        "Yeh khaas reply text save nahi hona chahiye.").Allowed);
    var saved = File.ReadAllText(path);
    Assert(!saved.Contains("khaas"), "reply text plain save na ho");
    var reloaded = new CommentReplyGuard(storePath: path);
    var duplicate = reloaded.Check(
        "Yeh khaas reply text save nahi hona chahiye.");
    Assert(!duplicate.Allowed &&
        duplicate.Category == "comment_duplicate",
        "restart ke baad bhi duplicate pehchana jaye");
});

TestAsync("ijazat: dispatcher comment spam roke, saaf reply chale",
    async () =>
{
    var now = DateTimeOffset.UtcNow;
    var guard = new CommentReplyGuard(clock: () => now);
    var (dispatcher, _, _) = MakeDispatcher(commentGuard: guard);
    var spam = await dispatcher.DispatchAsync(CommandObj.Create(
        "keyboard.type",
        new { text = "follow karo www.example.com",
              replyText = "follow karo www.example.com" }));
    Assert(!spam.Ok &&
        spam.Error!.Code == ErrorCodes.PolicyRefused);
    var clean = await dispatcher.DispatchAsync(CommandObj.Create(
        "keyboard.type",
        new { text = "Shukriya, aap ki baat samajh aa gayi!",
              replyText = "Shukriya, aap ki baat samajh aa gayi!" }));
    Assert(clean.Ok, "saaf reply chale");
    now = now.AddSeconds(30);
    var duplicate = await dispatcher.DispatchAsync(CommandObj.Create(
        "keyboard.type",
        new { text = "Shukriya, aap ki baat samajh aa gayi!",
              replyText = "Shukriya, aap ki baat samajh aa gayi!" }));
    Assert(!duplicate.Ok &&
        duplicate.Error!.Code == ErrorCodes.PolicyRefused,
        "ek jaisa reply dobara mana");
});

Test("ui: Ijazat page section/subtitle/hero mukammal", () =>
{
    var section = UiLayout.Sections.Single(s => s.Id == "ijazat");
    AssertEq("Ijazat", section.Label);
    Assert(UiLayout.PageSubtitle("ijazat").Length > 0);
    var (icon, from, to) = UiLayout.PageHero("ijazat");
    AssertEq("ijazat", icon);
    Assert(from != to);
    Assert(UiLayout.IconKinds.Contains("ijazat"));
    Assert(PlainActivity.Describe("permission.status", true)
        .Contains("Ijazat"));
});

Test("ijazat custom: add/edit/delete ijazat + mana, save/load", () =>
{
    var path = Path.Combine(TempDir("ijazat-custom"), "settings.json");
    var settings = new AgentSettings();
    var perm = settings.AddCustomPermission(
        "Thumbnail banana", "ChatGPT se thumbnail", true);
    Assert(perm is not null && perm.Id.StartsWith("custom_"));
    Assert(settings.AddCustomPermission(
        "thumbnail banana", "dobara", true) is null, "duplicate mana");
    Assert(settings.AddCustomPermission("", "x", true) is null);
    Assert(settings.IsPermissionEnabled(perm!.Id));
    Assert(settings.SetPermission(perm.Id, false));
    Assert(!settings.IsPermissionEnabled(perm.Id));
    Assert(settings.UpdateCustomPermission(perm.Id,
        "Thumbnail banana", "Sirf ChatGPT se", true));
    AssertEq("Sirf ChatGPT se",
        settings.CustomPermissions[0].Description);

    var forbid = settings.AddCustomForbidden(
        "Game kholna", "PC par game nahi", "game kholo");
    Assert(forbid is not null);
    Assert(settings.MatchCustomForbidden("abhi game kholo") is not null);
    Assert(settings.MatchCustomForbidden("video edit karo") is null);
    Assert(settings.UpdateCustomForbidden(forbid!.Id,
        "Game kholna", "Bilkul nahi", "game chalao"));
    Assert(settings.MatchCustomForbidden("game chalao") is not null);

    settings.Save(path);
    var loaded = AgentSettings.Load(path);
    AssertEq(1, loaded.CustomPermissions.Count);
    AssertEq(1, loaded.CustomForbidden.Count);
    Assert(loaded.MatchCustomForbidden("game chalao") is not null);
    Assert(loaded.RemoveCustomPermission(perm.Id));
    Assert(loaded.RemoveCustomForbidden(forbid.Id));
    AssertEq(0, loaded.CustomPermissions.Count);
    AssertEq(0, loaded.CustomForbidden.Count);
});

TestAsync("ijazat custom: mana task roke, OFF ijazat roke, ON chale",
    async () =>
{
    var settings = new AgentSettings();
    settings.AddCustomForbidden("Game kholna", "PC par game nahi",
        "game kholo");
    var perm = settings.AddCustomPermission(
        "Thumbnail banana", "ChatGPT se thumbnail", false)!;
    var (dispatcher, _, _) = MakeDispatcher(settings: settings);

    var forbidden = await dispatcher.DispatchAsync(
        CommandObj.Create("task.create",
            new { title = "abhi game kholo" }));
    Assert(!forbidden.Ok &&
        forbidden.Error!.Code == ErrorCodes.PolicyRefused);
    Assert(forbidden.Error.Message.Contains("Game kholna"));
    Assert(forbidden.Error.Message.Contains("Ijazat"));

    var off = await dispatcher.DispatchAsync(
        CommandObj.Create("task.create",
            new { title = "thumbnail banana hai" }));
    Assert(!off.Ok &&
        off.Error!.Code == ErrorCodes.PermissionOff);
    Assert(off.Error.Message.Contains("Thumbnail banana"));

    settings.SetPermission(perm.Id, true);
    var on = await dispatcher.DispatchAsync(
        CommandObj.Create("task.create",
            new { title = "thumbnail banana hai" }));
    Assert(on.Ok, "custom ijazat ON par kaam chale");

    // Status mein custom entries nazar aayen.
    var status = await dispatcher.DispatchAsync(
        CommandObj.Create("permission.status"));
    var json = JsonSerializer.Serialize(status.Data, JsonUtil.Options);
    Assert(json.Contains("customPermissions") &&
           json.Contains("customForbidden") &&
           json.Contains("Thumbnail banana") &&
           json.Contains("Game kholna"), json);
});

Test("startup: timing steps + log file", () =>
{
    var timing = new StartupTiming();
    timing.Mark("splash_shown");
    timing.Mark("window_shown");
    AssertEq(2, timing.Steps.Count);
    Assert(timing.Steps[1].ElapsedMs >= timing.Steps[0].ElapsedMs);
    var path = Path.Combine(TempDir("startup"), "startup.log");
    timing.AppendToFile(path);
    var text = File.ReadAllText(path);
    Assert(text.Contains("startup splash_shown"));
    Assert(text.Contains("startup window_shown"));
});

Test("startup v0.9.3: fast open, bhaari kaam window ke baad", () =>
{
    // Timing delta: dair kis step mein hai saaf pata chale.
    var timing = new StartupTiming();
    timing.Mark("splash_shown");
    Thread.Sleep(30);
    timing.Mark("host_ready");
    timing.Mark("window_shown");
    var deltas = timing.Deltas();
    AssertEq(3, deltas.Count);
    Assert(deltas[1].DeltaMs >= 20,
        "host step ka apna waqt " + deltas[1].DeltaMs);
    AssertEq("host_ready", timing.SlowestStep()!.Value.Step);
    var logPath = Path.Combine(TempDir("startup093"),
        "startup.log");
    timing.AppendToFile(logPath);
    timing.Mark("prebuild_done");
    timing.AppendNewToFile(logPath);
    var log = File.ReadAllText(logPath);
    Assert(log.Contains("startup host_ready") &&
           log.Contains("(+"), "delta log mein ho: " + log);
    AssertEq(1, log.Split("startup splash_shown").Length - 1);
    Assert(log.Contains("startup prebuild_done"),
        "window ke baad wala kaam bhi log mein");

    // Deferred tartib pin: refresh foran baad, prebuild dair se
    // saans le kar, update/security sab se baad.
    Assert(UiLayout.DeferredRefreshDelayMs < 500);
    // v0.9.6: prebuild jaldi tayyar (900+150), window phir
    // bhi pehle — prebuild window nazar aane ke baad hai.
    Assert(UiLayout.PrebuildStartDelayMs is >= 500 and <= 1000);
    Assert(UiLayout.PrebuildIntervalMs is >= 100 and <= 200);
    Assert(UiLayout.UpdateCheckDelayMs >
           UiLayout.PrebuildStartDelayMs);
    Assert(UiLayout.SecurityRefreshDelayMs >
           UiLayout.PrebuildStartDelayMs);

    // No-op store update disk par dobara nahi likhta (har launch
    // shell seed file rewrite karta tha).
    var storePath = Path.Combine(TempDir("store093"), "s.bin");
    var store = new ProtectedJsonStore<ShellStoreDocument>(
        storePath);
    store.Update(doc => doc.Chats.Add(new ShellChat
    {
        ChatId = "main", Name = "Main Chat", IsMain = true,
    }));
    var written = File.GetLastWriteTimeUtc(storePath);
    var size = new FileInfo(storePath).Length;
    Thread.Sleep(60);
    store.Update(_ => { });
    AssertEq(written, File.GetLastWriteTimeUtc(storePath));
    AssertEq(size, new FileInfo(storePath).Length);

    // Source pin: Load mein bhaari kaam nahi, RSA keygen har
    // launch nahi, ReadyToRun on.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var root = dir!.FullName;
    var main = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "MainForm.cs"));
    var load = main[main.IndexOf("private void LoadSafely()")..];
    load = load[..load.IndexOf("private void WireFormClosing()")];
    Assert(load.Contains("DeferredRefreshDelayMs") &&
           load.Contains("PrebuildStartDelayMs") == false,
        "refresh deferred ho");
    Assert(load.Contains("DelayedAsync") &&
           load.Contains("UpdateCheckDelayMs") &&
           load.Contains("SecurityRefreshDelayMs"),
        "update/security check window ke baad");
    Assert(main.Contains("deferred_refresh_done") &&
           main.Contains("prebuild_done"),
        "deferred waqt startup.log mein");
    var host = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "AgentHost.cs"));
    var identity = host[
        host.IndexOf("private DeviceIdentity LoadOrCreateIdentity")..];
    Assert(identity.IndexOf("ImportPkcs8PrivateKey") >= 0 &&
           identity.IndexOf("ImportPkcs8PrivateKey") <
           identity.IndexOf("var rsa = RSA.Create(2048)"),
        "stored key pehle import, keygen sirf nayi pehchan par");
    Assert(host.Contains("host_settings_done") &&
           host.Contains("host_shell_done") &&
           host.Contains("host_dispatcher_done"),
        "host ke har hisse ka waqt log mein");
    var csproj = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "PcAgent.App.csproj"));
    Assert(csproj.Contains("<PublishReadyToRun>true"),
        "ReadyToRun on ho");
});

Test("startup: splash pehle, lazy pages, relay boot-check se pehle", () =>
{
    // Code structure pin: UI show se pehle koi blocking network/
    // bhaari kaam nahi. Repo root VERSION file se dhoondho.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var root = dir!.FullName;
    var program = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "Program.cs"));
    Assert(program.IndexOf("splash.Show()") >= 0 &&
           program.IndexOf("splash.Show()") <
           program.IndexOf("new AgentHost("),
        "splash host se pehle nazar aaye");
    Assert(program.Contains("PcAgent-ShowWindow"),
        "doosri click par maujooda window saamne");
    Assert(program.Contains("startup.log"), "timing log likha jaye");
    var mainForm = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "MainForm.cs"));
    // v0.9.3: fresh open par sirf Chats banta hai; Home +
    // Settings modal + baaki pages lazy/prebuild mein hain.
    var ctor = mainForm[
        mainForm.IndexOf("public MainForm(AgentHost")..];
    ctor = ctor[..ctor.IndexOf("Resize +=")];
    Assert(ctor.Contains("TryEnsureSection(\"chats\""),
        "fresh open par Chats");
    Assert(!ctor.Contains("BuildSettingsModal()"),
        "settings modal window se pehle nahi banta");
    Assert(!ctor.Contains("BuildHome()") &&
           !ctor.Contains("BuildKhyal()") &&
           !ctor.Contains("BuildIjazat()") &&
           !ctor.Contains("BuildLog()"),
        "startup par sirf Chats, baaki lazy");
    var host = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "AgentHost.cs"));
    var boot = host[host.IndexOf("BootCheckThenStartAsync")..];
    Assert(boot.IndexOf("Relay.Start()") >= 0 &&
           boot.IndexOf("Relay.Start()") <
           boot.IndexOf("Health.BootCheckAsync"),
        "relay health check ka intezar na kare");
});

// ---------- run ----------


// ---------- v0.5.1 complete video-analysis fix round ----------

Test("ui v0.5.1: sidebar 11 items bina scroll fit 1080p har scaling", () =>
{
    // User video: 1920x1080 150% par nav scroll, Activity Log STOP
    // button se kata/overlap. Ab har scaling par sab fit.
    foreach (var (heightPx, scale) in new[]
             { (1040, 1.0), (1040, 1.25), (1016, 1.5), (1040, 1.75),
               (900, 1.25), (860, 1.5) })
    {
        var fit = UiLayout.SidebarFit(heightPx, scale, itemCount: 11);
        Assert(fit.AllFit,
            $"sidebar fit {heightPx}px @{scale}: nav {fit.NavItemHeight}");
        Assert(fit.NavItemHeight >= 30,
            $"nav item parhna asaan {heightPx}@{scale}");
        // Nav text (10.5pt) item height ke andar.
        Assert(fit.NavItemHeight * scale >=
            UiLayout.MinTextHeightPx(10.5, scale),
            $"nav text fit @{scale}");
        // STOP/ON alag saaf jagah, bottom ke andar.
        // v0.8.1: tang height par STOP/ON thore chhote taake
        // nav bina scroll fit ho; phir bhi saaf bare button.
        Assert(fit.StopHeight >= 44 && fit.ReenableHeight >= 40);
        Assert(fit.StopHeight + 6 + fit.ReenableHeight +
            (fit.HintHeight > 0 ? 6 + fit.HintHeight : 0) +
            (fit.ProfileHeight > 0 ? 6 + fit.ProfileHeight : 0) +
            8 <= fit.BottomHeight, "bottom fit");
    }
    // Compact (icon-only) mein hint nahi, phir bhi fit.
    Assert(UiLayout.SidebarFit(1016, 1.5, 11, compact: true).AllFit);
});

Test("ui v0.5.1: har page card/tile/header height math 150% par", () =>
{
    // Har page ke card heading+subtitle, hero, tiles — 150% par
    // scaled height font min-height se kam nahi (kata nahi).
    foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75 })
    {
        Assert(UiLayout.CardHeaderHeight * scale >=
            UiLayout.MinTextHeightPx(14, scale) +
            UiLayout.MinTextHeightPx(9.5, scale),
            $"card header @{scale}");
        Assert(UiLayout.CardHeaderNoSubHeight * scale >=
            UiLayout.MinTextHeightPx(14, scale), $"card no-sub @{scale}");
        Assert(UiLayout.PageHeroHeight * scale >=
            10 * scale + UiLayout.MinTextHeightPx(16, scale) +
            UiLayout.MinTextHeightPx(10, scale),
            $"page hero @{scale}");
        Assert(UiLayout.StatusTileHeight * scale >=
            10 * scale + UiLayout.MinTextHeightPx(8.5, scale) +
            UiLayout.MinTextHeightPx(13, scale),
            $"status tile @{scale}");
        Assert(UiLayout.CareTileHeight * scale >=
            UiLayout.TileTextTop * scale +
            UiLayout.MinTextHeightPx(13, scale, lines: 2) +
            UiLayout.MinTextHeightPx(9.5, scale,
                lines: UiLayout.TileDetailLines) +
            UiLayout.MinTextHeightPx(9.5, scale, lines: 2) +
            16 * scale, $"care tile @{scale}");
        Assert(UiLayout.HeaderHeight * scale >=
            UiLayout.HeaderPillHeight * scale + 14 * scale,
            $"header @{scale}");
        Assert(UiLayout.CareScoreHeight * scale >=
            UiLayout.MinTextHeightPx(27, scale), $"care score @{scale}");
        Assert(UiLayout.InputHeight * scale >=
            UiLayout.MinTextHeightPx(11, scale), $"input @{scale}");
        Assert(UiLayout.ListItemHeight * scale >=
            UiLayout.MinTextHeightPx(10.5, scale), $"list row @{scale}");
    }
    // Tile value khali/"—" kabhi nahi, saaf "Maloom nahi".
    AssertEq("Maloom nahi", UiLayout.TileValueOrUnknown(null));
    AssertEq("Maloom nahi", UiLayout.TileValueOrUnknown(""));
    AssertEq("Maloom nahi", UiLayout.TileValueOrUnknown("—"));
    AssertEq("94/100", UiLayout.TileValueOrUnknown(" 94/100 "));
});

Test("ui v0.5.1: page-switch prebuild tartib mukammal, dohra nahi", () =>
{
    // Click par page banana hi blank/ghost ki jad tha: saaray pages
    // background prebuild tartib mein, har ek sirf ek dafa, Home
    // pehle se bana hota hai is liye list mein nahi.
    var expected = new[]
    {
        "home", "pairing", "login", "health", "khyal", "ijazat",
        "connectors", "security", "kaam", "chats", "settings",
        "log",
    };
    AssertEq(expected.Length, UiLayout.PrebuildOrder.Length);
    Assert(expected.All(id => UiLayout.PrebuildOrder.Contains(id)));
    AssertEq(UiLayout.PrebuildOrder.Length,
        UiLayout.PrebuildOrder.Distinct().Count());
    // v0.9.3: Home window se pehle nahi banta, prebuild mein
    // sab se pehle hai; phir Ijazat/Khyal.
    AssertEq("home", UiLayout.PrebuildOrder[0]);
    AssertEq("ijazat", UiLayout.PrebuildOrder[1]);
    AssertEq("khyal", UiLayout.PrebuildOrder[2]);
});

Test("activity v0.5.1: recent work mein asal kaam ka naam", () =>
{
    AssertEq("CapCut khola",
        PlainActivity.Describe("app.open", true, "CapCut"));
    AssertEq("Video 12 edit karo",
        PlainActivity.Describe("shell.run", true, "Video 12 edit karo"));
    AssertEq("PC par command chalayi",
        PlainActivity.Describe("shell.run", true, null));
    Assert(PlainActivity.Describe("app.open", false, "Chrome")
        .Contains("nahi ho saka"));
    // Duplicate lagataar entries jama, count ke saath.
    var grouped = PlainActivity.GroupConsecutive(new[]
    {
        ("Halat check ki", "10:00", true),
        ("Halat check ki", "10:01", true),
        ("CapCut khola", "10:02", true),
        ("Halat check ki", "10:03", true),
    });
    AssertEq(3, grouped.Count);
    AssertEq(2, grouped[0].Count);
    AssertEq("Halat check ki  (×2)",
        PlainActivity.WithCount(grouped[0].Text, grouped[0].Count));
});

TestAsync("activity v0.5.1: label log mein mehfooz, script kabhi nahi",
    async () =>
{
    var logPath = Path.Combine(TempDir("label"), "activity.jsonl");
    var log = new ActivityLog(logPath);
    var (dispatcher, _, _) = MakeDispatcher(log: log);
    await dispatcher.DispatchAsync(CommandObj.Create("app.open",
        new { target = "CapCut" }));
    await dispatcher.DispatchAsync(CommandObj.Create("shell.run",
        new { shell = "powershell", script = "echo SECRET123" }));
    var content = File.ReadAllText(logPath);
    Assert(content.Contains("CapCut"), content);
    Assert(!content.Contains("SECRET123"), "script log mein nahi");
    var recent = log.RecentWork(5);
    Assert(recent.Any(r => r.PlainText == "CapCut khola"),
        string.Join(";", recent.Select(r => r.PlainText)));
    // Fast tail: bari file mein bhi aakhri lines sahi.
    for (var i = 0; i < 500; i++)
        log.Append("id" + i, "status.ping", true, null, 1);
    var tail = log.ReadTail(5);
    AssertEq(5, tail.Length);
    Assert(tail[^1].Contains("id499"), tail[^1]);
});

Test("security v0.5.1: alerts Roman Urdu khulasa, duplicate jama", () =>
{
    var monitor = new SecurityMonitor(new SecurityLog(null));
    monitor.UnknownDevice("203.0.113.9", "stranger");
    monitor.UnknownDevice("203.0.113.9", "stranger");
    monitor.FailedPairing("198.51.100.7", "raw english detail here");
    var lines = SecurityAlertSummary.Lines(monitor.Recent(10));
    AssertEq(2, lines.Count);
    Assert(lines.Any(l => l.Contains("Anjaan device") &&
        l.Contains("(×2)") && l.Contains("203.0.113.9")),
        string.Join(";", lines));
    Assert(lines.All(l => !l.Contains("raw english")),
        "raw English detail UI mein nahi");
    Assert(lines.All(l => !l.Contains("unknown_device") &&
        !l.Contains("failed_pairing")), "category code UI mein nahi");
});

Test("shell v0.5.1: purani health seed maujooda rule se badli", () =>
{
    var dir = TempDir("shellseed");
    var store = new ProtectedJsonStore<ShellStoreDocument>(
        Path.Combine(dir, "shell.json"));
    // Purani seed wali halat bana kar manager kholo (migration).
    store.Save(new ShellStoreDocument
    {
        Memory = new List<ShellMemoryEntry>
        {
            new()
            {
                Key = "health_alerts",
                Value = "Serious kharabi par 3 alerts, jawab na mile " +
                    "to mehfooz auto-shutdown; boot par pehle problem " +
                    "solve, phir resume",
            },
            new() { Key = "meri_marzii", Value = "user ki apni value" },
        },
    });
    var shell = new ShellManager(store, dir);
    var memory = shell.ListMemory();
    var health = memory.First(m => m.Key == "health_alerts").Value;
    Assert(health.Contains("bohat bade khatray"), health);
    Assert(!health.Contains("Serious kharabi"), health);
    Assert(memory.Any(m => m.Key == "login_rule" &&
        m.Value.Contains("Gmail+password")), "login rule seed");
    AssertEq("user ki apni value",
        memory.First(m => m.Key == "meri_marzii").Value);
});


// ---------- v0.5.2 urgent startup crash fix ----------

Test("startup v0.5.2: crash ke baad safe mode, saaf launch ke baad aam", () =>
{
    var dir = TempDir("startup-guard");
    var guard = new StartupGuard(dir);
    // Pehli launch aam, window nazar aayi, saaf band.
    Assert(!guard.BeginLaunch().SafeMode);
    guard.MarkWindowShown();
    guard.MarkCleanExit();
    Assert(!guard.BeginLaunch().SafeMode,
        "saaf exit ke baad safe mode nahi");
    guard.MarkWindowShown();
    // Crash record: agli launch safe mode, chahe saaf band bhi ho.
    guard.RecordCrash(new InvalidOperationException("boom"), "prebuild");
    guard.MarkCleanExit();
    var safe = guard.BeginLaunch();
    Assert(safe.SafeMode, "crash ke baad safe mode: " + safe.Reason);
    // Safe launch window tak pohonch jaye aur saaf band ho to
    // agli launch phir aam.
    guard.MarkWindowShown();
    guard.MarkCleanExit();
    Assert(!guard.BeginLaunch().SafeMode,
        "safe launch saaf ho to agli aam");
    guard.MarkCleanExit();
    // Window nazar aane se pehle band (icon aaya, hat gaya):
    // agli launch safe mode.
    Assert(!guard.BeginLaunch().SafeMode);
    Assert(guard.BeginLaunch().SafeMode,
        "window se pehle band = safe mode");
    guard.MarkWindowShown();
    guard.MarkCleanExit();
    // Force safe mode (dobara kholne wala button).
    Assert(guard.BeginLaunch(forceSafeMode: true).SafeMode);
    guard.MarkWindowShown();
    guard.MarkCleanExit();
    // Logs: crash dono files mein.
    var crashLog = File.ReadAllText(guard.CrashLogPath);
    var startupLog = File.ReadAllText(guard.StartupLogPath);
    Assert(crashLog.Contains("phase=prebuild") &&
           crashLog.Contains("boom"), crashLog);
    Assert(startupLog.Contains("safeMode=True"), startupLog);
});

Test("startup v0.5.2: TryRun exception app na giraye, policy band", () =>
{
    var dir = TempDir("startup-tryrun");
    var guard = new StartupGuard(dir);
    guard.BeginLaunch();
    var ran = false;
    Assert(guard.TryRun(() => ran = true, "ok") && ran);
    string? errorPhase = null;
    Assert(!guard.TryRun(
        () => throw new InvalidOperationException("page fail"),
        "prebuild:ijazat",
        onError: (_, phase) => errorPhase = phase,
        safeModeNextLaunch: true));
    AssertEq("prebuild:ijazat", errorPhase);
    guard.MarkWindowShown();
    guard.MarkCleanExit();
    Assert(guard.BeginLaunch().SafeMode,
        "page fail ke baad agli launch safe");
    guard.MarkWindowShown();
    guard.MarkCleanExit();
    // Safe mode policy: prebuild/care/health/security band,
    // magar update check chalta hai (v0.14.2 banner jad).
    var safe = StartupSafeModePolicy.For(true);
    Assert(!safe.PrebuildPages && !safe.RunCare && !safe.RunHealth &&
           !safe.RefreshSecurity && safe.CheckUpdate);
    var normal = StartupSafeModePolicy.For(false);
    Assert(normal.PrebuildPages && normal.RunCare &&
           normal.RunHealth && normal.RefreshSecurity &&
           normal.CheckUpdate);
    // Roman Urdu paigham saaf, dobara kholne ki baat ke saath.
    var msg = StartupGuard.RomanUrduCrashMessage(
        "startup", appStillRunning: false);
    Assert(msg.Contains("Dobara kholo") &&
           msg.Contains("safe mode") && msg.Contains("crash.log"), msg);
});

Test("startup v0.5.2: global handler, watchdog, prebuild mehfooz", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var root = dir!.FullName;
    var program = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "Program.cs"));
    // Global handlers teeno.
    Assert(program.Contains("Application.ThreadException"),
        "UI thread handler");
    Assert(program.Contains("UnhandledException"),
        "AppDomain handler");
    Assert(program.Contains("UnobservedTaskException"),
        "background task handler");
    Assert(program.Contains("SetUnhandledExceptionMode"),
        "CatchException mode");
    // Splash ke baad window watchdog + dobara kholne ka rasta.
    Assert(program.Contains("window_watchdog"), "watchdog");
    Assert(program.Contains("--restart-after-crash") &&
           program.Contains("--safe-mode"), "safe restart");
    Assert(program.Contains("Dobara kholo"), "dobara button");
    Assert(program.Contains("MarkWindowShown") &&
           program.Contains("MarkCleanExit"), "state nishan");
    // Doosri click: signal + darkhwast yaad (window bani na ho to bhi).
    Assert(program.Contains("PcAgent-ShowWindow") &&
           program.Contains("showRequested"), "doosri click");
    var mainForm = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "MainForm.cs"));
    // Har prebuild page alag mehfooz, fail par rollback + dobara try.
    Assert(mainForm.Contains("TryEnsureSection(prebuiltId"),
        "prebuild mehfooz");
    Assert(mainForm.Contains("safeModeNextLaunch: true"),
        "page fail par agli launch safe");
    Assert(mainForm.Contains("StartupSafeModePolicy.For(_host.SafeMode)"),
        "safe mode mein prebuild/update/security band");
    Assert(mainForm.Contains("ShowInTaskbar = true") &&
           mainForm.Contains("TopMost = true"),
        "tray se window lazmi saamne");
    var host = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "AgentHost.cs"));
    Assert(host.Contains("if (SafeMode)") &&
           host.Contains("if (!SafeMode)"),
        "safe mode mein care/health band");
});

// ---------- v0.5.3 startup asal wajah fix ----------

Test("startup v0.5.3: kharab settings/login/activity par bhi khule, .bak mehfooz", () =>
{
    var dir = TempDir("startup-corrupt");
    // Kharab settings.json -> default + .bak (delete nahi).
    var settingsPath = Path.Combine(dir, "settings.json");
    File.WriteAllText(settingsPath, "{ yah json nahi hai !!!");
    var settings = AgentSettings.Load(settingsPath);
    Assert(settings.StartWithWindows, "default settings se khula");
    Assert(!File.Exists(settingsPath), "kharab file hati");
    Assert(Directory.GetFiles(dir, "settings.json.bak-*").Length == 1,
        ".bak mehfooz hai");
    Assert(settings.Save(settingsPath), "nayi settings save");
    // Kharab login.bin + DPAPI unprotect fail -> quarantine,
    // IsConfigured false (dobara setup), crash nahi.
    var loginPath = Path.Combine(dir, "login.bin");
    File.WriteAllBytes(loginPath, new byte[] { 1, 2, 3, 4 });
    var loginStore = new ProtectedJsonStore<LoginCredentialDocument>(
        loginPath,
        protect: b => b,
        unprotect: _ => throw new InvalidOperationException(
            "DPAPI unprotect failed"));
    var login = new LoginService(loginStore);
    Assert(!login.IsConfigured, "login dobara setup mangega");
    Assert(loginStore.QuarantinedPath is not null &&
           File.Exists(loginStore.QuarantinedPath),
        "login .bak mehfooz");
    // DPAPI protect fail par setup saaf mana, jhooti kamyabi nahi.
    var failStore = new ProtectedJsonStore<LoginCredentialDocument>(
        Path.Combine(dir, "login2.bin"),
        protect: _ => throw new InvalidOperationException(
            "DPAPI protect failed"),
        unprotect: b => b);
    var failLogin = new LoginService(failStore);
    var setup = failLogin.SetupLocal("aamir@gmail.com",
        "password123", "password123");
    Assert(!setup.Ok && setup.ErrorCode == "login_save_failed",
        "save fail par saaf mana: " + setup.Message);
    // Kharab activity/security lines: parhna crash na kare.
    var activityPath = Path.Combine(dir, "activity.jsonl");
    File.WriteAllText(activityPath,
        "kharab line\n{\"timeUtc\":\"x\"}\n");
    var activity = new ActivityLog(activityPath);
    Assert(activity.RecentWork(5).Count >= 0, "activity parha gaya");
    var securityPath = Path.Combine(dir, "security.jsonl");
    File.WriteAllText(securityPath, "kharab\n{\"bad\":\n");
    var security = new SecurityLog(securityPath);
    Assert(security is not null, "security kharab lines par bhi bana");
    // Settings save disk fail (path ek file hai) -> false, throw nahi.
    var blocker = Path.Combine(dir, "blocker");
    File.WriteAllText(blocker, "x");
    Assert(!settings.Save(Path.Combine(blocker, "settings.json")),
        "save fail par false");
});

Test("startup v0.5.3: step log aakhri step, crash wajah line secret baghair", () =>
{
    var dir = TempDir("startup-steps");
    var guard = new StartupGuard(dir);
    guard.BeginLaunch();
    guard.Step("host_settings");
    guard.Step("host_identity");
    guard.Step("form_create");
    AssertEq("form_create", guard.LastStep);
    var log = File.ReadAllText(guard.StartupLogPath);
    Assert(log.Contains("step host_settings") &&
           log.Contains("step form_create"), log);
    var detail = StartupGuard.CrashDetailLine(
        new InvalidOperationException(
            "fail kingaamir022@gmail.com token " +
            "abcdefghijklmnopqrstuvwxyz0123456789 " +
            @"C:\Users\SR\AppData\PcAgent"),
        "host_identity");
    Assert(detail.Contains("step=host_identity") &&
           detail.Contains("InvalidOperationException"), detail);
    Assert(!detail.Contains("kingaamir022") &&
           !detail.Contains("abcdefghijklmnopqrstuvwxyz") &&
           !detail.Contains("SR"), "secret/email/path nahi: " + detail);
    var msg = StartupGuard.RomanUrduCrashMessage(
        "startup", appStillRunning: false, detail);
    Assert(msg.Contains("Wajah:") && msg.Contains("Dobara kholo"),
        msg);
});

Test("startup v0.5.3: restart fail par dialog wahin, har step mehfooz", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var root = dir!.FullName;
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { root }.Concat(parts)
            .ToArray()));
    var program = Read("src", "PcAgent.App", "Program.cs");
    // Restart fail = dialog loop, khamoshi nahi; mutex ruki copy
    // bhi paigham dikhaye.
    Assert(program.Contains("CrashDialogWithRestart"),
        "restart dialog loop");
    Assert(program.Contains("restart_mutex_wait") &&
           program.Contains("ShowStandaloneCrashDialog"),
        "ruki copy ka paigham");
    Assert(program.Contains("CrashDetailLine"),
        "dialog mein asal wajah");
    Assert(program.Contains("guard.Step(\"host_create\")") &&
           program.Contains("guard.Step(\"form_create\")") &&
           program.Contains("guard.Step(\"window_run\")"),
        "program steps log");
    var host = Read("src", "PcAgent.App", "AgentHost.cs");
    foreach (var step in new[] { "host_settings", "host_identity",
                 "host_pairing_secret", "host_logs", "host_login",
                 "host_stores", "host_shell", "host_health_care",
                 "host_dispatcher", "host_ready", "relay_start",
                 "loopback_start" })
        Assert(host.Contains($"Step(\"{step}\")"), "host step " + step);
    Assert(host.Contains("LoadProtectedOrQuarantine"),
        "DPAPI kharab file .bak");
    var mainForm = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(mainForm.Contains("build_home") &&
           mainForm.Contains("try { Icon = Logo.CreateIcon(64); }"),
        "home/icon fallback, window lazmi");
    var theme = Read("src", "PcAgent.App", "Theme.cs");
    Assert(theme.Contains("GenericSansSerif"), "font fallback");
});


Test("audit v0.5.3: store lock quarantine nahi, save fail cache jhoota nahi", () =>
{
    var dir = TempDir("audit-store");
    var path = Path.Combine(dir, "login.bin");
    var good = new ProtectedJsonStore<LoginCredentialDocument>(path);
    Assert(good.Save(new LoginCredentialDocument
        { Email = "aamir@gmail.com" }));
    // File lock (AV scan jaisa): quarantine NAHI, data mehfooz.
    using (var locked = new FileStream(path, FileMode.Open,
               FileAccess.Read, FileShare.None))
    {
        var store = new ProtectedJsonStore<LoginCredentialDocument>(
            path);
        var doc = store.Load();
        Assert(store.QuarantinedPath is null,
            "lock par quarantine nahi");
    }
    Assert(File.Exists(path), "asal file wahin hai");
    // Save fail: cache mein naya data nahi aata.
    var fail = new ProtectedJsonStore<LoginCredentialDocument>(
        Path.Combine(dir, "x.bin"),
        protect: _ => throw new InvalidOperationException("dpapi"),
        unprotect: b => b);
    Assert(!fail.Save(new LoginCredentialDocument
        { Email = "aamir@gmail.com" }));
    AssertEq("", fail.Load().Email);
});

Test("audit v0.5.3: settings null entry STOP na khole, schedule/workspace mehfooz", () =>
{
    var dir = TempDir("audit-settings");
    var path = Path.Combine(dir, "settings.json");
    File.WriteAllText(path,
        "{\"emergencyStopped\":true,\"customPermissions\":[null]," +
        "\"customForbidden\":[null]}");
    var settings = AgentSettings.Load(path);
    Assert(settings.EmergencyStopped,
        "null entry par STOP barqarar");
    Assert(File.Exists(path), "settings quarantine nahi hui");
    // Kharab schedule: infinite loop/crash nahi.
    var shell = new ShellManager(
        new ProtectedJsonStore<ShellStoreDocument>(
            Path.Combine(dir, "shell.bin")), dir);
    var next = shell.ComputeNextRun(new ShellSchedule
    {
        Kind = "weekly", TimePkt = "25:99", DayOfWeek = 99,
    }, DateTimeOffset.UtcNow);
    Assert(next > DateTimeOffset.UtcNow.AddDays(-1), "next run mila");
    var interval = shell.ComputeNextRun(new ShellSchedule
    {
        Kind = "interval", IntervalMinutes = -5,
    }, DateTimeOffset.UtcNow);
    Assert(interval > DateTimeOffset.UtcNow, "interval clamp");
    // Workspace traversal band.
    var ws = new WorkspaceManager(
        new ProtectedJsonStore<WorkspaceStoreDocument>(
            Path.Combine(dir, "ws.bin")), dir);
    var folder = ws.FolderPath(new WorkspaceRecord
    {
        WorkspaceId = "x", FolderName = "../../bahir",
    });
    Assert(folder.StartsWith(Path.Combine(dir, "workspaces")),
        folder);
    // Replay extreme ts crash nahi.
    var replay = new ReplayCache();
    AssertEq("stale_timestamp",
        replay.TryAccept("id", long.MaxValue));
    // Kharab date crash nahi.
    AssertEq("maloom nahi", PktTime.FormatSafe("kharab-date"));
    AssertEq("maloom nahi", PktTime.FormatSafe(null));
});

Test("audit v0.5.3: tray order, save-settings built-only, relay/loopback hadd", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { root }.Concat(parts)
            .ToArray()));
    var mainForm = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(mainForm.Contains("NotifyIcon? _tray") &&
           mainForm.Contains("if (_tray is not null)") &&
           mainForm.Contains("if (_tray.Text != trayText)"),
        "tray null crash fix (asal startup wajah)");
    Assert(mainForm.Contains("_sections.ContainsKey(\"settings\")") &&
           mainForm.Contains("_sections.ContainsKey(\"health\")"),
        "save sirf bane page ki values");
    Assert(mainForm.Contains("new Bitmap(decoded)"),
        "screenshot stream dispose fix");
    Assert(mainForm.Contains("CloseReason.WindowsShutDown"),
        "windows shutdown par cancel nahi");
    var relay = Read("src", "PcAgent.App", "RelayClient.cs");
    Assert(relay.Contains("RelayReconnect.ConnectTimeoutMs") &&
           relay.Contains("timeoutSec") &&
           relay.Contains("_queuedCommands"),
        "relay connect/send hadd + queue hadd");
    var loopback = Read("src", "PcAgent.App", "LoopbackServer.cs");
    Assert(loopback.Contains("StartWithRetryAsync") &&
           loopback.Contains("_handlers"),
        "loopback retry + handler hadd");
    var host = Read("src", "PcAgent.App", "AgentHost.cs");
    var downloader = Read("src", "PcAgent.Core",
        "UpdateDownload.cs");
    Assert(host.Contains("Task.WhenAny(boot") &&
           downloader.Contains("head[0] != (byte)'M'"),
        "boot deadline + installer MZ check (v0.9.8 Core)");
});


// ---------- v0.6.0 rendering architecture ----------
Test("render v0.6.0: host mein sirf ek page, atomic switch har page par", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    var mainForm = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.App", "MainForm.cs"));
    // Page bante waqt host mein NAHI jata (cache mein rehta hai).
    var newSection = mainForm[
        mainForm.IndexOf("private (Panel Page, TableLayoutPanel Stack) NewSection")..];
    newSection = newSection[..newSection.IndexOf("private static IEnumerable<Control> AllControls")];
    Assert(!newSection.Contains("_sectionHost.Controls.Add(page)"),
        "NewSection page ko host mein na dalay");
    Assert(newSection.Contains("_sections[id] = page"),
        "page cache mein mehfooz ho");
    // Switch: ek SuspendLayout mein nav+header+remove+add,
    // beech mein koi RefreshUi/paint nahi.
    var show = mainForm[mainForm.IndexOf("private void ShowSection")..];
    show = show[..show.IndexOf("Dynamic host saaf karo")];
    Assert(show.Contains("_sectionHost.SuspendLayout()") &&
           show.Contains("_header.SuspendLayout()") &&
           show.Contains("_sidebar.SuspendLayout()"),
        "switch ek SuspendLayout mein ho");
    Assert(show.Contains("_sectionHost.Controls.Remove(old)") &&
           show.Contains("_sectionHost.Controls.Add(shown)"),
        "purana remove, naya add — host mein sirf ek page");
    Assert(show.Contains("_sectionTitle.Text") &&
           show.Contains("_sectionSubtitle.Text"),
        "header title/subtitle switch ke andar atomic badlein");
    Assert(!show.Contains("RefreshUi("),
        "switch ke dauran bhaari refresh na ho");
    Assert(show.Contains("QueueDeferredRefresh()"),
        "data refresh switch ke baad deferred ho");
    Assert(show.Contains("_pendingSection"),
        "tez click par aakhri page jeetay, aadha switch na rahe");
    Assert(show.Contains("_scrollPositions"),
        "cache page ki scroll jagah yaad rahe");
    // Har page (prebuild walay 12, Home samet v0.9.3) switch
    // ke liye tayyar: nav mein hai aur banne ka rasta hai.
    var allIds = UiLayout.PrebuildOrder.ToArray();
    AssertEq(12, allIds.Length);
    foreach (var id in allIds)
    {
        Assert(mainForm.Contains($"(\"{id}\","),
            $"nav mein {id} ho");
        Assert(mainForm.Contains($"case \"{id}\":"),
            $"{id} banne ka rasta ho");
    }
});

Test("render v0.6.0: scroll composited, custom control opaque", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    var theme = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.App", "Theme.cs"));
    // Scroll walay dono panel WS_EX_COMPOSITED.
    AssertEq(2, theme.Split("0x02000000").Length - 1);
    Assert(theme.Contains("WS_EX_COMPOSITED"),
        "composited scroll panel");
    // Har custom control Opaque + apna background khud bharta hai.
    var opaque = theme.Split("ControlStyles.Opaque").Length - 1;
    Assert(opaque >= 14, $"opaque custom controls: {opaque}");
    Assert(!theme.Contains("BackColor = Color.Transparent"),
        "custom control ka BackColor transparent na ho");
    // MainForm mein transparent sirf sidebar/hero gradient ke
    // upar walay label reh gaye hain, scroll content nahi.
    var mainForm = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.App", "MainForm.cs"));
    var transparent = mainForm.Split("Color.Transparent").Length - 1;
    Assert(transparent <= 12,
        $"transparent container sirf gradient par: {transparent}");
    Assert(mainForm.Contains("BackColor = Theme.CardBg") &&
           mainForm.Contains("BackColor = Theme.ContentBg"),
        "card/page container opaque hon");
});

Test("render v0.6.0: refresh sirf tabdeeli par, switch mein band", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    var mainForm = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.App", "MainForm.cs"));
    var theme = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.App", "Theme.cs"));
    // Switch ke dauran refresh band, baad mein deferred.
    Assert(mainForm.Contains("if (_switching)") &&
           mainForm.Contains("_refreshPending = true"),
        "switch ke dauran refresh ruke");
    // Event refresh jama (coalesce), har event alag rebuild na kare.
    Assert(mainForm.Contains("RequestRefreshUi") &&
           mainForm.Contains("_refreshQueued"),
        "event refresh coalesce ho");
    // Change-only setters har jagah.
    Assert(mainForm.Contains("private static void SetText") &&
           mainForm.Contains("if (label.Text != text)"),
        "label text sirf tabdeeli par");
    Assert(theme.Contains("if (key == _stateKey) return"),
        "chip sirf tabdeeli par paint");
    Assert(theme.Contains("detail == Detail && userAction == UserAction"),
        "tile sirf tabdeeli par paint");
    // Refresh sirf maujooda page ka, saaray pages ka nahi.
    Assert(mainForm.Contains("else if (page == \"khyal\")") &&
           mainForm.Contains("else if (page == \"ijazat\")"),
        "refresh sirf maujooda page tak mehdood");
    // Data prebuild mein tayyar, click par bhaari kaam nahi.
    Assert(mainForm.Contains("RefreshUi(prebuiltId)"),
        "prebuild mein page data pehle se tayyar");
    // DPI badle to cache walay page bhi scale hon.
    Assert(mainForm.Contains("page.Parent != _sectionHost") &&
           mainForm.Contains("ScaleControl(page, ratio)"),
        "cache page DPI scale se peeche na rahe");
});


// ---------- v0.6.1 dictionary tartib (har ek word) ----------

Test("dictionary v0.6.1: English A-Z case-insensitive", () =>
{
    AssertEq("apple,Banana,cherry,Zebra",
        string.Join(",", DictionaryOrder.Sorted(
            new[] { "Zebra", "cherry", "Banana", "apple" })));
    Assert(DictionaryOrder.Compare("apps", "Apps") != 0); // stable tiebreak
    Assert(DictionaryOrder.Compare("Apple", "apple") < 0);
});

Test("dictionary v0.6.1: Roman Urdu naam A-Z", () =>
{
    AssertEq("Apps kholna,Chrome kholo,Files ka kaam,Video editing",
        string.Join(",", DictionaryOrder.Sorted(new[]
        {
            "Video editing", "Files ka kaam", "Chrome kholo",
            "Apps kholna",
        })));
    // Ijazat categories asal labels dictionary tartib mein.
    var labels = PermissionCatalog.AllSorted.Select(c => c.Label).ToList();
    AssertEq(string.Join(",", labels),
        string.Join(",", DictionaryOrder.Sorted(labels)));
    AssertEq("Apps kholna / band karna", labels[0]);
    AssertEq("Video editing", labels[^1]);
    var forb = PermissionCatalog.AlwaysForbiddenSorted
        .Select(f => f.Label).ToList();
    AssertEq(string.Join(",", forb),
        string.Join(",", DictionaryOrder.Sorted(forb)));
});

Test("dictionary v0.6.1: Urdu script haroof-e-tahajji", () =>
{
    // آ، ا، ب، پ، ت، ٹ، ج، چ، د، ر، س، ک، گ، م، ن، و، ہ، ی
    var shuffled = new[]
    {
        "یاد", "کتاب", "آم", "بازار", "چائے", "انار", "پانی",
        "ٹوپی", "جہاز", "دروازہ", "رات", "سال", "گھر", "محبت",
        "نام", "وقت", "ہوا", "تارہ",
    };
    AssertEq("آم,انار,بازار,پانی,تارہ,ٹوپی,جہاز,چائے,دروازہ,رات," +
             "سال,کتاب,گھر,محبت,نام,وقت,ہوا,یاد",
        string.Join(",", DictionaryOrder.Sorted(shuffled)));
    // Airaab tartib nahi badalta.
    Assert(DictionaryOrder.Compare("کِتاب", "کتاب") != 0);
    AssertEq("بازار,کِتاب",
        string.Join(",", DictionaryOrder.Sorted(
            new[] { "کِتاب", "بازار" })));
});

Test("dictionary v0.6.1: number walay naam natural order", () =>
{
    AssertEq("Video 1,Video 2,Video 10,Video 20,Video 100",
        string.Join(",", DictionaryOrder.Sorted(new[]
        {
            "Video 100", "Video 10", "Video 2", "Video 20",
            "Video 1",
        })));
    // Urdu hindsey bhi natural.
    AssertEq("حصہ ۲,حصہ ۱۰",
        string.Join(",", DictionaryOrder.Sorted(
            new[] { "حصہ ۱۰", "حصہ ۲" })));
    AssertEq("2 files,10 files,Apple",
        string.Join(",", DictionaryOrder.Sorted(
            new[] { "Apple", "10 files", "2 files" })));
});

Test("dictionary v0.6.1: mixed list number, English, Urdu", () =>
{
    AssertEq("3 kaam,Apple,Video editing,انار,کتاب",
        string.Join(",", DictionaryOrder.Sorted(new[]
        {
            "کتاب", "Video editing", "انار", "Apple", "3 kaam",
        })));
});

Test("dictionary v0.6.1: har list/option tartib mein", () =>
{
    // Tiles, filters, quick actions: label dictionary order.
    foreach (var labels in new[]
    {
        UiLayout.HealthTiles.Select(t => t.Label),
        UiLayout.CareTiles.Select(t => t.Label),
        UiLayout.SecurityTiles.Select(t => t.Label),
        UiLayout.PairingTiles.Select(t => t.Label),
        UiLayout.LoginTiles.Select(t => t.Label),
        UiLayout.LogFilters.Select(f => f.Label),
        UiLayout.QuickActions.Select(q => q.Label),
    })
    {
        var list = labels.ToList();
        AssertEq(string.Join(",", list),
            string.Join(",", DictionaryOrder.Sorted(list)),
            string.Join(",", list));
    }
    // Custom ijazat/mana payload dictionary tartib mein.
    var settings = new AgentSettings();
    settings.AddCustomPermission("Zebra kaam", "tafseel", true);
    settings.AddCustomPermission("apple kaam", "tafseel", true);
    settings.AddCustomForbidden("Yeh mana", "tafseel", "yeh");
    settings.AddCustomForbidden("Band kaam", "tafseel", "band");
    var payload = System.Text.Json.JsonSerializer.Serialize(
        PermissionCatalog.StatusPayload(settings));
    Assert(payload.IndexOf("apple kaam", StringComparison.Ordinal) <
           payload.IndexOf("Zebra kaam", StringComparison.Ordinal),
        "custom ijazat dictionary tartib");
    Assert(payload.IndexOf("Band kaam", StringComparison.Ordinal) <
           payload.IndexOf("Yeh mana", StringComparison.Ordinal),
        "custom mana dictionary tartib");
});

// ---------- v0.6.2 rabta stability ----------
Test("rabta v0.6.2: pong deadline, ack-resend, replaced par rukna", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { root }.Concat(parts)
            .ToArray()));
    var relay = Read("src", "PcAgent.App", "RelayClient.cs");
    // Pong na mile to mara rabta khud band + reconnect.
    Assert(relay.Contains("case \"pong\"") &&
           relay.Contains("LastInboundTicks") &&
           relay.Contains("RelayReconnect.PingIntervalMs") &&
           relay.Contains("ShouldAbortForSilence"),
        "ping 500ms seq ke saath, probe/abort policy v0.11.1");
    // Result ack tak sambhala, reconnect par dobara.
    Assert(relay.Contains("case \"result_ack\"") &&
           relay.Contains("_unackedResults") &&
           relay.Contains("ResendUnackedAsync"),
        "result ack + resend");
    // Doosri copy jagah le to takrao band, backoff dair chale rabte par.
    Assert(relay.Contains("RelayReconnect.WaitMs") &&
           relay.Contains("RelayReconnect.HealthyResetSeconds"),
        "replaced rukna policy se, backoff reset 15s");
    // Bari reply ko size ke hisaab se waqt, ping queue mein nahi.
    Assert(relay.Contains("tryOnly: true") &&
           relay.Contains("bytes.Length / (64 * 1024) * 2"),
        "send timeout size se, ping tryOnly");
    var os = Read("src", "PcAgent.App", "WindowsOsLayer.cs");
    Assert(os.Contains("500 * 1024"), "screenshot cap 500 KiB");
    var logic = Read("relay", "src", "logic.js");
    Assert(logic.Contains("offlineQueueMs") &&
           logic.Contains("socketStaleMs") &&
           logic.Contains("reply: { type: 'pong', seq }") &&
           logic.Contains("result_ack"),
        "relay queue + stale + pong + ack");
    var controller = Read("controller", "pc_agent.py");
    Assert(controller.Contains("_wait_device_online") &&
           controller.Contains("duplicate_command") &&
           controller.Contains("retries=1"),
        "controller online intezar + duplicate poll");
});

// ---------- v0.6.3 update check 403 ----------
TestAsync("update v0.6.3: 403/429 par release page fallback, headers pin", async () =>
{
    // Headers: GitHub bina User-Agent ke 403 deta hai.
    Assert(UpdateChecker.UserAgentValue.StartsWith("PcAgent/"),
        "User-Agent PcAgent/version");
    AssertEq("application/vnd.github+json", UpdateChecker.ApiAccept);
    AssertEq("2022-11-28", UpdateChecker.ApiVersion);
    AssertEq("application/octet-stream", UpdateChecker.DownloadAccept);
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { root }.Concat(parts)
            .ToArray()));
    var checker = Read("src", "PcAgent.Core", "UpdateChecker.cs");
    Assert(checker.Contains("UserAgent.ParseAdd(UserAgentValue)") &&
           checker.Contains("Accept.ParseAdd(ApiAccept)") &&
           checker.Contains("X-GitHub-Api-Version"),
        "check par UA + Accept + api version");
    var downloader = Read("src", "PcAgent.Core",
        "UpdateDownload.cs");
    Assert(downloader.Contains("UpdateChecker.UserAgentValue") &&
           downloader.Contains("UpdateChecker.DownloadAccept"),
        "download par bhi wahi headers (v0.9.8 Core)");

    // Redirect se version parhna.
    AssertEq("0.6.2", UpdateChecker.VersionFromReleaseLocation(
        "https://github.com/kingaamir022-sketch/pc-agent/releases/tag/v0.6.2"));
    Assert(UpdateChecker.VersionFromReleaseLocation(
        "https://github.com/login") is null, "ghalat jagah null");
    Assert(UpdateChecker.VersionFromReleaseLocation("") is null,
        "khali null");
    AssertEq("https://github.com/kingaamir022-sketch/pc-agent/releases/download/v0.6.2/PC-Agent-0.6.2-Setup.exe",
        UpdateChecker.InstallerUrlFor("0.6.2"));

    // API 403, fallback chal gaya: update mil gaya.
    var got = await new UpdateChecker(
        _ => Task.FromResult((403, "")),
        fallback: _ => Task.FromResult((302,
            "https://github.com/kingaamir022-sketch/pc-agent/releases/tag/v0.6.2")),
        delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.6.1", forceFresh: true);
    AssertEq(UpdateState.UpdateAvailable, got.State);
    AssertEq("0.6.2", got.LatestVersion);
    Assert(got.InstallerUrl!.EndsWith("PC-Agent-0.6.2-Setup.exe"),
        "fallback installer pata");

    // 429 aur fallback bhi band: saaf rate-limit paigham.
    var limited = await new UpdateChecker(
        _ => Task.FromResult((429, "")),
        fallback: _ => Task.FromResult((0, "")),
        delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.6.1", forceFresh: true);
    AssertEq(UpdateState.CheckFailed, limited.State);
    Assert(limited.Message.Contains("rate-limit") &&
           limited.Message.Contains("dobara koshish"),
        "rate-limit saaf paigham");

    // Fallback par wahi version: up-to-date, jhoota update nahi.
    var same = await new UpdateChecker(
        _ => Task.FromResult((403, "")),
        fallback: _ => Task.FromResult((302,
            "https://github.com/kingaamir022-sketch/pc-agent/releases/tag/v0.6.3")),
        delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.6.3", forceFresh: true);
    AssertEq(UpdateState.UpToDate, same.State);
});

// ---------- v0.6.4 speed: gui.batch + fast screenshot ----------
TestAsync("speed v0.6.4: gui.batch ek command, tartib, ek reply, fast screenshot", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var result = await dispatcher.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            task = "CapCut mein video banao",
            actions = new object[]
            {
                new { action = "click", x = 100, y = 200 },
                new { action = "type", text = "Journey" },
                new { action = "hotkey", keys = new[] { "ctrl", "s" } },
                new { action = "wait", ms = 10 },
                new { action = "screenshot" },
            },
        }));
    Assert(result.Ok, result.Error?.Code + " " + result.Error?.Message);
    var data = result.Data!.AsObject();
    AssertEq(true, data["ok"]!.GetValue<bool>());
    AssertEq(5, data["completed"]!.GetValue<int>());
    AssertEq(5, data["total"]!.GetValue<int>());
    AssertEq(5, data["results"]!.AsArray().Count);
    // Tartib wahi jo bheji thi, ek hi command mein.
    AssertEq("mouse.click,keyboard.type,keyboard.hotkey,screenshot",
        string.Join(",", os.Calls));
    // Batch screenshot default fast: 960 / quality 55.
    AssertEq(960, os.LastScreenshotMaxWidth);
    AssertEq(55, os.LastScreenshotOptions!.Quality);
});

TestAsync("speed v0.6.4: fast screenshot + region, click move+click ek command", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var fast = await dispatcher.DispatchAsync(CommandObj.Create(
        "screen.screenshot", new { fast = true }));
    Assert(fast.Ok);
    AssertEq(960, os.LastScreenshotMaxWidth);
    AssertEq(55, os.LastScreenshotOptions!.Quality);
    var region = await dispatcher.DispatchAsync(CommandObj.Create(
        "screen.screenshot",
        new { fast = true, x = 10, y = 20, width = 400, height = 300 }));
    Assert(region.Ok);
    AssertEq((10, 20, 400, 300), os.LastScreenshotRegion);
    // Aam screenshot pehle jaisa 1280/q70.
    var normal = await dispatcher.DispatchAsync(
        CommandObj.Create("screen.screenshot"));
    Assert(normal.Ok);
    AssertEq(1280, os.LastScreenshotMaxWidth);
    AssertEq(70, os.LastScreenshotOptions!.Quality);
    // mouse.click x/y ke saath move+click ek hi command hai
    // (Windows layer ek hi Send mein move+down+up bhejta hai).
    var click = await dispatcher.DispatchAsync(CommandObj.Create(
        "mouse.click", new { x = 500, y = 600 }));
    Assert(click.Ok);
    AssertEq("mouse.click", os.Calls[^1]);
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var win = File.ReadAllText(Path.Combine(dir!.FullName, "src",
        "PcAgent.App", "WindowsOsLayer.cs"));
    Assert(win.Contains(
        "Send(MouseAt(cx, cy, MouseMoveFlag), MouseAt(cx, cy, down)"),
        "click = move+down+up ek Send");
});

TestAsync("speed v0.6.4: batch har action par Ijazat/policy check", async () =>
{
    // Action 2 ki category OFF: pehla chale, doosra rukay, teesra na chale.
    var settings = new AgentSettings();
    settings.SetPermission("video_editing", false);
    var (dispatcher, os, _) = MakeDispatcher(settings: settings);
    var result = await dispatcher.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            actions = new object[]
            {
                new { action = "click", x = 1, y = 2 },
                new { action = "type", text = "hello",
                      permissionCategory = "video_editing" },
                new { action = "click", x = 3, y = 4 },
            },
        }));
    Assert(!result.Ok, "aadha batch outer fail (v0.9.6): " +
        result.Error?.Code + " " + result.Error?.Message);
    var data = result.Data!.AsObject();
    AssertEq(false, data["ok"]!.GetValue<bool>());
    AssertEq(1, data["completed"]!.GetValue<int>());
    AssertEq(1, data["failedIndex"]!.GetValue<int>());
    AssertEq(ErrorCodes.PermissionOff,
        data["error"]!["code"]!.GetValue<string>());
    AssertEq("mouse.click", string.Join(",", os.Calls));

    // Custom mana-kaam batch ke andar bhi rukta hai.
    var settings2 = new AgentSettings();
    settings2.AddCustomForbidden("Game kholna", "game nahi", "gamekhol");
    var (dispatcher2, os2, _) = MakeDispatcher(settings: settings2);
    var result2 = await dispatcher2.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            actions = new object[]
            {
                new { action = "click", x = 1, y = 2 },
                new { action = "type", text = "gamekhol do" },
            },
        }));
    // Custom mana batch-level par pehle hi rok deta hai (koi action
    // nahi chalta) — per-action check is ke ilawa bhi hai.
    Assert(!result2.Ok &&
        result2.Error!.Code == ErrorCodes.PolicyRefused,
        "custom mana batch se pehle");
    AssertEq(0, os2.Calls.Count);

    // Ghalat action / hadd se zyada actions saaf mana.
    var (dispatcher3, _, _) = MakeDispatcher();
    var bad = await dispatcher3.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            actions = new object[] { new { action = "shell" } },
        }));
    AssertEq(false, bad.Data!.AsObject()["ok"]!.GetValue<bool>());
    var many = await dispatcher3.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            actions = Enumerable.Range(0, 51)
                .Select(_ => new { action = "wait", ms = 0 })
                .ToArray(),
        }));
    Assert(!many.Ok && many.Error!.Code == ErrorCodes.InvalidCommand,
        "51 actions mana");
});

TestAsync("speed v0.6.4: STOP batch ke beech mein baqi rok de", async () =>
{
    var (dispatcher, os, stop) = MakeDispatcher();
    os.OnCall = name => { if (name == "mouse.click") stop.Stop(); };
    var result = await dispatcher.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            actions = new object[]
            {
                new { action = "click", x = 1, y = 2 },
                new { action = "type", text = "hello" },
                new { action = "screenshot" },
            },
        }));
    var data = result.Data!.AsObject();
    AssertEq(false, data["ok"]!.GetValue<bool>());
    AssertEq(1, data["completed"]!.GetValue<int>());
    AssertEq(ErrorCodes.Stopped,
        data["error"]!["code"]!.GetValue<string>());
    AssertEq("mouse.click", string.Join(",", os.Calls));
});

TestAsync("channels v0.7.2: har channel ke alag connectors, mismatch rok, channel folder", async () =>
{
    var dir = TempDir("channels-v072");
    var tasks = MakeTasks(dir);
    var workspaces = MakeWorkspaces(dir);
    var connectors = MakeConnectors(dir);
    var (dispatcher, _, _) = MakeDispatcher(session: LoggedInSession(),
        tasks: tasks, workspaces: workspaces, connectors: connectors);
    var ws = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "Videos" }));
    var wsId = DataString(ws, "workspaceId")!;

    // Bina channel: pipeline/choose/register sab rok.
    var noChannelPipe = await dispatcher.DispatchAsync(
        CommandObj.Create("pipeline.create",
            new { workspaceId = wsId, title = "V" }));
    Assert(!noChannelPipe.Ok &&
        noChannelPipe.Error!.Code == ErrorCodes.ChannelRequired,
        DataJson(noChannelPipe));
    var noChannelChoose = await dispatcher.DispatchAsync(
        CommandObj.Create("connector.choose",
            new { purpose = "script" }));
    Assert(!noChannelChoose.Ok &&
        noChannelChoose.Error!.Code == ErrorCodes.ChannelRequired);
    // Channel banana remote se mana, sirf app se.
    var remoteCreate = await dispatcher.DispatchAsync(
        CommandObj.Create("channel.create",
            new { name = "History Channel" }));
    Assert(!remoteCreate.Ok &&
        remoteCreate.Error!.Code == ErrorCodes.LocalOnly);
    var voiceList = await dispatcher.DispatchAsync(
        CommandObj.Create("channel.list", new { }, origin: "voice"));
    Assert(!voiceList.Ok &&
        voiceList.Error!.Code == ErrorCodes.VoiceRefused);

    // Do channel, dictionary tartib, duplicate mana.
    var history = connectors.CreateChannel("History Channel");
    var quiz = connectors.CreateChannel("Quiz Channel");
    AssertEq("History Channel,Quiz Channel",
        string.Join(",", connectors.ListChannels().Select(c => c.Name)));
    var dupErr = "";
    try { connectors.CreateChannel("history channel"); }
    catch (AgentException ex) { dupErr = ex.Code; }
    AssertEq(ErrorCodes.InvalidCommand, dupErr);
    var emptyErr = "";
    try { connectors.CreateChannel("  "); }
    catch (AgentException ex) { emptyErr = ex.Code; }
    AssertEq(ErrorCodes.InvalidCommand, emptyErr);

    // Har channel ka Claude alag halat/account label.
    connectors.MarkConnected("claude", history, "history@gmail.com");
    var historyCatalog = connectors.CatalogStatus(history);
    var quizCatalog = connectors.CatalogStatus(quiz);
    Assert(historyCatalog.Single(c => c.Platform == "claude").Connected);
    Assert(!quizCatalog.Single(c => c.Platform == "claude").Connected,
        "doosre channel ki halat alag");
    AssertEq("hi***@gmail.com", historyCatalog
        .Single(c => c.Platform == "claude").AccountLabelMasked);
    AssertEq("History Channel", historyCatalog
        .Single(c => c.Platform == "claude").ChannelName);

    // Choose sirf usi channel se: quiz mein Claude connect nahi.
    var quizScript = await dispatcher.DispatchAsync(
        CommandObj.Create("connector.choose",
            new { purpose = "script", channel = "Quiz Channel" }));
    Assert(quizScript.Ok &&
        DataJson(quizScript).Contains("\"connected\":false") &&
        DataJson(quizScript).Contains("Quiz Channel"),
        DataJson(quizScript));
    var histScript = await dispatcher.DispatchAsync(
        CommandObj.Create("connector.choose",
            new { purpose = "script", channel = "History Channel" }));
    Assert(histScript.Ok &&
        DataJson(histScript).Contains("\"connected\":true"),
        DataJson(histScript));
    // Ghalat channel naam = saaf rok, doosra nahi liya jata.
    var wrongName = await dispatcher.DispatchAsync(
        CommandObj.Create("connector.choose",
            new { purpose = "script", channel = "Cooking Channel" }));
    Assert(!wrongName.Ok &&
        wrongName.Error!.Code == ErrorCodes.NotFound);

    // Connector use: doosre channel ka connector manga to rok.
    var historyClaude = connectors.List("claude", history.ChannelId)
        .Single();
    _ = await dispatcher.DispatchAsync(CommandObj.Create(
        "connector.register",
        new { label = "Claude quiz", platform = "claude",
              accountLabel = "quiz@gmail.com",
              loginRoute = "browser-profile",
              allowedTasks = new[] { "script" },
              channel = "Quiz Channel", workspaceId = wsId }));
    var mismatchUse = await dispatcher.DispatchAsync(
        CommandObj.Create("connector.use",
            new { connectorId = historyClaude.ConnectorId,
                  workspaceId = wsId, taskKind = "script",
                  channel = "Quiz Channel" }, approved: true));
    Assert(!mismatchUse.Ok &&
        mismatchUse.Error!.Code == ErrorCodes.ChannelMismatch,
        DataJson(mismatchUse));

    // Pipeline: channel naam task/clips folder mein, folder auto.
    var pipe = await dispatcher.DispatchAsync(CommandObj.Create(
        "pipeline.create",
        new { workspaceId = wsId, channel = "History Channel",
              title = "Video 1", materialSource = "Downloads",
              competitorOrNiche = "history", clipSource = "claude",
              saveDestination = "google-drive" }, approved: true));
    Assert(pipe.Ok, DataJson(pipe));
    Assert(DataJson(pipe).Contains("History Channel"),
        DataJson(pipe));
    var channelFolder = pipe.Data!["channelFolder"]!
        .GetValue<string>();
    var clipsFolder = pipe.Data!["clipsFolder"]!.GetValue<string>();
    Assert(Directory.Exists(channelFolder) &&
           Directory.Exists(clipsFolder), "channel folder auto bana");
    Assert(channelFolder.EndsWith("History Channel") &&
           clipsFolder.Contains(
               Path.Combine("History Channel",
                   pipe.Data!["uploadDate"]!.GetValue<string>(),
                   "clips")),
        channelFolder + " / " + clipsFolder);
    AssertEq("History Channel",
        pipe.Data!["driveChannelFolderName"]!.GetValue<string>());
    var taskId = pipe.Data!["task"]!["taskId"]!.GetValue<string>();
    AssertEq("History Channel", tasks.Get(taskId)!.ChannelName);
    Assert(tasks.Get(taskId)!.Steps[12].Detail
        .Contains("History Channel/" +
            pipe.Data!["uploadDate"]!.GetValue<string>() +
            "/clips"));
    Assert(tasks.Get(taskId)!.Steps[14].Detail
        .Contains("galat channel/tarikh folder"));

    // Task ka channel lazmi: doosra channel param = mismatch rok.
    var taskMismatch = await dispatcher.DispatchAsync(
        CommandObj.Create("connector.choose",
            new { purpose = "script", taskId,
                  channel = "Quiz Channel" }));
    Assert(!taskMismatch.Ok &&
        taskMismatch.Error!.Code == ErrorCodes.ChannelMismatch,
        DataJson(taskMismatch));

    // Galat channel folder mein save rok; sahi folder pass.
    var mgr = tasks;
    void Done(int i, string? source = null, bool? gate = null,
        List<string>? checklist = null, string? output = null) =>
        mgr.Checkpoint(taskId, i, "complete", null, null, null,
            null, source, null, output, checklist, "ok", gate);
    for (int i = 0; i <= 11; i++)
        Done(i, gate: true,
            checklist: i == 5
                ? VideoPipelineTemplate.PolicyChecklistItems.ToList()
                : null);
    var wrongFolderErr = "";
    try
    {
        Done(12, output: Path.Combine(dir, "Quiz Channel", "clips"));
    }
    catch (AgentException ex) { wrongFolderErr = ex.Code; }
    AssertEq(ErrorCodes.ChannelMismatch, wrongFolderErr);
    Done(12, output: clipsFolder);
    Done(13);
    // Destination Drive: galat folder rok, channel folder pass.
    wrongFolderErr = "";
    try
    {
        Done(14, source: "google-drive", gate: true,
            output: "Quiz Channel/video.mp4");
    }
    catch (AgentException ex) { wrongFolderErr = ex.Code; }
    AssertEq(ErrorCodes.ChannelMismatch, wrongFolderErr);
    Done(14, source: "google-drive", gate: true,
        output: "History Channel/" +
            pipe.Data!["uploadDate"]!.GetValue<string>() +
            "/video.mp4");
    Done(15, source: "google-drive",
        output: "History Channel/" +
            pipe.Data!["uploadDate"]!.GetValue<string>() +
            "/video.mp4");
    Assert(tasks.Get(taskId)!.Steps
        .All(st => st.Status == StepStatuses.Done));

    // Rename: connectors par naya naam; delete: sirf usi channel.
    var renamed = connectors.RenameChannel(quiz.ChannelId,
        "Quiz Wala Channel");
    AssertEq("Quiz Wala Channel", connectors
        .List(channelId: quiz.ChannelId).First().ChannelName);
    var (deleted, removed) = connectors.DeleteChannel(quiz.ChannelId);
    Assert(deleted && removed >= 1);
    Assert(connectors.List(channelId: history.ChannelId).Count > 0,
        "doosra channel mehfooz");
    AssertEq("History Channel",
        string.Join(",", connectors.ListChannels().Select(c => c.Name)));
    // Folder naam hisaab pin.
    AssertEq("History Channel",
        ChannelRules.FolderName("History Channel"));
    Assert(ChannelRules.IsPathInChannelFolder(
        @"C:\Videos\History Channel\video.mp4", "History Channel"));
    Assert(!ChannelRules.IsPathInChannelFolder(
        "Quiz Channel/video.mp4", "History Channel"));
});


TestAsync("channels v0.7.3: avatar/search/counts/warning, folder tartib, schedule calendar", async () =>
{
    // Avatar: pehla harf + naam se pakka rang.
    AssertEq("H", ChannelRules.AvatarInitial("History Channel"));
    AssertEq("Q", ChannelRules.AvatarInitial("  quiz wala"));
    AssertEq(ChannelRules.AvatarColorHex("History Channel"),
        ChannelRules.AvatarColorHex("history channel"));
    Assert(ChannelRules.AvatarPalette.Contains(
        ChannelRules.AvatarColorHex("History Channel")));
    // Search.
    Assert(ChannelRules.MatchesSearch("History Channel", "hist"));
    Assert(ChannelRules.MatchesSearch("History Channel", ""));
    Assert(!ChannelRules.MatchesSearch("History Channel", "quiz"));

    // Schedule hisaab: pehli upload aaj+15, production upload-10.
    var today = new DateOnly(2026, 12, 26);
    AssertEq("2027-01-10", ChannelSchedule.DateFolderName(
        ChannelSchedule.FirstUploadDate(today)));
    AssertEq("2026-12-31", ChannelSchedule.DateFolderName(
        ChannelSchedule.ProductionDate(new DateOnly(2027, 1, 10))));
    AssertEq("2027-01-12", ChannelSchedule.DateFolderName(
        ChannelSchedule.NextUploadDate(today,
            new[] { new DateOnly(2027, 1, 10),
                    new DateOnly(2027, 1, 11) })));
    var earlyErr = "";
    try { ChannelSchedule.RequireUploadDate("2027-01-05", today); }
    catch (AgentException ex) { earlyErr = ex.Code; }
    AssertEq(ErrorCodes.InvalidCommand, earlyErr);

    var dir = TempDir("channels-v073");
    var tasks = MakeTasks(dir);
    var workspaces = MakeWorkspaces(dir);
    var connectors = MakeConnectors(dir);
    var (dispatcher, _, _) = MakeDispatcher(
        session: LoggedInSession(), tasks: tasks,
        workspaces: workspaces, connectors: connectors);
    var ws = await dispatcher.DispatchAsync(CommandObj.Create(
        "workspace.create", new { name = "Videos" }));
    var wsId = DataString(ws, "workspaceId")!;

    // 4 channels, dictionary tartib, search filter.
    var history = connectors.CreateChannel("History Channel");
    var quiz = connectors.CreateChannel("Quiz Channel");
    connectors.CreateChannel("Cooking Channel");
    connectors.CreateChannel("Sports Channel");
    AssertEq("Cooking Channel,History Channel,Quiz Channel,Sports Channel",
        string.Join(",", connectors.ListChannels().Select(c => c.Name)));
    AssertEq("Quiz Channel", string.Join(",",
        connectors.SearchChannels("quiz").Select(c => c.Name)));
    connectors.MarkConnected("claude", history, "h@gmail.com");
    connectors.MarkConnected("chatgpt", history, "h@gmail.com");

    // Warning: active History, pipeline Quiz par bina tasdeeq rok.
    var warned = await dispatcher.DispatchAsync(CommandObj.Create(
        "pipeline.create",
        new { workspaceId = wsId, channel = "Quiz Channel",
              title = "Quiz Video 1" }, approved: true));
    Assert(!warned.Ok &&
        warned.Error!.Code == ErrorCodes.ChannelConfirmRequired,
        DataJson(warned));
    Assert(warned.Error.Message.Contains("History Channel") &&
           warned.Error.Message.Contains("Quiz Channel"));
    // Tasdeeq ke baad wahi kaam chale, tarikh auto pehli upload.
    var quizPipe = await dispatcher.DispatchAsync(CommandObj.Create(
        "pipeline.create",
        new { workspaceId = wsId, channel = "Quiz Channel",
              title = "Quiz Video 1", confirmChannel = true },
        approved: true));
    Assert(quizPipe.Ok, DataJson(quizPipe));
    var firstUpload = ChannelSchedule.DateFolderName(
        ChannelSchedule.FirstUploadDate(
            ChannelSchedule.TodayPkt(DateTimeOffset.UtcNow)));
    AssertEq(firstUpload,
        quizPipe.Data!["uploadDate"]!.GetValue<string>());
    AssertEq(ChannelSchedule.DateFolderName(
            ChannelSchedule.ProductionDate(
                ChannelSchedule.FirstUploadDate(
                    ChannelSchedule.TodayPkt(
                        DateTimeOffset.UtcNow)))),
        quizPipe.Data!["productionDate"]!.GetValue<string>());
    // Folder tartib: Channel/tarikh/clips + material jagahen.
    var dateFolder = quizPipe.Data!["dateFolder"]!
        .GetValue<string>();
    Assert(dateFolder.EndsWith(Path.Combine("Quiz Channel",
        firstUpload)), dateFolder);
    Assert(Directory.Exists(Path.Combine(dateFolder, "clips")));
    Assert(quizPipe.Data!["materialPaths"]!["script"]!
        .GetValue<string>().EndsWith("script.txt"));
    AssertEq("Quiz Channel/" + firstUpload,
        quizPipe.Data!["driveDateFolderPath"]!.GetValue<string>());
    // Doosri video usi channel: agli tarikh auto (mix nahi).
    var quizPipe2 = await dispatcher.DispatchAsync(
        CommandObj.Create("pipeline.create",
            new { workspaceId = wsId, channel = "Quiz Channel",
                  title = "Quiz Video 2", confirmChannel = true },
            approved: true));
    Assert(quizPipe2.Ok, DataJson(quizPipe2));
    Assert(quizPipe2.Data!["uploadDate"]!.GetValue<string>() !=
           firstUpload, "ek din ek channel ek video");
    // Baaki channels ki pehli video bhi wahi pehli tarikh —
    // ek production din sab channels ki videos.
    foreach (var name in new[] { "History Channel",
                 "Cooking Channel", "Sports Channel" })
    {
        var pipe = await dispatcher.DispatchAsync(
            CommandObj.Create("pipeline.create",
                new { workspaceId = wsId, channel = name,
                      title = name + " Video 1",
                      confirmChannel = true }, approved: true));
        Assert(pipe.Ok, DataJson(pipe));
        AssertEq(firstUpload,
            pipe.Data!["uploadDate"]!.GetValue<string>());
    }
    // Calendar: pehle din 4 channels, dictionary tartib,
    // tayyar 0 baqi 4; production plan mein bhi 4.
    var calendar = await dispatcher.DispatchAsync(
        CommandObj.Create("channel.calendar", new { }));
    Assert(calendar.Ok, DataJson(calendar));
    var days = calendar.Data!["days"]!.AsArray();
    var firstDay = days.First(d =>
        d!["uploadDate"]!.GetValue<string>() == firstUpload)!;
    AssertEq(4, firstDay["entries"]!.AsArray().Count);
    AssertEq("Cooking Channel,History Channel,Quiz Channel,Sports Channel",
        string.Join(",", firstDay["entries"]!.AsArray().Select(
            e => e!["channelName"]!.GetValue<string>())));
    AssertEq(0, firstDay["readyCount"]!.GetValue<int>());
    AssertEq(4, firstDay["remainingCount"]!.GetValue<int>());
    AssertEq(4, calendar.Data!["productionPlan"]!["entries"]!
        .AsArray().Count);
    // Search payload + counts/avatar channel.list mein.
    var searched = await dispatcher.DispatchAsync(
        CommandObj.Create("channel.list",
            new { search = "hist" }));
    Assert(searched.Ok, DataJson(searched));
    var found = searched.Data!["channels"]!.AsArray();
    AssertEq(1, found.Count);
    AssertEq("H", found[0]!["avatarInitial"]!.GetValue<string>());
    AssertEq(2, found[0]!["connectorsConnected"]!.GetValue<int>());
    AssertEq(1, found[0]!["videoCount"]!.GetValue<int>());
    // Har channel ki apni voice: History ElevenLabs paid,
    // Quiz AnyVoiceLab free apni voice naam ke saath.
    connectors.SetChannelVoice(history.ChannelId,
        "elevenlabs", "History Voice");
    connectors.SetChannelVoice(quiz.ChannelId,
        "anyvoicelab", "Quiz Voice");
    AssertEq("elevenlabs",
        connectors.GetChannel(history.ChannelId)!.VoicePlatform);
    AssertEq("Quiz Voice",
        connectors.GetChannel(quiz.ChannelId)!.VoiceName);
    var voiceSteps = VideoPipelineTemplate.Steps("", "niche", "",
        "", "Quiz Channel", firstUpload, "anyvoicelab",
        "Quiz Voice");
    var voiceStep = voiceSteps.Single(st =>
        st.CommandType == "pipeline.voice");
    AssertEq("anyvoicelab", voiceStep.Source);
    Assert(voiceStep.Detail.Contains("commercial use mana") &&
           voiceStep.Detail.Contains("Quiz Voice"),
        voiceStep.Detail);
    // Summary counts seedha bhi.
    var summary = connectors.Summaries(tasks.List())
        .Single(x => x.Name == "Quiz Channel");
    AssertEq(2, summary.VideoCount);
    Assert(summary.CountsLine.Contains("2 videos"),
        summary.CountsLine);
    // Folder verify naam+count dono jagah.
    File.WriteAllText(Path.Combine(dateFolder, "video.mp4"), "x");
    var pcCheck = ChannelRules.VerifyLocalFolder(
        Path.GetDirectoryName(dateFolder)!, "Quiz Channel");
    Assert(pcCheck.Verified && pcCheck.NameOk, pcCheck.Note);
    var driveOk = ChannelRules.VerifyDriveFolder(
        "Quiz Channel", "Quiz Channel", 3);
    Assert(driveOk.Verified && driveOk.VideoCount == 3);
    var driveBad = ChannelRules.VerifyDriveFolder(
        "History Channel", "Quiz Channel", 3);
    Assert(!driveBad.Verified);
    // Galat tarikh folder mein save rok.
    var quizTaskId = quizPipe.Data!["task"]!["taskId"]!
        .GetValue<string>();
    for (int i = 0; i <= 11; i++)
        tasks.Checkpoint(quizTaskId, i, "complete", null, null,
            null, null, null, null, null,
            i == 5 ? VideoPipelineTemplate.PolicyChecklistItems
                .ToList() : null, "ok", true);
    var wrongDateErr = "";
    try
    {
        tasks.Checkpoint(quizTaskId, 12, "complete", null, null,
            null, null, null, null,
            "Quiz Channel/2027-02-01/clips", null, "ok", true);
    }
    catch (AgentException ex) { wrongDateErr = ex.Code; }
    AssertEq(ErrorCodes.ChannelMismatch, wrongDateErr);
    Assert(ChannelSchedule.IsPathInChannelDateFolder(
        "Quiz Channel/" + firstUpload + "/video.mp4",
        "Quiz Channel",
        ChannelSchedule.FirstUploadDate(
            ChannelSchedule.TodayPkt(DateTimeOffset.UtcNow))));
});



TestAsync("voice v0.7.4: direct page, script hisse, voice.mp3 save, clips bina voice", async () =>
{
    // Script hisse: 50,000 hadd, tartib wahi, jumla hadd.
    var para = string.Join(" ", Enumerable.Repeat(
        "Yeh ek jumla hai jo script mein hai.", 3000));
    var chunks = DirectVoice.SplitScript(para);
    Assert(chunks.Count >= 2, "lambi script hisso mein");
    Assert(chunks.All(c => c.Length <= DirectVoice.MaxCharacters));
    AssertEq(1, DirectVoice.SplitScript("Chhoti script.").Count);
    AssertEq(0, DirectVoice.SplitScript("").Count);
    Assert(DirectVoice.EstimatedMinutes(50000) is > 59 and < 61);
    AssertEq("Quiz Channel/2027-01-10/voice.mp3",
        DirectVoice.VoiceFileRelativePath("Quiz Channel",
            "2027-01-10"));

    // Plan: button, direct URL, channel/Gmail note, duration.
    var plan = DirectVoice.Plan("Quiz Channel", "qu***@gmail.com",
        "Quiz Voice", para, "2027-01-10");
    AssertEq("Voice Banao — Direct Page", plan.ButtonLabel);
    AssertEq(DirectVoice.Url, plan.Url);
    Assert(plan.AccountNote.Contains("qu***@gmail.com") &&
           plan.AccountNote.Contains("agent password/OTP kabhi"),
        plan.AccountNote);
    Assert(plan.VideoDurationNote.Contains("script ke mutabiq"));
    Assert(plan.ClipsNote.Contains("voice NAHI"));
    Assert(plan.CapCutSteps[1].Contains("voice.mp3") &&
           plan.CapCutSteps[2].Contains("trim/sync"));
    Assert(plan.TermsNote.Contains("commercial use mana"));

    // Commands: channel lazmi, plan + save/verify, rok.
    var dir = TempDir("voice-v074");
    var connectors = MakeConnectors(dir);
    var (dispatcher, _, _) = MakeDispatcher(
        session: LoggedInSession(), connectors: connectors);
    var noChannel = await dispatcher.DispatchAsync(
        CommandObj.Create("voice.directPlan", new { script = "x" }));
    Assert(!noChannel.Ok, DataJson(noChannel));
    var quiz = connectors.CreateChannel("Quiz Channel");
    connectors.MarkConnected("anyvoicelab", quiz, "quiz@gmail.com");
    connectors.SetChannelVoice(quiz.ChannelId, "anyvoicelab",
        "Quiz Voice");
    var planned = await dispatcher.DispatchAsync(
        CommandObj.Create("voice.directPlan",
            new { channel = "Quiz Channel", script = para,
                  uploadDate = "2027-01-10",
                  includeChunks = true }));
    Assert(planned.Ok, DataJson(planned));
    AssertEq(DirectVoice.Url,
        planned.Data!["url"]!.GetValue<string>());
    Assert(planned.Data!["chunkCount"]!.GetValue<int>() >= 2);
    AssertEq(planned.Data!["chunkCount"]!.GetValue<int>(),
        planned.Data!["chunks"]!.AsArray().Count);
    AssertEq("Quiz Channel/2027-01-10/voice.mp3",
        planned.Data!["voiceFileRelativePath"]!
            .GetValue<string>());
    Assert(planned.Data!["accountLabelMasked"]!
        .GetValue<string>().Contains("***"));

    // Voice save: channel/tarikh folder mein voice.mp3.
    var download = Path.Combine(dir, "download.mp3");
    File.WriteAllBytes(download, new byte[] { 1, 2, 3, 4 });
    var root = Path.Combine(dir, "save");
    var saved = await dispatcher.DispatchAsync(
        CommandObj.Create("voice.save",
            new { channel = "Quiz Channel",
                  sourcePath = download,
                  destinationRoot = root,
                  uploadDate = "2027-01-10" }));
    Assert(saved.Ok, DataJson(saved));
    var voicePath = Path.Combine(root, "Quiz Channel",
        "2027-01-10", "voice.mp3");
    Assert(File.Exists(voicePath));
    Assert(saved.Data!["verified"]!.GetValue<bool>());
    // Overwrite bina tasdeeq rok, tasdeeq se chale.
    var again = await dispatcher.DispatchAsync(
        CommandObj.Create("voice.save",
            new { channel = "Quiz Channel",
                  sourcePath = download,
                  destinationRoot = root,
                  uploadDate = "2027-01-10" }));
    Assert(!again.Ok, DataJson(again));
    var overwritten = await dispatcher.DispatchAsync(
        CommandObj.Create("voice.save",
            new { channel = "Quiz Channel",
                  sourcePath = download,
                  destinationRoot = root,
                  uploadDate = "2027-01-10",
                  overwrite = true }));
    Assert(overwritten.Ok, DataJson(overwritten));
    // Galat channel folder verify rok.
    var wrongErr = "";
    try
    {
        DirectVoice.VerifyVoiceFile(voicePath, "History Channel",
            "2027-01-10");
    }
    catch (AgentException ex) { wrongErr = ex.Code; }
    AssertEq(ErrorCodes.ChannelMismatch, wrongErr);
    // Voice-origin par mana.
    var voiceOrigin = await dispatcher.DispatchAsync(
        CommandObj.Create("voice.directPlan",
            new { channel = "Quiz Channel" }, origin: "voice"));
    Assert(!voiceOrigin.Ok, DataJson(voiceOrigin));

    // Pipeline tartib: clips bina voice, voice direct page,
    // assembly voice pehle + trim/sync.
    var steps = VideoPipelineTemplate.Steps("", "niche", "",
        "", "Quiz Channel", "2027-01-10", "anyvoicelab",
        "Quiz Voice");
    var clips = steps.Single(st =>
        st.CommandType == "pipeline.clips");
    Assert(clips.Detail.Contains("voice NAHI"), clips.Detail);
    var voice = steps.Single(st =>
        st.CommandType == "pipeline.voice");
    Assert(voice.Detail.Contains(DirectVoice.Url) &&
           voice.Detail.Contains("clipboard") &&
           voice.Detail.Contains("voice.mp3"), voice.Detail);
    var assembly = steps.Single(st =>
        st.CommandType == "pipeline.assembly");
    Assert(assembly.Detail.Contains("pehle voice.mp3") &&
           assembly.Detail.Contains("trim/") &&
           assembly.Detail.Contains("duration voice ke barabar"),
        assembly.Detail);
});


Test("live health v0.7.5: strip hisaab, Editing Mode mehfooz band/on", () =>
{
    // Load level + sparkline.
    AssertEq("normal", LiveHealth.LoadLevel(40, 85));
    AssertEq("dhyan", LiveHealth.LoadLevel(70, 85));
    AssertEq("zyada", LiveHealth.LoadLevel(90, 85));
    var spark = LiveHealth.Sparkline(
        new double?[] { 0, 50, null, 100, 140 });
    AssertEq(4, spark.Count);
    Assert(spark[0] == 0 && spark[1] == 0.5 && spark[3] == 1);

    // History + lagaataar load.
    var history = new LiveHealthHistory();
    LiveHealthSample Sample(double cpu, bool editing = true) =>
        new(DateTimeOffset.UtcNow, CpuPercent: cpu,
            RamUsedPercent: 50, EditingRunning: editing,
            EditingApp: editing ? "CapCut" : "");
    history.Add(Sample(90));
    AssertEq(1, history.ConsecutiveHigh(85));
    history.Add(Sample(92));
    AssertEq(2, history.ConsecutiveHigh(85));
    history.Add(Sample(30));
    AssertEq(0, history.ConsecutiveHigh(85));

    // Mehfooz list: default updaters, NeverClose kabhi nahi —
    // user list mein likh de tab bhi nahi.
    var safe = EditingMode.CleanSafeApps(new[]
        { "GoogleUpdate.exe", "chrome", "explorer", "winword",
          "CapCut", "GoogleUpdate", "", "AdobeARM" });
    AssertEq(2, safe.Count);
    Assert(safe.Contains("AdobeARM") &&
           safe.Contains("GoogleUpdate"));
    RunningAppInfo App(string name, string title = "") =>
        new(1234, name, "C:\\Apps\\" + name + ".exe", title, 1000);
    Assert(EditingMode.CanClose(App("GoogleUpdate"), safe));
    Assert(!EditingMode.CanClose(App("chrome"), safe),
        "browser kabhi band nahi");
    Assert(!EditingMode.CanClose(App("explorer"), safe));
    Assert(!EditingMode.CanClose(
        App("GoogleUpdate", "Mera document"), safe),
        "khuli window = user ka kaam, band nahi");
    Assert(!EditingMode.CanClose(App("CapCut"), safe));

    // Faisla: editing + lagaataar zyada load = sirf mehfooz band.
    var running = new List<RunningAppInfo>
    {
        App("GoogleUpdate"), App("chrome"), App("CapCut"),
        App("AdobeARM", "Adobe window"), App("svchost"),
    };
    var plan = EditingMode.Decide(true, Sample(95), 2, 85,
        running, safe, 0);
    AssertEq(1, plan.Close.Count);
    AssertEq("GoogleUpdate", plan.Close[0].Name);
    Assert(!plan.RestartClosed);
    Assert(plan.ReasonUrdu.Contains("band kar di"));
    // Ek jhatka load par kuch band nahi.
    AssertEq(0, EditingMode.Decide(true, Sample(95), 1, 85,
        running, safe, 0).Close.Count);
    // Editing na ho to band nahi, band ki hui wapas on.
    var after = EditingMode.Decide(true, Sample(95, false), 2,
        85, running, safe, 1);
    AssertEq(0, after.Close.Count);
    Assert(after.RestartClosed);
    // Load normal ho jaye to wapas on.
    Assert(EditingMode.Decide(true, Sample(40), 0, 85,
        running, safe, 1).RestartClosed);
    // Mode band ho to kuch band nahi, band ki hui wapas on.
    var off = EditingMode.Decide(false, Sample(95), 2, 85,
        running, safe, 1);
    AssertEq(0, off.Close.Count);
    Assert(off.RestartClosed);

    // Settings: default ON, hadd clamp, list saaf, band yaad.
    var settings = new AgentSettings();
    Assert(settings.EditingModeEnabled);
    settings.EditingModeThresholdPercent = 200;
    settings.EditingModeSafeApps = new() { "chrome", "jusched" };
    settings.EditingModeClosedApps = new()
    {
        new EditingClosedApp { Name = "GoogleUpdate",
            ExePath = "C:\\GoogleUpdate.exe" },
    };
    settings.Normalize();
    AssertEq(98.0, settings.EditingModeThresholdPercent);
    AssertEq(1, settings.EditingModeSafeApps.Count);
    AssertEq("jusched", settings.EditingModeSafeApps[0]);
    AssertEq(1, settings.EditingModeClosedApps.Count);
});


Test("live health design v0.7.6: gol cards, har metric apna rang", () =>
{
    // Har metric ki apni halat — poori strip laal nahi hoti.
    AssertEq("ok", LiveHealth.MetricState("cpu", 40, 85));
    AssertEq("warn", LiveHealth.MetricState("cpu", 70, 85));
    AssertEq("bad", LiveHealth.MetricState("cpu", 92, 85));
    AssertEq("warn", LiveHealth.MetricState("ram", 78, 85));
    AssertEq("bad", LiveHealth.MetricState("disk", 5, 85));
    AssertEq("warn", LiveHealth.MetricState("disk", 15, 85));
    AssertEq("ok", LiveHealth.MetricState("disk", 22, 85));
    AssertEq("ok", LiveHealth.MetricState("temp", 71, 85));
    AssertEq("warn", LiveHealth.MetricState("temp", 84, 85));
    AssertEq("bad", LiveHealth.MetricState("temp", 95, 85));
    AssertEq("unknown", LiveHealth.MetricState("gpu", null, 85));
    // Cards ki tartib (card inner chauraai): 150% center mein
    // paanchon ek row, darmiyani 3+2, tang 2, bohat tang 1.
    AssertEq(5, UiLayout.LiveMetricColumns(1100));
    AssertEq(5, UiLayout.LiveMetricColumns(812));
    AssertEq(3, UiLayout.LiveMetricColumns(680));
    AssertEq(2, UiLayout.LiveMetricColumns(400));
    AssertEq(1, UiLayout.LiveMetricColumns(260));
    // 1920x1080 150% par stack ~1020 logical: paanchon ek row,
    // har card itna chaura ke bara number + graph saaf aye.
    var r = UiLayout.ResponsiveFor(1920, 1.5);
    var stackLogical = (int)Math.Round(r.StackPx / 1.5);
    AssertEq(5, UiLayout.LiveMetricColumns(stackLogical));
    var cardW = (stackLogical - UiLayout.CardPadding * 2 -
        UiLayout.LiveMetricGap * 4) / 5;
    Assert(cardW >= 160, $"card width {cardW}");
    // Card height: icon row + number + do-line tafseel + graph,
    // 150% par bhi kuch kata nahi, khali jagah bhi kam.
    Assert(UiLayout.LiveMetricCardHeight is >= 132 and <= 148,
        "live card normal height");
    Assert(UiLayout.ClosedAppRowHeight >= 54,
        "band row height naam+wajah ke liye kaafi");
});

TestAsync("wake v0.7.6: battery/garmi band se pehle wake schedule, kaam wahin se", async () =>
{
    var settings = new AgentSettings();
    var now = new DateTimeOffset(2026, 12, 26, 10, 0, 0,
        TimeSpan.Zero);
    // Battery khatam + charger nahi = zyada khatra; charger laga
    // ho to band wala khatra nahi.
    var batt = HealthEvaluator.Evaluate(
        new HealthSignalSnapshot(BatteryPercent: 4,
            BatteryCharging: false), settings);
    Assert(batt.Any(f => f.Code == "battery_critical" &&
        f.ShutdownEligible));
    var charging = HealthEvaluator.Evaluate(
        new HealthSignalSnapshot(BatteryPercent: 4,
            BatteryCharging: true), settings);
    Assert(!charging.Any(f => f.Code == "battery_critical"));
    // Battery kam lekin critical nahi: sirf warning, band nahi.
    var low = HealthEvaluator.Evaluate(
        new HealthSignalSnapshot(BatteryPercent: 12,
            BatteryCharging: false), settings);
    Assert(low.All(f => !f.ShutdownEligible));
    // Wake plan: battery wake-check, garmi cooldown, baaki null.
    var bp = WakePlanner.Plan(batt, settings, now);
    Assert(bp is { Kind: "battery" });
    AssertEq(now.AddMinutes(30), bp!.WakeAtUtc);
    Assert(bp.NoteUrdu.Contains("Wake-on-AC"));
    var heat = HealthEvaluator.Evaluate(
        new HealthSignalSnapshot(CpuTempC: 105), settings);
    var hp = WakePlanner.Plan(heat, settings, now);
    Assert(hp is { Kind: "heat" });
    AssertEq(now.AddMinutes(30), hp!.WakeAtUtc);
    Assert(WakePlanner.Plan(low, settings, now) is null);
    settings.HealthWakeScheduleEnabled = false;
    Assert(WakePlanner.Plan(batt, settings, now) is null);
    settings.HealthWakeScheduleEnabled = true;
    // Poora flow: garmi -> 3 alert -> countdown -> checkpoint ->
    // wake schedule -> hibernate (shutdown nahi), doc mein note.
    var h = new HealthHarness(TempDir("health-wake-heat"));
    h.HibernateOk = true;
    h.Snapshot = new HealthSignalSnapshot(CpuTempC: 105);
    await h.Monitor.CheckOnceAsync();
    h.AdvanceMinutes(5); await h.Monitor.TickAsync();
    h.AdvanceMinutes(5); await h.Monitor.TickAsync();
    h.AdvanceMinutes(2); await h.Monitor.TickAsync();
    AssertEq(1, h.WakePlans.Count);
    AssertEq("heat", h.WakePlans[0].Kind);
    AssertEq(1, h.Hibernates);
    AssertEq(0, h.Shutdowns);
    Assert(h.Order.IndexOf("checkpoint") <
           h.Order.IndexOf("wake_schedule"),
        string.Join(",", h.Order));
    Assert(h.Order.IndexOf("wake_schedule") <
           h.Order.IndexOf("hibernate"),
        string.Join(",", h.Order));
    var doc = h.StateStore.Load();
    Assert(doc.WakeSet && doc.WakeKind == "heat" &&
           doc.WakeAtUtc is not null, doc.WakeNote);
});


Test("design v0.9.4: video safai — dohri scaling nahi, composer pin, Today asal naam", () =>
{
    Assert(UiLayout.PrimaryButtonHeight is >= 40 and <= 44);
    Assert(UiLayout.SecondaryButtonHeight <
        UiLayout.PrimaryButtonHeight);
    Assert(UiLayout.StatusTileHeight is >= 72 and <= 80);
    Assert(UiLayout.LiveMetricCardHeight is >= 132 and <= 148);
    Assert(UiLayout.CareTileHeight <= 240);
    Assert(UiLayout.PageHeroHeight is >= 84 and <= 92);
    AssertEq("Screen par kaam kiya",
        PlainActivity.Describe("gui.batch", true));
    AssertEq("Kaam ki list dekhi",
        PlainActivity.Describe("task.list", true));
    Assert(PlainActivity.Describe("shell.goalList", true) !=
        "Ek kaam kiya");
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var main = File.ReadAllText(Path.Combine(dir!.FullName,
        "src", "PcAgent.App", "MainForm.cs"));
    var theme = File.ReadAllText(Path.Combine(dir.FullName,
        "src", "PcAgent.App", "Theme.cs"));
    Assert(theme.Contains("LogicalBuildScope"),
        "logical build scope");
    Assert(main.Contains("new Theme.LogicalBuildScope()"),
        "page logical banta hai");
    Assert(main.Contains("composerHost"), "composer pin host");
    Assert(main.Contains("ScaleControl(special"),
        "settings khaas panel scale");
    Assert(main.Contains("page.Scroll +="), "scroll repaint");
    Assert(main.Contains("RecentWork(14)"), "Today asal naam");
    Assert(!main.Contains("Disk khali"), "tile label kata nahi");
    Assert(!main.Contains("Temperature"), "temp label kata nahi");
});

Test("design v0.9.5: icons sahi + best indigo colour pin", () =>
{
    // Best colour: indigo primary, slate ink, halki thandi satah,
    // safed card — contrast saaf, text parhna asaan.
    AssertEq("#4F46E5", UiLayout.Primary);
    AssertEq("#4338CA", UiLayout.PrimaryDark);
    AssertEq("#16213A", UiLayout.Ink);
    Assert(UiLayout.Luminance(UiLayout.Ink) < 0.2, "ink gehra");
    Assert(UiLayout.Luminance(UiLayout.Muted) < 0.45,
        "muted parhna asaan");
    Assert(UiLayout.Luminance(UiLayout.ContentBg) > 0.85);
    Assert(UiLayout.Luminance(UiLayout.AccentBg) > 0.75,
        "icon tile halki indigo");
    // Har icon sahi matlab wala, koi khali gol daira nahi:
    // login hero/tile key/login, battery, firewall, disk, temp.
    AssertEq("login", UiLayout.PageHero("otp").Icon);
    AssertEq("key", UiLayout.LoginTiles
        .First(x => x.Id == "session").Icon);
    AssertEq("battery", UiLayout.CareTiles
        .First(x => x.Id == "battery").Icon);
    AssertEq("disk", UiLayout.CareTiles
        .First(x => x.Id == "disk").Icon);
    AssertEq("temp", UiLayout.CareTiles
        .First(x => x.Id == "temperature").Icon);
    AssertEq("firewall", UiLayout.SecurityTiles
        .First(x => x.Id == "firewall").Icon);
    foreach (var kind in new[] { "key", "battery", "firewall",
                 "gauge", "wrench", "rocket", "copy", "video" })
        Assert(UiLayout.IconKinds.Contains(kind), kind + " icon list");
    Assert(!UiLayout.IconKinds.Contains("otp"),
        "otp khali icon khatam");
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var icons = File.ReadAllText(Path.Combine(dir!.FullName,
        "src", "PcAgent.App", "Icons.cs"));
    foreach (var kind in UiLayout.IconKinds)
        Assert(icons.Contains($"case \"{kind}\":"),
            kind + " icon draw hota hai");
    // 150% par kuch kata nahi.
    Assert(UiLayout.FitsWithoutCutoff(1920, 1.5));
    // Logo pura gol circle, background box nahi (user tasveer).
    var logoCs = File.ReadAllText(Path.Combine(dir.FullName,
        "src", "PcAgent.App", "Logo.cs"));
    Assert(logoCs.Contains("path.AddEllipse(rect)"),
        "logo gol circle");
    Assert(!logoCs.Contains("RoundedF(rect"),
        "logo square background khatam");
});


Test("logo+speed v0.9.6: gol logo bina safed, tez jawab, aadha kaam fail", () =>
{
    // Prebuild jaldi tayyar, deferred refresh foran.
    Assert(UiLayout.PrebuildStartDelayMs <= 1000);
    Assert(UiLayout.PrebuildIntervalMs <= 200);
    Assert(UiLayout.DeferredRefreshDelayMs <= 60);
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(
            new[] { dir!.FullName }.Concat(parts).ToArray()));
    var floating = Read("src", "PcAgent.App",
        "FloatingAssistantForm.cs");
    // Safed gol satah + andar chhota logo khatam: poora gol.
    Assert(!floating.Contains("face = new SolidBrush(Theme.CardBg)"),
        "floating safed satah khatam");
    Assert(!floating.Contains("var inset = Px(10)"),
        "floating logo inset khatam");
    Assert(floating.Contains("g.DrawImage(logo, 0, 0, size, size)"),
        "floating logo poori gol jagah");
    Assert(floating.Contains("_logo.BackColor = Color.Transparent"),
        "panel logo transparent");
    var logoCs = Read("src", "PcAgent.App", "Logo.cs");
    Assert(logoCs.Contains(
        "new RectangleF(0.5f, 0.5f, size - 1, size - 1)"),
        "logo circle har taraf barabar, kata nahi");
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(!main.Contains("_sectionHost.Refresh()"),
        "page switch triple paint khatam");
    Assert(main.Contains("if (!Visible)"),
        "chhupi window par refresh bekaar nahi");
    var controller = Read("controller", "pc_agent.py");
    Assert(controller.Contains("known_online"),
        "login jawab se online, alag devices check nahi");
    Assert(controller.Contains("poll_wait = 0.0"),
        "result pehla check foran, 1s intezar nahi");
    var dispatcher = Read("src", "PcAgent.Core", "Dispatcher.cs");
    Assert(dispatcher.Contains("FailureWithData"),
        "aadha batch outer fail, data saath");
});


Test("rukna-report v0.9.7: wajah/kahan/ho gaya/baqi/agla step", () =>
{
    var r = System.Text.Json.JsonSerializer.Serialize(
        StopReport.Build(ErrorCodes.Timeout, "gui.batch",
            "atak gaya", completed: 3, total: 7, failedIndex: 3),
        JsonUtil.Options);
    Assert(r.Contains("Kaam ruk gaya"), r);
    Assert(r.Contains("3/7 ho gaya"), r);
    Assert(r.Contains("4 baqi"), r);
    Assert(r.Contains("action 4/7"), r);
    var off = System.Text.Json.JsonSerializer.Serialize(
        StopReport.Build("device_offline", "mouse.click", ""),
        JsonUtil.Options);
    Assert(off.Contains("offline"), off);
    Assert(off.Contains("\"retrySafe\":true"), off);
    var login = System.Text.Json.JsonSerializer.Serialize(
        StopReport.Build(ErrorCodes.LoginRequired,
            "mouse.click", ""), JsonUtil.Options);
    Assert(login.Contains("login"), login);
    Assert(login.Contains("password chat mein kabhi nahi"),
        login);
    // Dispatcher har failure par report lagata hai (source pin).
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var dispatcher = File.ReadAllText(Path.Combine(
        dir!.FullName, "src", "PcAgent.Core", "Dispatcher.cs"));
    Assert(dispatcher.Contains("StopReport.Build"),
        "har failure par report");
    Assert(dispatcher.Contains("catch (Exception ex)"),
        "batch har masla partial report ke saath");
    var controller = File.ReadAllText(Path.Combine(
        dir.FullName, "controller", "pc_agent.py"));
    Assert(controller.Contains("def stop_report"),
        "controller rukna-report");
    Assert(controller.Contains("READ_ONLY_COMMANDS"),
        "read-only mehfooz dobara koshish");
    Assert(controller.Contains("command_expired"),
        "queue khatam foran report");
});

// ---------- v0.9.7 relay reconnect ----------
Test("relay reconnect v0.9.7: bari send par kaatna mana, report", () =>
{
    var now = DateTimeOffset.UtcNow;
    // Bari result ja rahi hai, pong 30s se nahi aya: kaatna mana.
    Assert(!RelayReconnect.ShouldAbortForSilence(
        now, now.AddSeconds(-30), now.AddSeconds(-1),
        sendInProgress: true), "send chal raha, socket na kaato");
    // v0.11.0 jad: ping outbound taza rakhta tha, half-open
    // kabhi pakra nahi jata tha. Inbound khamoshi hi saboot hai.
    Assert(RelayReconnect.ShouldAbortForSilence(
        now, now.AddSeconds(-30), now,
        sendInProgress: false), "ping outbound zinda saboot nahi");
    // v0.11.1: 1.6s khamoshi par kaatna MANA (yahi flap ki jad
    // thi: pong sust aya, zinda socket kata). 2s par probe,
    // 6s par hi abort, replacement jaari ho to abort nahi.
    Assert(!RelayReconnect.ShouldAbortForSilence(
        now, now.AddMilliseconds(-1600),
        now.AddMilliseconds(-1600),
        sendInProgress: false), "1.6s khamoshi = kaatna mana");
    Assert(!RelayReconnect.ShouldProbeForSilence(
        now, now.AddMilliseconds(-1900), false, 0, null),
        "1.9s par probe bhi nahi");
    Assert(RelayReconnect.ShouldProbeForSilence(
        now, now.AddMilliseconds(-2100), false, 0, null),
        "2.1s par degraded probe");
    Assert(!RelayReconnect.ShouldAbortForSilence(
        now, now.AddMilliseconds(-5900),
        now.AddMilliseconds(-5900),
        sendInProgress: false), "5.9s par abort nahi");
    Assert(RelayReconnect.ShouldAbortForSilence(
        now, now.AddMilliseconds(-6100),
        now.AddMilliseconds(-6100),
        sendInProgress: false), "6.1s + replacement fail = abort");
    Assert(!RelayReconnect.ShouldAbortForSilence(
        now, now.AddMilliseconds(-9000),
        now.AddMilliseconds(-9000), false, 0, null, false,
        replacementInFlight: true),
        "replacement jaari ho to purana zinda");
    AssertEq(100, RelayReconnect.WaitMs(100, null));
    AssertEq(RelayReconnect.ReplacedWaitMs,
        RelayReconnect.WaitMs(100, 4000));
    AssertEq(200, RelayReconnect.NextBackoffMs(100, false));
    AssertEq(250, RelayReconnect.NextBackoffMs(8_000, false));
    // v0.11.1 sach hisaab: sust rabte par swap zyada se zyada
    // 5000ms (controller online barqarar), asal band network
    // par offline declare 6500ms. Jhoota 5s dawa khatam.
    AssertEq(2_000, RelayReconnect.ProbeAfterMs);
    AssertEq(6_000, RelayReconnect.SilenceAbortMs);
    AssertEq(5_000, RelayReconnect.WorstCaseSwapMs);
    AssertEq(5_000, RelayReconnect.WorstCaseOnlineMs);
    AssertEq(6_500, RelayReconnect.WorstCaseOfflineDeclareMs);
    // Simulation (virtual clock, asal constants): saaf tootna,
    // pehli koshish kamyab (connect 700ms + auth 300ms).
    int sim1 = RelayReconnect.SimulateOnlineMs(0, 700, 300);
    Assert(sim1 <= 5_000, $"sim saaf {sim1}ms");
    // Do nakam koshishein (connect hadd tak atki), teesri kamyab.
    int sim2 = RelayReconnect.SimulateOnlineMs(2, 700, 300);
    Assert(sim2 <= 5_000, $"sim 2 nakam {sim2}ms");
    // Aadha-mara rabta: pehchan + rukna + connect/auth.
    int sim3 = RelayReconnect.SimulateOnlineMs(
        0, 700, 300, halfOpen: true);
    AssertEq(3_500, sim3); // pehchan 2500 + connect 700 + auth 300
    // Replacement nakam + ek aur nakam, phir kamyab: sach
    // hisaab 5300ms (pehchan 2500 + rukna 100 + connect
    // hadd 1500 + rukna 200 + connect 700 + auth 300), 5s ka jhoota dawa nahi.
    int sim4 = RelayReconnect.SimulateOnlineMs(
        1, 700, 300, halfOpen: true);
    AssertEq(5_300, sim4);
    Console.WriteLine(
        $"  [sim] saaf={sim1}ms 2nakam={sim2}ms " +
        $"halfopen={sim3}ms halfopen+nakam={sim4}ms " +
        $"worst={RelayReconnect.WorstCaseOnlineMs}ms");
    AssertEq(100, RelayReconnect.NextBackoffMs(8_000, true));
    var off = RelayReconnect.OfflineReport(
        "rabta band ho gaya", 3, 1000, 2, 1);
    Assert(off.Contains("Koshish 3") &&
           off.Contains("khud dobara") &&
           off.Contains("mukammal steps dobara nahi"), off);
    var on = RelayReconnect.OnlineReport(
        TimeSpan.FromSeconds(45), 2);
    Assert(on.Contains("45 second offline") &&
           on.Contains("2 ruka hua result") &&
           on.Contains("wahi se jaari"), on);
    // Source pin: supervisor, generation guard, wake events,
    // shuru hua kaam cancel nahi, lock intezar alag.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    var relay = File.ReadAllText(Path.Combine(
        root, "src", "PcAgent.App", "RelayClient.cs"));
    Assert(relay.Contains("SuperviseAsync") &&
           relay.Contains("SetStatusGen") &&
           relay.Contains("NetworkAvailabilityChanged") &&
           relay.Contains("PowerModeChanged") &&
           relay.Contains("ShouldAbortForSilence") &&
           relay.Contains("CancellationToken.None") &&
           relay.Contains("relay.online") &&
           relay.Contains("relay.offline") &&
           relay.Contains("ConditionalWeakTable") &&
           relay.Contains("SupervisorRestartMs"),
        "supervisor+generation+wake+report+per-socket lock pin");
    var logic = File.ReadAllText(Path.Combine(
        root, "relay", "src", "logic.js"));
    Assert(logic.Contains("socketStaleMs: 10 * 1000"),
        "relay stale 10s, agent policy se match");
});


// ---------- v0.9.9 logo PNG: poora gol neela, background nahi ----------
Test("logo v0.9.9: poora gol neela daira, kaala/safed background nahi", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(
            new[] { dir!.FullName }.Concat(parts).ToArray()));
    var logo = Read("src", "PcAgent.App", "Logo.cs");
    Assert(logo.Contains("Color.FromArgb(56, 189, 248)") &&
           logo.Contains("Color.FromArgb(29, 78, 216)"),
        "poora daira neela gradient");
    Assert(!logo.Contains("Color.FromArgb(30, 27, 75)") &&
           !logo.Contains("Color.FromArgb(5, 8, 30)") &&
           !logo.Contains("Color.FromArgb(90, 2, 6, 23)"),
        "kaala background khatam");
    Assert(logo.Contains("g.Clear(Color.Transparent)"),
        "bahar transparent, PNG jaisa");
    var floating = Read("src", "PcAgent.App",
        "FloatingAssistantForm.cs");
    Assert(floating.Contains(
        "BackColor = Color.FromArgb(37, 99, 235)"),
        "floating peeche neela, kaala nahi");
    Assert(!floating.Contains("Color.FromArgb(5, 8, 30)"),
        "floating kaala background khatam");
    var assets = Read("docs", "make-logo-assets.py");
    Assert(assets.Contains("(56, 189, 248), (29, 78, 216)") &&
           assets.Contains("kaala 0 px"),
        "assets script neela daira + kaala saboot");
});



// ---------- v0.10.0 offline asal jad ----------
Test("offline v0.10.0: ack-grace, fast lane, 5s simulation", () =>
{
    var now = DateTimeOffset.UtcNow;
    // Bari screenshot result (500KB) ack ka intezar: pong us ke
    // peeche queue hai, 10s khamoshi par bhi socket na kaato.
    Assert(!RelayReconnect.ShouldAbortForSilence(now,
        now.AddSeconds(-10), now.AddSeconds(-10), false,
        unackedBytes: 500_000, unackedSince: now.AddSeconds(-10),
        commandExecuting: false), "ack grace mein na kaato");
    // Grace khatam + khamoshi: mara rabta kaato.
    Assert(RelayReconnect.ShouldAbortForSilence(now,
        now.AddSeconds(-60), now.AddSeconds(-60), false,
        unackedBytes: 500_000, unackedSince: now.AddSeconds(-60),
        commandExecuting: false), "grace ke baad kaato");
    // v0.11.0: command chal raha ho tab bhi half-open pakro;
    // kaam local jaari rehta hai, result unacked resend hota hai.
    Assert(RelayReconnect.ShouldAbortForSilence(now,
        now.AddSeconds(-10), now.AddSeconds(-10), false,
        0, null, commandExecuting: true), "kaam doran half-open");
    Assert(RelayReconnect.AckGraceMs(500_000) > 10_000);
    Assert(RelayReconnect.IsFastLane("status.ping") &&
           RelayReconnect.IsFastLane("care.status") &&
           RelayReconnect.IsFastLane("ui.digest") &&
           RelayReconnect.IsFastLane("pc.search") &&
           !RelayReconnect.IsFastLane("gui.batch") &&
           !RelayReconnect.IsFastLane("screen.screenshot"));
    // Asal jaisa simulation waqt gin kar: aadha-mara + nakam.
    int sim = RelayReconnect.SimulateOnlineMs(1, 700, 300,
        halfOpen: true);
    Console.WriteLine($"  [sim v0.10] halfopen+nakam={sim}ms " +
        $"worst={RelayReconnect.WorstCaseOnlineMs}ms");
    // Sach hisaab: replacement nakam ho to 5300ms; swap hadd
    // 5000ms sirf pehli replacement kamyab honay par hai.
    AssertEq(5_300, sim);
    AssertEq(5_000, RelayReconnect.WorstCaseOnlineMs);
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    var relay = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.App", "RelayClient.cs"));
    Assert(!relay.Contains("_commandChain") &&
           relay.Contains("_executingCommands") &&
           relay.Contains("unackedBytes"),
        "chain khatam, ack-grace pin");
    var logic = File.ReadAllText(Path.Combine(root, "relay",
        "src", "logic.js"));
    Assert(logic.Contains("offlineQueueMs: 100 * 1000") &&
           logic.Contains("cached result"),
        "relay queue 100s + redelivery pin");
});

// ---------- v0.9.8 update download DNS/resume ----------
TestAsync("update download v0.9.8: DNS retry, resume, verify, report", async () =>
{
    var payload = new byte[10_000];
    payload[0] = (byte)'M'; payload[1] = (byte)'Z';
    for (int i = 2; i < payload.Length; i++)
        payload[i] = (byte)(i % 251);
    var sha = HexOf(SHA256.HashData(payload));
    var dir = TempDir("update-download");
    var delays = new List<TimeSpan>();
    var messages = new List<string>();
    var offsets = new List<long>();
    int calls = 0;
    var downloader = new UpdateDownloader(
        fetch: (url, offset, ifRange, ct) =>
        {
            calls++;
            offsets.Add(offset);
            if (calls == 1)
                throw new HttpRequestException(
                    "No such host is known. (github.com:443)",
                    new System.Net.Sockets.SocketException(
                        (int)System.Net.Sockets.SocketError
                            .HostNotFound));
            if (calls == 2)
                // Aadha download, phir internet toota:
                // ContentLength poora, body aadha.
                return Task.FromResult(
                    new UpdateDownloadResponse
                    {
                        StatusCode = 200,
                        Body = new MemoryStream(
                            payload[..4_000]),
                        ContentLength = payload.Length,
                        ETag = "\"v98\"",
                    });
            AssertEq(4_000L, offset, "resume wahi se");
            AssertEq("\"v98\"", ifRange);
            return Task.FromResult(new UpdateDownloadResponse
            {
                StatusCode = 206,
                Body = new MemoryStream(payload[4_000..]),
                ContentLength = payload.Length - 4_000,
                RangeStart = 4_000,
                RangeTotal = payload.Length,
                ETag = "\"v98\"",
            });
        },
        delay: (wait, ct) =>
        {
            delays.Add(wait);
            return Task.CompletedTask;
        });
    var dest = Path.Combine(dir, "PC-Agent-0.9.8-Setup.exe");
    var result = await downloader.DownloadAsync(
        "https://github.com/kingaamir022-sketch/pc-agent/" +
        "releases/download/v0.9.8/PC-Agent-0.9.8-Setup.exe",
        dest, payload.Length, sha,
        new SyncProgress<UpdateDownloadProgress>(
            p => messages.Add(p.Message)));
    AssertEq(3, result.Attempts);
    Assert(result.Resumed, "resume hua");
    AssertEq((long)payload.Length, result.Bytes);
    Assert(File.ReadAllBytes(dest).SequenceEqual(payload),
        "file byte barabar");
    Assert(!File.Exists(dest + ".part"), "part saaf");
    AssertEq(2, delays.Count);
    AssertEq(TimeSpan.FromSeconds(1), delays[0]);
    AssertEq(TimeSpan.FromSeconds(2), delays[1]);
    Assert(messages.Any(m => m.Contains("DNS") &&
                             m.Contains("dobara koshish")),
        "DNS par khud dobara report: " +
        string.Join(" | ", messages));
    Assert(messages.Any(m => m.Contains("mehfooz")),
        "aadha mehfooz report");

    // DNS har dafa fail: saaf Roman Urdu report, raw English
    // nahi, koshish gintee + agla step saath.
    var failer = new UpdateDownloader(
        fetch: (url, offset, ifRange, ct) =>
            throw new HttpRequestException(
                "No such host is known. (github.com:443)",
                new System.Net.Sockets.SocketException(
                    (int)System.Net.Sockets.SocketError
                        .HostNotFound)),
        delay: (wait, ct) => Task.CompletedTask,
        maxAttempts: 3);
    try
    {
        await failer.DownloadAsync(
            "https://github.com/x/y.exe",
            Path.Combine(dir, "fail.exe"));
        Assert(false, "fail hona chahiye tha");
    }
    catch (UpdateDownloadException ex)
    {
        AssertEq(3, ex.Attempts);
        Assert(ex.Report.Contains("DNS"), ex.Report);
        Assert(ex.Report.Contains("3 koshish"), ex.Report);
        Assert(ex.Report.Contains("Dobara Koshish Karo"),
            ex.Report);
        Assert(ex.Report.Contains("Purana version"),
            ex.Report);
        Assert(!ex.Report.Contains("No such host"), ex.Report);
    }

    // SHA-256 ghalat file: phenk kar saaf dobara, kharab
    // installer kabhi nahi chalta.
    int hashCalls = 0;
    var wrong = (byte[])payload.Clone();
    wrong[100] ^= 0xFF;
    var hashDownloader = new UpdateDownloader(
        fetch: (url, offset, ifRange, ct) =>
        {
            hashCalls++;
            if (hashCalls == 2)
                AssertEq(0L, offset, "kharab file resume nahi");
            return Task.FromResult(new UpdateDownloadResponse
            {
                StatusCode = 200,
                Body = new MemoryStream(
                    hashCalls == 1 ? wrong : payload),
                ContentLength = payload.Length,
            });
        },
        delay: (wait, ct) => Task.CompletedTask);
    var hashDest = Path.Combine(dir, "hash.exe");
    var hashResult = await hashDownloader.DownloadAsync(
        "https://github.com/x/y.exe", hashDest,
        payload.Length, sha);
    AssertEq(2, hashResult.Attempts);
    Assert(File.ReadAllBytes(hashDest).SequenceEqual(payload));

    // Server resume na de (200): shuru se mukammal.
    int restartCalls = 0;
    var restartDownloader = new UpdateDownloader(
        fetch: (url, offset, ifRange, ct) =>
        {
            restartCalls++;
            return Task.FromResult(new UpdateDownloadResponse
            {
                StatusCode = 200,
                Body = new MemoryStream(restartCalls == 1
                    ? payload[..3_000]
                    : payload),
                ContentLength = payload.Length,
            });
        },
        delay: (wait, ct) => Task.CompletedTask);
    var restartDest = Path.Combine(dir, "restart.exe");
    await restartDownloader.DownloadAsync(
        "https://github.com/x/y.exe", restartDest,
        payload.Length, sha);
    Assert(File.ReadAllBytes(restartDest)
        .SequenceEqual(payload), "200 par saaf mukammal");

    // Release API se size + digest parhna (verify ke liye).
    var releaseJson =
        "{\"tag_name\":\"v0.9.8\",\"assets\":[{" +
        "\"name\":\"PC-Agent-0.9.8-Setup.exe\"," +
        "\"browser_download_url\":\"https://example.com/s.exe\"," +
        "\"size\":10000,\"digest\":\"sha256:" + sha + "\"}]}";
    var check = await new UpdateChecker(
        _ => Task.FromResult((200, releaseJson)))
        .CheckAsync("0.9.7", forceFresh: true);
    AssertEq((long?)payload.Length, check.InstallerSize);
    AssertEq(sha, check.InstallerSha256);

    // Banner atka nahi: source pin.
    var rootDir = new DirectoryInfo(AppContext.BaseDirectory);
    while (rootDir is not null &&
           !File.Exists(Path.Combine(
               rootDir.FullName, "VERSION")))
        rootDir = rootDir.Parent;
    var main = File.ReadAllText(Path.Combine(
        rootDir!.FullName, "src", "PcAgent.App",
        "MainForm.cs"));
    Assert(main.Contains("Dobara Koshish Karo") &&
           main.Contains("UpdateDownloadException") &&
           main.Contains("_updateNowButton.Enabled = true"),
        "banner report + dobara button");
    var host = File.ReadAllText(Path.Combine(
        rootDir.FullName, "src", "PcAgent.App",
        "AgentHost.cs"));
    Assert(host.Contains("new UpdateDownloader()") &&
           host.Contains("PcAgent-Update"),
        "host resume wali jagah + downloader");
    var core = File.ReadAllText(Path.Combine(
        rootDir.FullName, "src", "PcAgent.Core",
        "UpdateDownload.cs"));
    Assert(core.Contains("PooledConnectionLifetime") &&
           core.Contains("RangeHeaderValue") &&
           core.Contains("BackoffFor"),
        "DNS taaza + Range resume + backoff");
});


// ---------- v0.10.1 health dialog kaam beech ----------
TestAsync("health dialog v0.10.1: critical errors band nahi, window nahi cheenegi", async () =>
{
    // Gintee hadd: 5 warning, 10 serious, kabhi emergency nahi.
    foreach (var (count, severity) in new[]
        { (5, "warning"), (10, "serious"), (50, "serious") })
    {
        var f = HealthEvaluator.Evaluate(
            new HealthSignalSnapshot(CriticalEventCountRecent: count),
            new AgentSettings());
        Assert(f.Any(x => x.Code == "critical_events" &&
            x.Severity == severity && !x.Emergency &&
            !x.ShutdownEligible), $"critical {count} {severity}");
    }
    var h = new HealthHarness(TempDir("health-dialog-v0101"));
    h.Snapshot = new HealthSignalSnapshot(CriticalEventCountRecent: 25);
    await h.Monitor.CheckOnceAsync();
    AssertEq("normal", h.Monitor.State);
    AssertEq(0, h.Shutdowns);
    AssertEq(1, h.Alerts.Count);
    Assert(!h.Alerts[0].ShutdownFlow, "ghair-extreme shutdown flow nahi");
    Assert(h.Alerts[0].RomanUrduText.Contains("PC band nahi hoga"),
        h.Alerts[0].RomanUrduText);
    Assert(!h.Alerts[0].RomanUrduText.Contains("Alert 1/3"),
        "1/3 wala dar nahi: " + h.Alerts[0].RomanUrduText);
    // Asal extreme par hi shutdown flow true.
    var h2 = new HealthHarness(TempDir("health-dialog-extreme"));
    h2.Snapshot = new HealthSignalSnapshot(CpuTempC: 105);
    await h2.Monitor.CheckOnceAsync();
    Assert(h2.Alerts[0].ShutdownFlow, "extreme par flow");
    // Source pin: window sirf ShutdownFlow par, band button chhupa.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var main = File.ReadAllText(Path.Combine(dir!.FullName,
        "src", "PcAgent.App", "MainForm.cs"));
    Assert(main.Contains("if (alert.ShutdownFlow)") &&
           main.Contains("_healthShutdownNow.Visible") &&
           main.Contains("alerting\" or \"countdown\""),
        "window/button sirf extreme par");
});


// ---------- v0.10.2 status patti + timer ----------
TestAsync("status patti v0.10.2: kul timer kabhi na rukay, ruka alag note", async () =>
{
    var now = new DateTimeOffset(2026, 12, 27, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now,
        TimeSpan.FromSeconds(15));
    var snap = tracker.Snapshot();
    AssertEq(WorkPillState.Ready, snap.State);
    AssertEq("hara", snap.ColorName);
    // Kaam shuru 23/42. 65s progress na aye to ruka + wajah,
    // lekin KUL timer chalta rahega (correction 2026-12-27).
    var id = tracker.Begin("PageCommand recheck",
        "Dashboard scroll", completed: 23, total: 42);
    now = now.AddSeconds(65);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Paused, snap.State);
    AssertEq("23/42", snap.ProgressText);
    AssertEq("1:05", snap.ElapsedText);
    AssertEq("0:15", snap.ActiveText);
    AssertEq("0:50", snap.PausedText);
    Assert(snap.TimerRunning, "kul timer ruka nahi");
    Assert(snap.Reason.Contains("progress nahi"), snap.Reason);
    // Naya step: purane step kul/ruka/asal time note.
    tracker.UpdateStep(id, "All Pages scroll", 24, 42);
    now = now.AddSeconds(10);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Working, snap.State);
    AssertEq("Kaam kar raha hai", snap.Label);
    AssertEq("24/42", snap.ProgressText);
    AssertEq("1:15", snap.ElapsedText);
    Assert(snap.StepTimings[0].Step == "Dashboard scroll" &&
           snap.StepTimings[0].DurationText == "1:05" &&
           snap.StepTimings[0].PausedText == "0:50" &&
           snap.StepTimings[0].ActiveText == "0:15",
        "step kul/ruka/asal time");
    // Explicit ruka 5 minute: kul timer aage, ruka alag.
    tracker.Pause(id, "approval ka intezar hai");
    now = now.AddMinutes(5);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Paused, snap.State);
    AssertEq("peela", snap.ColorName);
    AssertEq("6:15", snap.ElapsedText);
    AssertEq("0:25", snap.ActiveText);
    AssertEq("5:50", snap.PausedText);
    Assert(snap.TimerRunning, "ruka par bhi kul timer chale");
    Assert(snap.PauseEvents!.Any(e =>
        e.Reason.Contains("approval") &&
        e.DurationText == "5:00" && !e.Finished),
        "rukne ka waqfa kab/kitni dair/wajah");
    tracker.Resume(id);
    now = now.AddSeconds(10);
    AssertEq("6:25", tracker.Snapshot().ElapsedText);
    // Offline 2 minute: kul timer chale. STOP 1 minute:
    // v0.14.0 timer paused, gintee wahin, patti visible.
    tracker.SetExternal(stopped: false, offline: true,
        "relay offline hai");
    now = now.AddMinutes(2);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Offline, snap.State);
    AssertEq("laal", snap.ColorName);
    AssertEq("8:25", snap.ElapsedText);
    tracker.SetExternal(stopped: false, offline: false);
    now = now.AddSeconds(10);
    tracker.SetExternal(stopped: true, offline: false);
    now = now.AddMinutes(1);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Stopped, snap.State);
    AssertEq("STOP hai", snap.Label);
    AssertEq("8:35", snap.ElapsedText);
    Assert(!snap.TimerRunning && snap.PillVisible,
        "STOP par timer paused, patti visible");
    AssertEq("1:00", snap.StoppedText);
    tracker.SetExternal(stopped: false, offline: false);
    // Progress na ho to ruka + wajah, kul timer phir bhi chale.
    now = now.AddSeconds(20);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Paused, snap.State);
    AssertEq("8:55", snap.ElapsedText);
    now = now.AddMinutes(3);
    AssertEq("11:55", tracker.Snapshot().ElapsedText);
    // Mukammal report: kul + asal + ruka time/wajah.
    tracker.Progress(id, 42, 42, "Aakhri page");
    now = now.AddSeconds(10);
    tracker.Complete(id);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Completed, snap.State);
    AssertEq("Mukammal ho gaya", snap.Label);
    AssertEq("42/42", snap.ProgressText);
    AssertEq("12:05", snap.ElapsedText);
    AssertEq("1:10", snap.ActiveText);
    AssertEq("10:55", snap.PausedText);
    Assert(!snap.TimerRunning, "mukammal par timer band");
    Assert(snap.TimeReport.Contains("Kul time 12:05") &&
           snap.TimeReport.Contains("asal kaam 1:10") &&
           snap.TimeReport.Contains("ruka 10:55") &&
           snap.TimeReport.Contains(
               "STOP par timer paused 1:00") &&
           snap.TimeReport.Contains("approval") &&
           snap.TimeReport.Contains("offline"),
        snap.TimeReport);
    Assert(snap.StepTimings.Count >= 3 &&
           snap.StepTimings.Any(t =>
               t.Step == "All Pages scroll" &&
               t.PausedDuration > TimeSpan.FromMinutes(10)),
        "slow step ruka time samet pakra jaye");
    now = now.AddMinutes(10);
    AssertEq("12:05", tracker.Snapshot().ElapsedText);
    // Fail: mukammal nahi, ruka + wajah + gintee wahin.
    var id2 = tracker.Begin("Video export", "CapCut export",
        3, 5);
    now = now.AddSeconds(10);
    tracker.Fail(id2, "CapCut jawab nahi de raha", 3, 5);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Paused, snap.State);
    AssertEq("3/5", snap.ProgressText);
    AssertEq("0:10", snap.ElapsedText);
    Assert(snap.Reason.Contains("CapCut"), snap.Reason);
    // Patti jagah v0.10.8: neeche beech taskbar ke upar,
    // top-nav/Bell/bookmarks kabhi na dhake.
    var (x, y, w, h) = StatusPillLayout.Place(
        0, 0, 1920, 1040, 900, 78, 12);
    AssertEq(78, h);
    Assert(w <= 1904 && x >= 0 && y == 1040 - 78 - 12 &&
           x + w <= 1920, "patti neeche beech andar");
    // Asal command: gui.batch gintee + mukammal,
    // status.ping patti nahi badalta.
    var live = new WorkStatusTracker();
    var (dispatcher, _, _) = MakeDispatcher(workStatus: live);
    var batch = await dispatcher.DispatchAsync(
        CommandObj.Create("gui.batch", new
        {
            workName = "PageCommand recheck",
            actions = new object[]
            {
                new { action = "click", x = 10, y = 20 },
                new { action = "wait", ms = 1 },
                new { action = "screenshot" },
            },
        }));
    Assert(batch.Ok, batch.Error?.Message);
    snap = live.Snapshot();
    // v0.10.7: ek command mukammal, poora task jaari —
    // patti/timer/button darmiyan bhi lagatar.
    AssertEq(WorkPillState.Working, snap.State);
    AssertEq("Kaam jaari hai", snap.Label);
    Assert(snap.BetweenCommands && snap.PillVisible &&
           snap.ViewWorkButtonVisible && snap.TimerRunning,
        "commands darmiyan patti lagatar");
    AssertEq("PageCommand recheck", snap.WorkName);
    AssertEq("3/3", snap.ProgressText);
    Assert(snap.StepTimings.Count >= 3,
        "batch har action step time");
    var ping = await dispatcher.DispatchAsync(
        CommandObj.Create("status.ping"));
    Assert(ping.Ok, ping.Error?.Message);
    AssertEq("PageCommand recheck", live.Snapshot().WorkName);
    Assert(ping.Data!.AsObject()["workStatus"] is not null,
        "status.ping workStatus payload");
    // Source pin: patti hamesha, focus nahi cheenti, upar.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var pill = File.ReadAllText(Path.Combine(dir!.FullName,
        "src", "PcAgent.App", "StatusPillForm.cs"));
    Assert(pill.Contains("ShowWithoutActivation") &&
           pill.Contains("TopMost = true") &&
           pill.Contains("snapshot.ElapsedText"),
        "patti upar, focus nahi, kul timer");
    var main = File.ReadAllText(Path.Combine(dir.FullName,
        "src", "PcAgent.App", "MainForm.cs"));
    Assert(main.Contains("EnsureStatusPill") &&
           main.Contains("status_pill"), "patti hamesha shuru");
    AssertEq("0.15.0", File.ReadAllText(Path.Combine(
        dir.FullName, "VERSION")).Trim());
});

// ---------- v0.10.3 crash dialog jad ----------
Test("crash dialog v0.10.3: shared font dispose nahi, kaam beech dialog nahi", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    var pill = Read("src", "PcAgent.App", "StatusPillForm.cs");
    Assert(!pill.Contains("using var timerFont") &&
           !pill.Contains("using var labelFont") &&
           !pill.Contains("using var detailFont"),
        "cached shared Theme.Font dispose nahi hoga");
    Assert(pill.Contains("try { PaintPill(e); }"),
        "patti paint exception bahar nahi jayega");
    var theme = Read("src", "PcAgent.App", "Theme.cs");
    Assert(theme.Contains("FontCache.Remove"),
        "kharab cached font khud badle");
    var program = Read("src", "PcAgent.App", "Program.cs");
    Assert(program.Contains("ui_thread_recovered") &&
           program.Contains("RecoverFromUiException"),
        "window ke baad modal dialog nahi, khud recover");
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(main.Contains("RecoverFromUiException") &&
           main.Contains("recover_status_pill"),
        "patti/floating dobara ban kar recover");
    AssertEq("0.15.0", Read("VERSION").Trim());
    // Patti sirf kaam ke doran + mukammal report phir chhup.
    var now = new DateTimeOffset(2026, 12, 27, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    Assert(!tracker.Snapshot().PillVisible,
        "kaam na ho to patti chhupi");
    tracker.SetExternal(stopped: true, offline: false);
    var stopSnap = tracker.Snapshot();
    Assert(stopSnap.PillVisible &&
           stopSnap.State == WorkPillState.Stopped &&
           stopSnap.Label == "STOP hai" &&
           !stopSnap.TimerRunning,
        "v0.14.0 kaam baghair bhi STOP patti saaf visible");
    tracker.SetExternal(stopped: false, offline: false);
    var id = tracker.Begin("Analyze", "Page 1", 1, 2);
    Assert(tracker.Snapshot().PillVisible,
        "kaam start par patti aye");
    now = now.AddSeconds(20);
    tracker.Pause(id, "approval intezar");
    now = now.AddSeconds(30);
    tracker.Resume(id, "Page 2");
    now = now.AddSeconds(10);
    tracker.Complete(id);
    var done = tracker.Snapshot();
    Assert(done.PillVisible, "mukammal report dikhe");
    Assert(done.DetailLine.Contains("Kul time 1:00") &&
           done.DetailLine.Contains("asal kaam 0:30") &&
           done.DetailLine.Contains("ruka 0:30") &&
           done.DetailLine.Contains("approval intezar") &&
           done.DetailLine.Contains("steps:") &&
           done.DetailLine.Contains("Page 1"),
        "mukammal sab update: " + done.DetailLine);
    now = now.AddSeconds(9);
    Assert(!tracker.Snapshot().PillVisible,
        "report ke baad patti chhup jaye");
});

Test("toggle v0.10.8: button click drag nahi, patti neeche, hit area 150%", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    // 150% scaling: pill 1140x78, button 192x60 asal px.
    var rect = StatusPillLayout.PlaceViewWorkButton(
        1140, 78, 24,
        (int)(StatusPillLayout.ViewWorkButtonWidthLogical * 1.5),
        (int)(StatusPillLayout.ViewWorkButtonHeightLogical * 1.5));
    Assert(rect.Width >= 180 && rect.Height >= 54,
        "button 150% par bara hit area");
    Assert(StatusPillLayout.ViewWorkButtonContains(rect,
        rect.X + rect.Width / 2, rect.Y + rect.Height / 2),
        "button beech click andar");
    // Button par down + chhoti harkat = click, drag nahi.
    Assert(StatusPillLayout.IsToggleClick(true,
        rect.X + 10, rect.Y + 10, rect.X + 22, rect.Y + 16, 42),
        "chhoti harkat par bhi toggle click");
    Assert(!StatusPillLayout.IsToggleClick(false,
        rect.X + 10, rect.Y + 10, rect.X + 12, rect.Y + 12, 42),
        "button se bahir down toggle nahi");
    Assert(!StatusPillLayout.IsToggleClick(true,
        rect.X + 10, rect.Y + 10, rect.X + 200, rect.Y + 10, 42),
        "bohat door up click nahi");
    // Patti neeche: 1920x1080 150% working area.
    var (px, py, pw, ph) = StatusPillLayout.Place(
        0, 0, 1920, 1040, 1140, 78, 12);
    Assert(py > 900 && py + ph <= 1040,
        "patti neeche, top-nav/Bell saaf");
    // Toggle dono taraf + darmiyan barqarar + timer reset nahi.
    var now = new DateTimeOffset(2026, 12, 30, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    var id = tracker.Begin("PageCommand check", "Dashboard", 1, 42);
    now = now.AddSeconds(65);
    Assert(tracker.ToggleShowWorkInFront(), "Samne dekho ON");
    var snap = tracker.Snapshot();
    Assert(snap.ShowWorkInFront &&
           snap.ViewWorkButtonText == "Background" &&
           snap.ElapsedText == "1:05", "ON + timer wahin");
    tracker.CompleteCommand(id);
    now = now.AddSeconds(30);
    snap = tracker.Snapshot();
    Assert(snap.ShowWorkInFront && snap.ViewWorkButtonVisible &&
           snap.ElapsedText == "1:35",
        "commands darmiyan toggle+timer barqarar");
    Assert(!tracker.ToggleShowWorkInFront(), "Background OFF");
    Assert(tracker.Snapshot().ViewWorkButtonText ==
           "Samne dekho", "OFF label wapas");
    // Source pin: down-on-button, rect paint se pehle,
    // purani upar wali jagah ignore, opacity farq.
    var pill = Read("src", "PcAgent.App", "StatusPillForm.cs");
    Assert(pill.Contains("_downOnButton") &&
           pill.Contains("IsToggleClick") &&
           pill.Contains("UpdateButtonRect()") &&
           pill.Contains("sy >= Px(90)") &&
           pill.Contains("0.88"),
        "toggle jad fix source mein");
});

// ---------- v0.10.5 background toggle ----------
Test("background v0.10.5: Samne dekho/Background toggle sirf kaam doran", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    AssertEq("0.15.0", Read("VERSION").Trim());
    var now = new DateTimeOffset(2026, 12, 27, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    // Kaam na ho: na patti, na button.
    var snap = tracker.Snapshot();
    Assert(!snap.PillVisible && !snap.ViewWorkButtonVisible,
        "kaam na ho to button nahi");
    tracker.SetExternal(stopped: true, offline: false);
    Assert(!tracker.Snapshot().ViewWorkButtonVisible,
        "kaam baghair STOP par button nahi");
    Assert(!tracker.ToggleShowWorkInFront() &&
           !tracker.Snapshot().ShowWorkInFront,
        "kaam na ho to toggle ON nahi hoga");
    tracker.SetExternal(stopped: false, offline: false);
    // Kaam start: default background/OFF, button "Samne
    // dekho". User apna kaam kare, agent peeche kare.
    var id = tracker.Begin("Background video", "Export", 1, 4);
    snap = tracker.Snapshot();
    Assert(snap.PillVisible && snap.ViewWorkButtonVisible,
        "kaam doran toggle aye");
    Assert(!snap.ShowWorkInFront, "default background OFF");
    AssertEq("Samne dekho", snap.ViewWorkButtonText);
    // User ka kaam ho gaya, option ON: kaam samne nazar aye.
    Assert(tracker.ToggleShowWorkInFront(),
        "toggle ON ho");
    snap = tracker.Snapshot();
    Assert(snap.ShowWorkInFront, "samne dekho ON");
    AssertEq("Background", snap.ViewWorkButtonText);
    // Phir OFF: wapas background.
    Assert(!tracker.ToggleShowWorkInFront(),
        "toggle OFF ho");
    AssertEq("Samne dekho",
        tracker.Snapshot().ViewWorkButtonText);
    // Dobara ON karke mukammal: toggle khud reset.
    Assert(tracker.ToggleShowWorkInFront(), "phir ON");
    // Ruka/STOP/offline doran bhi button rahe (dekh sakay
    // kaam kahan ruka hai), kaam abhi khatam nahi.
    tracker.Pause(id, "approval intezar");
    Assert(tracker.Snapshot().ViewWorkButtonVisible,
        "ruka kaam par button rahe");
    tracker.Resume(id);
    tracker.SetExternal(stopped: false, offline: true,
        "relay offline hai");
    Assert(tracker.Snapshot().ViewWorkButtonVisible,
        "offline doran button rahe");
    tracker.SetExternal(stopped: false, offline: false);
    // Mukammal: report grace mein patti, button nahi.
    tracker.Complete(id);
    snap = tracker.Snapshot();
    Assert(snap.PillVisible && !snap.ViewWorkButtonVisible &&
           !snap.ShowWorkInFront,
        "mukammal report par button nahi, toggle reset");
    now = now.AddSeconds(9);
    snap = tracker.Snapshot();
    Assert(!snap.PillVisible && !snap.ViewWorkButtonVisible,
        "report ke baad sab chhup jaye");
    // Fail ke baad bhi button nahi (kaam chal nahi raha).
    var id2 = tracker.Begin("Doosra kaam", "Step", 1, 2);
    snap = tracker.Snapshot();
    Assert(snap.ViewWorkButtonVisible &&
           !snap.ShowWorkInFront,
        "doosra kaam background se shuru, toggle wapas");
    Assert(tracker.ToggleShowWorkInFront(), "ON doosra");
    tracker.Fail(id2, "masla aa gaya", 1, 2);
    snap = tracker.Snapshot();
    Assert(!snap.ViewWorkButtonVisible &&
           !snap.ShowWorkInFront,
        "fail ke baad button nahi, toggle reset");
    // Button jagah: patti dayein andar, click pehchan.
    var rect = StatusPillLayout.PlaceViewWorkButton(
        760, 78, 24, 156, 51);
    Assert(rect.X + rect.Width <= 760 - 24 + 1 &&
           rect.Y >= 0 && rect.Y + rect.Height <= 78,
        "button patti andar dayein");
    Assert(StatusPillLayout.ViewWorkButtonContains(rect,
            rect.X + 5, rect.Y + 5) &&
           !StatusPillLayout.ViewWorkButtonContains(rect,
            rect.X - 5, rect.Y + 5),
        "button click jagah sahi");
    // Source pin: painted button, NOACTIVATE focus mehfooz,
    // click par Kaam page samne, khud samne nahi aata.
    var pill = Read("src", "PcAgent.App", "StatusPillForm.cs");
    Assert(pill.Contains("ViewWorkButtonVisible") &&
           pill.Contains("ToggleShowWorkInFront") &&
           pill.Contains("_sendToBackground") &&
           pill.Contains("_viewWorkButtonRect.Contains") &&
           pill.Contains("WS_EX_NOACTIVATE") &&
           pill.Contains("ShowWithoutActivation"),
        "toggle patti par, focus nahi chheenta");
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(main.Contains("ShowSection(\"kaam\")") &&
           main.Contains("SendWindowToBackground") &&
           main.Contains("FormWindowState.Minimized"),
        "ON par Kaam page samne, OFF par window peeche");
});

// ---------- v0.10.6 update check jad fix ----------
TestAsync("update v0.10.6: khud dobara koshish, Roman Urdu wajah, English error nahi", async () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    AssertEq("0.15.0", Read("VERSION").Trim());
    AssertEq(3, UpdateChecker.MaxAttempts);

    const string releaseJson =
        "{\"tag_name\":\"v0.10.6\",\"assets\":[{" +
        "\"name\":\"PC-Agent-0.10.6-Setup.exe\"," +
        "\"browser_download_url\":\"https://example.com/setup.exe\"}]}";

    // Screenshot wala masla: pehle "Parameter is not valid",
    // phir khud dobara koshish par update mil gaya.
    int calls = 0;
    var recovered = await new UpdateChecker(_ =>
    {
        calls++;
        if (calls == 1)
            throw new ArgumentException(
                "Parameter is not valid.");
        return Task.FromResult((200, releaseJson));
    }, fallback: _ => Task.FromResult((0, "")),
       delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.10.2", forceFresh: true);
    AssertEq(UpdateState.UpdateAvailable, recovered.State);
    AssertEq(2, calls);

    // Har dafa wahi andar ka error: 3 koshishen, wajah Roman
    // Urdu, English exception message bilkul nahi.
    calls = 0;
    int fallbacks = 0;
    var failed = await new UpdateChecker(_ =>
    {
        calls++;
        throw new ArgumentException("Parameter is not valid.");
    }, fallback: _ =>
    {
        fallbacks++;
        return Task.FromResult((0, ""));
    }, delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.10.2", forceFresh: true);
    AssertEq(UpdateState.CheckFailed, failed.State);
    AssertEq(3, calls);
    AssertEq(3, fallbacks);
    Assert(failed.Message.Contains("App ke andar") &&
           failed.Message.Contains("khud 3 dafa koshish") &&
           failed.Message.Contains("dobara koshish") &&
           !failed.Message.Contains("Parameter is not valid") &&
           !failed.Message.Contains("Update check fail:"),
        "Roman Urdu wajah: " + failed.Message);

    // Offline par bhi release-page fallback se update mil jaye.
    var viaFallback = await new UpdateChecker(
        _ => Task.FromResult((0, "")),
        fallback: _ => Task.FromResult((302,
            "https://github.com/kingaamir022-sketch/pc-agent/releases/tag/v0.10.6")),
        delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.10.2", forceFresh: true);
    AssertEq(UpdateState.UpdateAvailable, viaFallback.State);
    AssertEq("0.10.6", viaFallback.LatestVersion);

    // Kharab jawab par fallback, phir bhi na chale to Roman Urdu.
    var badBody = await new UpdateChecker(
        _ => Task.FromResult((200, "not json")),
        fallback: _ => Task.FromResult((0, "")),
        delay: (_, _) => Task.CompletedTask)
        .CheckAsync("0.10.2", forceFresh: true);
    AssertEq(UpdateState.CheckFailed, badBody.State);
    Assert(badBody.Message.Contains("jawab samajh nahi aya") &&
           !badBody.Message.Contains("bad JSON"),
        "kharab jawab Roman Urdu: " + badBody.Message);

    // Source pin: banner font khud recover, app khud dobara
    // check schedule karti hai, English ex.Message nahi dikhta.
    var theme = Read("src", "PcAgent.App", "Theme.cs");
    Assert(theme.Contains("FreshFont()") &&
           theme.Contains("Parameter is not valid"),
        "WrapLabel kharab font khud badle");
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(main.Contains("RomanUrduFailure(ex)") &&
           main.Contains("_updateBackgroundRetries") &&
           main.Contains("30_000") &&
           !main.Contains("\"Update check fail: \" + ex.Message"),
        "app Roman Urdu + khud dobara check");
    var checker = Read("src", "PcAgent.Core", "UpdateChecker.cs");
    Assert(checker.Contains("MaxAttempts = 3") &&
           checker.Contains("FallbackAsync") &&
           !checker.Contains("\"Update check fail: \" + ex.Message"),
        "core 3 koshishen + fallback, English error nahi");
});


// ---------- v0.10.7 poora task patti lagatar ----------
TestAsync("poora task v0.10.7: commands darmiyan patti timer button lagatar, mukammal report chhupe", async () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    AssertEq("0.15.0", Read("VERSION").Trim());
    AssertEq(TimeSpan.FromSeconds(90),
        WorkStatusTracker.BetweenCommandsGrace);

    var now = new DateTimeOffset(2026, 12, 28, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    // Pehli command 10 second, toggle ON.
    var id = tracker.Begin("PageCommand recheck",
        "Dashboard", 1, 42, id: "cmd-1",
        groupKey: "PageCommand recheck",
        workNameExplicit: true, progressExplicit: true);
    Assert(tracker.ToggleShowWorkInFront(), "toggle ON");
    now = now.AddSeconds(10);
    tracker.CompleteCommand(id, 1, 42,
        progressExplicit: true);
    // Commands ke darmiyan 60 second: patti/button/timer
    // lagatar, toggle ON barqarar, ruka nahi lagega.
    now = now.AddSeconds(60);
    var snap = tracker.Snapshot();
    Assert(snap.PillVisible && snap.ViewWorkButtonVisible &&
           snap.TimerRunning && snap.BetweenCommands,
        "darmiyan patti timer button lagatar");
    AssertEq(WorkPillState.Working, snap.State);
    AssertEq("Kaam jaari hai", snap.Label);
    AssertEq("1:10", snap.ElapsedText);
    Assert(snap.ShowWorkInFront, "toggle darmiyan barqarar");
    AssertEq("Background", snap.ViewWorkButtonText);
    AssertEq("1/42", snap.ProgressText);
    Assert(snap.DetailLine.Contains("Agla step"),
        snap.DetailLine);
    // Agli command auto naam ke saath: wahi task, timer
    // reset nahi, kaam ka naam nahi badla, gintee wazeh.
    var id2 = tracker.Begin("Screen ki tasveer li",
        null, null, null, id: "cmd-2");
    AssertEq(id, id2);
    now = now.AddSeconds(5);
    snap = tracker.Snapshot();
    AssertEq("PageCommand recheck", snap.WorkName);
    AssertEq("1:15", snap.ElapsedText);
    AssertEq("1/42", snap.ProgressText);
    Assert(!snap.BetweenCommands &&
           snap.ViewWorkButtonVisible, "agli command jaari");
    // Command fail: task band nahi, peeli wajah, button +
    // timer lagatar; agli command wahin se jaari.
    tracker.FailCommand(id2, "page jawab nahi de raha",
        1, 42, progressExplicit: true);
    now = now.AddSeconds(30);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Paused, snap.State);
    Assert(snap.PillVisible && snap.ViewWorkButtonVisible &&
           snap.TimerRunning && snap.BetweenCommands,
        "fail ke baad bhi patti lagatar");
    Assert(snap.Reason.Contains("jawab nahi"), snap.Reason);
    AssertEq("1:45", snap.ElapsedText);
    tracker.Begin("Mouse chalaya", "All Pages", 2, 42,
        id: "cmd-3", progressExplicit: true);
    now = now.AddSeconds(15);
    tracker.CompleteCommand(id, 2, 42,
        progressExplicit: true);
    // Asal mukammal signal: report kul/asal/ruka wajah
    // samet. Commands darmiyan waqt asal kaam hai, ruka
    // nahi (v0.14.0 foreground); sirf fail wala waqfa
    // ruka gina gaya. Button band.
    tracker.CompleteTask(42, 42);
    snap = tracker.Snapshot();
    AssertEq(WorkPillState.Completed, snap.State);
    AssertEq("2:00", snap.ElapsedText);
    AssertEq("1:30", snap.ActiveText);
    AssertEq("0:30", snap.PausedText);
    Assert(snap.PillVisible && !snap.ViewWorkButtonVisible &&
           !snap.TimerRunning && !snap.ShowWorkInFront,
        "mukammal report, button band, toggle reset");
    Assert(snap.TimeReport.Contains("page jawab nahi") &&
           !snap.TimeReport.Contains(
               "commands ke darmiyan agla step"),
        snap.TimeReport);
    now = now.AddSeconds(9);
    Assert(!tracker.Snapshot().PillVisible,
        "report ke baad patti chhup jaye");

    // Khamoshi hadd: koi agli command/final signal na aye
    // to mukammal report (kul aakhri command tak), phir
    // chhup. Darmiyan patti latki nahi rahegi.
    var idle = new WorkStatusTracker(() => now);
    var iid = idle.Begin("Chhota kaam", "Step", null, null,
        id: "c1");
    now = now.AddSeconds(20);
    idle.CompleteCommand(iid);
    now = now.AddSeconds(89);
    Assert(idle.Snapshot().BetweenCommands,
        "hadd se pehle jaari");
    now = now.AddSeconds(2);
    snap = idle.Snapshot();
    // Khamoshi mukammal ka saboot nahi: patti jhoot
    // "Mukammal ho gaya" nahi kahegi.
    AssertEq(WorkPillState.Paused, snap.State);
    Assert(snap.Reason.Contains("confirm nahi"), snap.Reason);
    AssertEq("0:20", snap.ElapsedText);
    Assert(snap.PillVisible &&
           !snap.ViewWorkButtonVisible,
        "idle ruka report dikhe");
    now = now.AddSeconds(9);
    Assert(!idle.Snapshot().PillVisible,
        "idle report ke baad chhup");

    // Wazeh doosra task darmiyan aye to naya timer/naam,
    // toggle background se shuru.
    var other = new WorkStatusTracker(() => now);
    var oid = other.Begin("Pehla task", "Step", null, null,
        id: "o1", groupKey: "Pehla task",
        workNameExplicit: true);
    Assert(other.ToggleShowWorkInFront(), "ON pehla");
    now = now.AddSeconds(10);
    other.CompleteCommand(oid);
    now = now.AddSeconds(10);
    other.Begin("Doosra task", "Step", null, null,
        id: "o2", groupKey: "Doosra task",
        workNameExplicit: true);
    snap = other.Snapshot();
    AssertEq("Doosra task", snap.WorkName);
    AssertEq("0:00", snap.ElapsedText);
    Assert(!snap.ShowWorkInFront,
        "naya task background se");

    // Asal dispatcher: do commands darmiyan jaari, aakhri
    // par workFinal se mukammal report.
    var liveNow = now;
    var live = new WorkStatusTracker(() => liveNow);
    var (dispatcher, _, _) = MakeDispatcher(workStatus: live);
    var first = await dispatcher.DispatchAsync(
        CommandObj.Create("gui.batch", new
        {
            workName = "Poora task",
            actions = new object[]
            {
                new { action = "wait", ms = 1 },
            },
        }));
    Assert(first.Ok, first.Error?.Message);
    liveNow = liveNow.AddSeconds(45);
    snap = live.Snapshot();
    Assert(snap.BetweenCommands && snap.PillVisible &&
           snap.ViewWorkButtonVisible,
        "dispatcher darmiyan lagatar");
    AssertEq("0:45", snap.ElapsedText);
    var last = await dispatcher.DispatchAsync(
        CommandObj.Create("gui.batch", new
        {
            workName = "Poora task",
            workFinal = true,
            actions = new object[]
            {
                new { action = "wait", ms = 1 },
            },
        }));
    Assert(last.Ok, last.Error?.Message);
    snap = live.Snapshot();
    AssertEq(WorkPillState.Completed, snap.State);
    AssertEq("0:45", snap.ElapsedText);
    Assert(snap.PillVisible &&
           !snap.ViewWorkButtonVisible,
        "workFinal mukammal report");
    liveNow = liveNow.AddSeconds(9);
    Assert(!live.Snapshot().PillVisible,
        "workFinal report ke baad chhup");
    // Source pin: final signal sirf wazeh jagah se.
    var dispatcherSrc = Read("src", "PcAgent.Core",
        "Dispatcher.cs");
    Assert(dispatcherSrc.Contains("workFinal") &&
           dispatcherSrc.Contains("CompleteCommand") &&
           dispatcherSrc.Contains("FailCommand") &&
           dispatcherSrc.Contains("CommandTypes.TaskComplete"),
        "dispatcher poora task signal");
});

// ---------- v0.11.0 element-first operator + speed ----------
Test("ui v0.11.0: matching exact naam, type, chhota element pehle", () =>
{
    var els = new List<UiElementInfo>
    {
        new("Settings page container", "", "Pane", "", 0, 0, 800, 600,
            true, false, false, false, Array.Empty<string>(), null, 1, 0),
        new("Settings", "", "Button", "", 10, 10, 100, 40,
            true, false, false, false, new[] { "invoke" }, null, 3, 1),
        new("Settings", "", "Text", "", 10, 60, 100, 20,
            true, false, false, false, Array.Empty<string>(), null, 3, 2),
    };
    var hit = UiMatching.FindOne(els,
        new UiQuery(Name: "Settings", ControlType: "Button"));
    Assert(hit is not null && hit.ControlType == "Button");
    AssertEq(1682, new UiElementInfo("Bell", "", "Button", "",
        1660, 230, 44, 40, true, false, false, false,
        Array.Empty<string>(), null, 0, 0).CenterX);
});

Test("ui v0.11.0: coordinate mapping 150% scale andaza nahi", () =>
{
    // Screenshot 1280 wide (1920 physical, 150%): image y=167
    // asal physical y=250 (topbar), bookmarks wala ghalat y nahi.
    var (x, y) = CoordinateMap.ImageToPhysical(
        1130, 167, 1280, 720, 1920, 1080);
    AssertEq(1695, x);
    AssertEq(250, y);
    AssertEq((1920, 1080),
        CoordinateMap.LogicalToPhysical(1280, 720, 1.5));
    AssertEq((1280, 720),
        CoordinateMap.PhysicalToLogical(1920, 1080, 1.5));
});

Test("ui v0.11.0: typing readback pehla harf gira pakarta hai", () =>
{
    Assert(TypingVerify.Exact("localhost", "localhost"));
    Assert(!TypingVerify.Exact("ocalhost", "localhost"));
    Assert(TypingVerify.Explain("ocalhost", "localhost")
        .Contains("pehla harf"));
    Assert(TypingVerify.Appended("hello world", "hello ", "world"));
});

TestAsync("ui v0.11.0: ui.click naam se, coordinate nahi", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var result = await dispatcher.DispatchAsync(
        CommandObj.Create("ui.click", new { name = "Notifications" }));
    Assert(result.Ok, result.Error?.Message);
    Assert(os.UiActions.Contains("click:Notifications"));
    Assert(!os.Calls.Contains("mouse.click"),
        "coordinate click nahi hona chahiye");
});

TestAsync("ui v0.11.0: ui.type readback exact, password mana", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var ok = await dispatcher.DispatchAsync(
        CommandObj.Create("ui.type",
            new { name = "Search", text = "Settings", clear = true }));
    Assert(ok.Ok, ok.Error?.Message);
    Assert(ok.Data!.ToJsonString().Contains("readbackExact\":true"),
        ok.Data.ToJsonString());
    var bad = await dispatcher.DispatchAsync(
        CommandObj.Create("ui.type",
            new { name = "Password", text = "secret123" }));
    Assert(!bad.Ok, "password field type mana hona chahiye");
});

TestAsync("ui v0.11.0: coordinate click expectName mismatch par rukta hai", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    // y176 bookmarks wali ghalti: wahan Notifications nahi hai.
    var result = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click",
            new { x = 1682, y = 176, expectName = "Notifications" }));
    Assert(!result.Ok, "ghalat jagah click nahi hona chahiye");
    Assert(!os.Calls.Contains("mouse.click"));
    var good = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click",
            new { x = 1682, y = 250, expectName = "Notifications" }));
    Assert(good.Ok, good.Error?.Message);
    Assert(good.Data!.ToJsonString().Contains("elementUnderPoint"));
});

TestAsync("ui v0.11.0: ui.batch local steps, verify, ek roundtrip", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var result = await dispatcher.DispatchAsync(
        CommandObj.Create("ui.batch", new
        {
            steps = new object[]
            {
                new { action = "find", name = "Settings" },
                new { action = "click", name = "Settings",
                      expectText = "Settings" },
                new { action = "type", name = "Search",
                      text = "Settings", clear = true },
                new { action = "assertText", text = "Settings" },
                new { action = "waitFor", name = "Notifications",
                      timeoutMs = 2000 },
            },
        }));
    Assert(result.Ok, result.Error?.Message);
    var json = result.Data!.ToJsonString();
    Assert(json.Contains("\"completed\":5"), json);
    Assert(json.Contains("\"roundtrips\":1"), json);
    Assert(json.Contains("firstStepMs"), json);
});

TestAsync("ui v0.11.0: ui.batch fail par resumeFrom + screenshot saboot", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var result = await dispatcher.DispatchAsync(
        CommandObj.Create("ui.batch", new
        {
            steps = new object[]
            {
                new { action = "click", name = "Settings" },
                new { action = "click", name = "Ghayab Button" },
                new { action = "click", name = "Notifications" },
            },
        }));
    Assert(!result.Ok, "aadha batch kamyab nahi lagna chahiye");
    var json = result.Data!.ToJsonString();
    Assert(json.Contains("\"failedIndex\":1"), json);
    Assert(json.Contains("\"resumeFrom\":1"), json);
    Assert(json.Contains("screenshotOnFail"), json);
    Assert(!os.UiActions.Contains("click:Notifications"),
        "fail ke baad agla step nahi chalna chahiye");
});

TestAsync("search v0.11.0: pc.search parallel, gintee + waqt", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    var result = await dispatcher.DispatchAsync(
        CommandObj.Create("pc.search", new { query = "capcut" }));
    Assert(result.Ok, result.Error?.Message);
    var json = result.Data!.ToJsonString();
    Assert(json.Contains("CapCut"), json);
    Assert(json.Contains("firstResultMs"), json);
    Assert(json.Contains("sourceTimingsMs"), json);
    var setting = await dispatcher.DispatchAsync(
        CommandObj.Create("pc.search", new { query = "display" }));
    Assert(setting.Data!.ToJsonString()
        .Contains("ms-settings:display"), setting.Data.ToJsonString());
});

Test("search v0.11.0: ranking + settings catalog + cache TTL", () =>
{
    AssertEq(100, SearchRank.Score("CapCut", "capcut"));
    Assert(SearchRank.Score("CapCut", "cap") >
           SearchRank.Score("My CapCut Video", "cap"));
    AssertEq(-1, SearchRank.Score("CapCut", "xyz"));
    Assert(SettingsCatalog.Search("wifi").Count >= 0);
    var now = DateTimeOffset.UtcNow;
    var cache = new TtlCache<string>(TimeSpan.FromMinutes(1),
        () => now);
    cache.Set("index");
    Assert(cache.TryGet(out var v) && v == "index");
    now = now.AddMinutes(2);
    Assert(!cache.TryGet(out _), "TTL ke baad taza index");
});


Test("login v0.11.0: sliding renewal, fresh nahi barhta, 7 din hadd", () =>
{
    var t0 = DateTimeOffset.UtcNow;
    var now = t0;
    var session = new LoginSessionState(() => now);
    session.MarkLoggedIn("s1", t0, t0.AddHours(15),
        t0.AddMinutes(30), "aa***@gmail.com");
    now = t0.AddHours(10);
    Assert(session.TouchActivity(now), "activity par barhna chahiye");
    AssertEq(now.AddHours(15), session.ExpiresAt!.Value);
    Assert(!session.IsFresh(now), "fresh dobara nahi milta");
    for (int h = 12; h <= 156; h += 12)
    {
        now = t0.AddHours(h);
        session.TouchActivity(now);
    }
    AssertEq(t0.AddDays(7), session.ExpiresAt!.Value);
    now = t0.AddDays(8);
    Assert(!session.IsLoggedIn(now), "7 din baad password lazmi");
});

// ---------- v0.11.1 offline jad: make-before-break ----------
Test("offline v0.11.1: probe 2s, replacement, abort 6s, log spam band, watchdog", () =>
{
    var now = DateTimeOffset.UtcNow;
    // Bari send/ack-grace wali khamoshi par probe bhi nahi.
    Assert(!RelayReconnect.ShouldProbeForSilence(
        now, now.AddSeconds(-30), sendInProgress: true, 0, null),
        "bari send par probe nahi");
    Assert(!RelayReconnect.ShouldProbeForSilence(now,
        now.AddSeconds(-10), false, 500_000,
        now.AddSeconds(-10)), "ack-grace mein probe nahi");
    // Degraded line offline nahi kehti, wajah saaf hai.
    var deg = RelayReconnect.DegradedReport(
        TimeSpan.FromSeconds(2.5), 2670);
    Assert(deg.Contains("offline nahi kiya") &&
           deg.Contains("2670ms"), deg);
    // Supervisor: loop mare to restart, Stop/generation par nahi.
    Assert(RelayReconnect.ShouldRestartSupervisor(false, true));
    Assert(!RelayReconnect.ShouldRestartSupervisor(true, true));
    Assert(!RelayReconnect.ShouldRestartSupervisor(false, false));
    // Watchdog auto-restart hadd: window nazar aye tab hi,
    // 10 minute mein 3 dafa, phir dialog; waqt guzre to reset.
    var clockNow = DateTimeOffset.UtcNow;
    var guard = new StartupGuard(
        TempDir("guard-v0111"), () => clockNow);
    Assert(!guard.TryClaimAutoRestart(windowShown: false),
        "startup crash par auto-restart nahi");
    Assert(guard.TryClaimAutoRestart(true));
    Assert(guard.TryClaimAutoRestart(true));
    Assert(guard.TryClaimAutoRestart(true));
    Assert(!guard.TryClaimAutoRestart(true),
        "3 ke baad crash loop band");
    guard.BeginLaunch();
    Assert(!guard.TryClaimAutoRestart(true),
        "nayi launch hadd reset nahi karti (crash loop band)");
    clockNow = clockNow.AddMinutes(11);
    Assert(guard.TryClaimAutoRestart(true),
        "window guzarne par hadd reset");
    // Source pins: make-before-break asal code mein hai.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    // Windows checkout CRLF kar deta hai, Linux LF rakhta hai.
    // Source pins ka maqsad code ki tartib hai, line ending nahi:
    // dono ko LF par normalize karke check karo.
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(
            new[] { root }.Concat(parts).ToArray()))
            .Replace("\r\n", "\n");
    var relay = Read("src", "PcAgent.App", "RelayClient.cs");
    Assert(relay.Contains("new { type = \"ping\", seq }") &&
           relay.Contains("RttStatsText") &&
           relay.Contains("StartReplacement") &&
           relay.Contains("PromoteReplacement") &&
           relay.Contains("CancelReplacementPrimaryAlive") &&
           relay.Contains("SuperviseHeartbeatAsync") &&
           relay.Contains("relay.degraded") &&
           relay.Contains("relay.swap") &&
           relay.Contains("_reportedOnline") &&
           relay.Contains("security: false"),
        "seq ping + RTT + replacement/swap + throttled log pin");
    // relay.offline sirf transition wali jagah se: heartbeat/
    // send-timeout mein alag offline line nahi (4719 lines jad).
    AssertEq(1, relay.Split("LogRelay(\"relay.offline\"").Length - 1,
        "relay.offline log sirf ek transition jagah par");
    var logic = Read("relay", "src", "logic.js");
    Assert(logic.Contains("socketStaleMs: 10 * 1000") &&
           logic.Contains("touchThrottleMs") &&
           logic.IndexOf("msg.type === 'ping'",
               StringComparison.Ordinal) <
           logic.IndexOf("this.prune();\n\n    switch",
               StringComparison.Ordinal) &&
           logic.Contains("changed"),
        "relay ping fast-path prune se pehle + touch throttle");
    var worker = Read("relay", "src", "worker.js");
    Assert(worker.Contains("auth par persist SKIP") &&
           worker.Contains("outcome.changed"),
        "worker auth persist skip, login sirf material change");
    var program = Read("src", "PcAgent.App", "Program.cs");
    Assert(program.Contains("TryClaimAutoRestart") &&
           program.Contains("--restart-after-crash"),
        "crash par khud restart-after-crash, hadd ke saath");
    AssertEq("0.15.0", File.ReadAllText(
        Path.Combine(root, "VERSION")).Trim());
});


Test("advance v0.12.0: plan Roman Urdu, pehla step saboot, sensitive blocked", () =>
{
    var plan = TaskPlanner.Plan("Settings kholo");
    Assert(!plan.Blocked && plan.Intent == "open", plan.Intent);
    Assert(plan.Steps[0].Action == "search",
        "pehla step saboot wala");
    var click = TaskPlanner.Plan("\"Save\" dabao");
    Assert(click.Intent == "click" &&
        click.Steps[0].Action == "digest" &&
        click.Steps[^1].Action == "click");
    var search = TaskPlanner.Plan("Drettera dhoondo");
    Assert(search.Intent == "search" &&
        search.Steps[0].Target!.Contains("Drettera"));
    var unknown = TaskPlanner.Plan("kuch ajeeb sa karo");
    Assert(unknown.Intent == "unknown" &&
        unknown.Steps.All(s => s.Action is "digest" or "search"),
        "samajh na aye to andha action nahi");
    var sensitive = TaskPlanner.Plan("password likho");
    Assert(sensitive.Blocked && sensitive.Steps.Count == 0);
});

Test("advance v0.12.0: screen yaad diff, window guard, cache, recovery", () =>
{
    UiElementInfo El(string n) => new(n, "", "Button", "",
        0, 0, 10, 10, true, false, false, false,
        Array.Empty<string>(), null, 0, 0);
    var disp = new UiDisplayInfo(1920, 1080, 1.5, 0, 0);
    var before = new UiDigest("PageCommand", "chrome", disp,
        new[] { El("Settings"), El("Home") }, false, null);
    var after = new UiDigest("PageCommand", "chrome", disp,
        new[] { El("Settings"), El("Updates") }, false, null);
    var diff = ScreenMemory.Compare(before, after);
    Assert(!diff.WindowChanged &&
        diff.Added.Contains("Updates") &&
        diff.Removed.Contains("Home"), diff.Summary);
    Assert(ScreenMemory.Fingerprint(before) !=
        ScreenMemory.Fingerprint(after));
    Assert(ScreenMemory.WindowGuard(before,
        "PageCommand", null) is null);
    Assert(ScreenMemory.WindowGuard(before,
        "CapCut", null)!.Contains("action nahi kiya"));
    var cache = new DigestCache();
    var now = DateTimeOffset.UtcNow;
    cache.Put(before, now);
    Assert(cache.TryGet(now.AddMilliseconds(100), out _));
    Assert(!cache.TryGet(now.AddSeconds(2), out _),
        "purana digest cache se nahi");
    cache.Invalidate();
    Assert(!cache.TryGet(now, out _));
    Assert(Recovery.AlternateNames("Settings")
        .Contains("Tazimaat"));
    Assert(Recovery.Ladder(actionAlreadyRan: true)
        .SequenceEqual(new[] { "verify", "report" }),
        "chal chuka action dobara nahi");
    var report = AdvanceReport.Build("Settings kholo",
        new[] { "search", "open" }, new[] { "search" },
        new[] { "open" }, null, 120, 1);
    Assert(report.Contains("Kya samjha") &&
        report.Contains("Ho gaya (1)") &&
        report.Contains("Baqi (1)"));
});

Test("design v0.12.0: colourful heroes alag rang, dark palette contrast", () =>
{
    var heroes = UiLayout.PageHeroes;
    Assert(heroes.Select(h => h.From).Distinct().Count() >= 8,
        "har page ka apna rang, sab ek pheeka nahi");
    Assert(heroes.All(h => h.From != h.To),
        "gradient dono kinare alag");
    Assert(UiLayout.Luminance(UiLayout.DarkContentBg) < 0.2 &&
        UiLayout.Luminance(UiLayout.DarkInk) > 0.8,
        "dark mein text saaf");
    Assert(UiLayout.Luminance(UiLayout.ContentBg) > 0.8 &&
        UiLayout.Luminance(UiLayout.Ink) < 0.2,
        "light mein text saaf");
    Assert(UiLayout.SectionAccents.Length >= 12 &&
        UiLayout.SectionAccent("health") == "#10B981");
    // 150% scaling auto-fit hisaab barqarar.
    Assert(UiLayout.FitsWithoutCutoff(1920, 1.5));
    var shell = UiLayout.ShellLayoutFor(1920, 1.5);
    Assert(shell.CenterLogical > 400, "chat jagah kata nahi");
});

Test("gpu v0.13.0: pehchan vendor VRAM encoder, Unknown sach", () =>
{
    var nv = GpuCompute.MakeDevice(
        "NVIDIA GeForce RTX 4060", 8L << 30, "560.94");
    Assert(nv.Vendor == "NVIDIA" && nv.Dedicated &&
        nv.Encoder == "NVENC" && nv.VramText == "8.0 GB");
    var intel = GpuCompute.MakeDevice(
        "Intel(R) UHD Graphics 620", 0, "31.0");
    Assert(intel.Vendor == "Intel" && !intel.Dedicated &&
        intel.Encoder == "QuickSync" &&
        intel.VramText == "Unknown");
    var amd = GpuCompute.MakeDevice(
        "AMD Radeon RX 6600", 8L << 30, null);
    Assert(amd.Encoder == "AMF" && amd.DriverVersion == "Unknown");
    var basic = GpuCompute.MakeDevice(
        "Microsoft Basic Display Adapter", 0, null);
    Assert(GpuCompute.Best(new[] { basic }) is null,
        "basic adapter GPU nahi gina jata");
    Assert(GpuCompute.Best(new[] { intel, nv })!.Name
        .Contains("RTX"), "dedicated GPU pehle");
});

Test("gpu v0.13.0: CPU/GPU/Auto faisla, GPU na ho CPU fallback", () =>
{
    var nv = GpuCompute.MakeDevice(
        "NVIDIA GeForce RTX 4060", 8L << 30, "560.94");
    var none = Array.Empty<GpuDevice>();
    var d = GpuCompute.Decide("gpu", none, "video");
    Assert(d.Effective == "cpu" && !d.GpuAvailable &&
        d.Reason.Contains("nahi mila"), d.Reason);
    Assert(GpuCompute.Decide("cpu", new[] { nv }, "video")
        .Effective == "cpu");
    Assert(GpuCompute.Decide("gpu", new[] { nv }, "video")
        .Effective == "gpu");
    Assert(GpuCompute.Decide("auto", new[] { nv }, "video")
        .Effective == "gpu", "auto video GPU");
    Assert(GpuCompute.Decide("auto", new[] { nv }, "general")
        .Effective == "cpu", "auto chhota kaam CPU sach");
    Assert(GpuCompute.Decide("auto", new[] { nv }, "video",
        cpuMs: 900, gpuMs: 200).Effective == "gpu",
        "naap tez GPU");
    Assert(GpuCompute.Decide("auto", new[] { nv }, "video",
        cpuMs: 100, gpuMs: 400).Effective == "cpu",
        "naap slow GPU to CPU fallback");
    Assert(GpuCompute.NormalizeMode("GARBAGE") == "auto");
    var (on, _, note) = GpuCompute.UiState(none);
    Assert(!on && note.Contains("nahi mila"),
        "GPU na ho button band wajah");
    Assert(GpuCompute.UiState(new[] { nv }).GpuButtonEnabled);
});

Test("gpu v0.13.0: Windows preference + settings pasand save", () =>
{
    Assert(GpuCompute.PreferenceValue("gpu") ==
        "GpuPreference=2;");
    Assert(GpuCompute.PreferenceValue("cpu") ==
        "GpuPreference=1;");
    Assert(GpuCompute.ParsePreference("GpuPreference=2;") ==
        "gpu");
    Assert(GpuCompute.ParsePreference(null) == "auto");
    Assert(GpuCompute.CapCutGuide.Length >= 3);
    var s = new AgentSettings { ComputeMode = "GPU" };
    s.Normalize();
    Assert(s.ComputeMode == "gpu" && s.CapCutGpuHighPerf);
    s.ComputeMode = "ajeeb";
    s.Normalize();
    Assert(s.ComputeMode == "auto", "kharab mode auto");
    Assert(CommandTypes.All.Contains(CommandTypes.GpuStatus));
    var remote = new CommandObj
    {
        Type = CommandTypes.GpuSetMode, Origin = "chat",
    };
    Assert(OriginGate.LocalOnlyViolation(remote, out _) is
        not null, "gpu pasand remote se nahi badalti");
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }
            .Concat(parts).ToArray()));
    AssertEq("0.15.0", Read("VERSION").Trim());
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(main.Contains("CPU / GPU — speed pasand") &&
        main.Contains("CapCut ko GPU do"),
        "Settings mein GPU card asal hai");
    var win = Read("src", "PcAgent.App", "WindowsOsLayer.cs");
    Assert(win.Contains("UserGpuPreferences") &&
        win.Contains("HardwareInformation.qwMemorySize"),
        "asal registry pehchan + preference");
});

Test("v0.13.1: GPU naam kata nahi, plan target baghair quotes", () =>
{
    var intel = GpuCompute.MakeDevice(
        "Intel(R) UHD Graphics 620", 0, "32.0.101.7088");
    var (on, btn, note) = GpuCompute.UiState(new[] { intel });
    Assert(on && btn.Contains("Intel(R) UHD Graphics 620"),
        "button par poora naam: " + btn);
    Assert(note.Contains("Intel(R) UHD Graphics 620"),
        "note mein bhi poora naam: " + note);
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }
            .Concat(parts).ToArray()));
    AssertEq("0.15.0", Read("VERSION").Trim());
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(main.Contains("WrapText = true") &&
        main.Contains("ButtonRow(_gpuModeCpu, _gpuModeAuto)"),
        "GPU apni poori row wrap ke saath");
    var theme = Read("src", "PcAgent.App", "Theme.cs");
    Assert(theme.Contains("TextFormatFlags.WordBreak"),
        "wrap paint, ellipsis nahi");
    // Plan target kamzori fix
    var c1 = TaskPlanner.Plan("Settings button dabao");
    Assert(c1.Intent == "click" &&
        c1.Steps[^1].Target == "Settings",
        "target: " + c1.Steps[^1].Target);
    var c2 = TaskPlanner.Plan("GPU wala button click karo");
    Assert(c2.Steps[^1].Target == "GPU",
        "target: " + c2.Steps[^1].Target);
    var c3 = TaskPlanner.Plan("click Export");
    Assert(c3.Steps[^1].Target == "Export");
    var ty = TaskPlanner.Plan("search box mein hello likho");
    Assert(ty.Intent == "type" &&
        ty.Steps[^1].Text == "hello" &&
        ty.Steps[^1].Target == "search box",
        $"field={ty.Steps[^1].Target} text={ty.Steps[^1].Text}");
    var ty2 = TaskPlanner.Plan("hello likho");
    Assert(ty2.Steps[^1].Text == "hello");
    var op = TaskPlanner.Plan("CapCut kholo");
    Assert(op.Steps[^1].Target == "CapCut");
    var notVerb = TaskPlanner.Plan("openai check karo");
    Assert(notVerb.Intent == "check",
        "openai ke andar open verb nahi: " + notVerb.Intent);
});


Test("areaC gpu: Basic/Remote exclude, bench dawa sach text", () =>
{
    // VRAM likha ho tab bhi Basic/Remote GPU nahi.
    var basic = GpuCompute.MakeDevice(
        "Microsoft Basic Display Adapter", 8L << 30, null);
    var remote = GpuCompute.MakeDevice(
        "Microsoft Remote Display Adapter", 8L << 30, null);
    Assert(GpuCompute.IsExcludedAdapter(basic.Name) &&
        GpuCompute.IsExcludedAdapter(remote.Name));
    Assert(GpuCompute.Best(new[] { basic, remote }) is null,
        "Basic/Remote akelay hon to GPU nahi mila");
    var intel = GpuCompute.MakeDevice(
        "Intel(R) UHD Graphics 620", 0, "31.0");
    Assert(GpuCompute.Best(new[] { basic, intel })!.Name
        .Contains("Intel"), "asal GPU Basic par jeetay");
    Assert(!GpuCompute.UiState(new[] { basic, remote })
        .GpuButtonEnabled, "GPU button band");
    // Bench naap nahi hota — text dawa nahi karta.
    var auto = GpuCompute.Decide("auto", new[] { intel },
        "video");
    Assert(auto.Reason.Contains("Bench naap abhi nahi") &&
        !auto.Reason.Contains("tez hoga"), auto.Reason);
    Assert(GpuCompute.UiState(new[] { intel }).Note
        .Contains("speed ka dawa nahi"));
    Assert(GpuCompute.PreferenceDetail("auto")
        .Contains("wapas Auto"));
    Assert(!GpuCompute.PreferenceDetail("auto")
        .Contains("high-performance"));
});

TestAsync("areaC gpu: CPU chunne CapCut preference wapas Auto", async () =>
{
    var settings = new AgentSettings
    {
        LoginEmail = "aamir@gmail.com",
        ComputeMode = "gpu",
    };
    var (dispatcher, os, _) = MakeDispatcher(settings: settings);
    os.CapCutPreference = "gpu";
    var cpu = await dispatcher.DispatchAsync(
        CommandObj.Create("gpu.setMode", new { mode = "cpu" },
            origin: "local"), local: true);
    Assert(cpu.Ok, cpu.Error?.Message);
    Assert(os.PreferenceCalls.SequenceEqual(new[] { "auto" }),
        "CPU par preference Auto: " +
        string.Join(",", os.PreferenceCalls));
    Assert(os.CapCutPreference == "auto");
    Assert(cpu.Data!.ToJsonString().Contains("wapas Auto"),
        cpu.Data.ToJsonString());
    // GPU chunne par high-performance wapas.
    var gpu = await dispatcher.DispatchAsync(
        CommandObj.Create("gpu.setMode", new { mode = "gpu" },
            origin: "local"), local: true);
    Assert(gpu.Ok, gpu.Error?.Message);
    Assert(os.PreferenceCalls[^1] == "gpu");
    // GPU na ho (sirf Basic/Remote) to CapCut GPU preference
    // nahi lagti, wajah saaf.
    os.GpuDevicesList = new List<GpuDevice>
    {
        GpuCompute.MakeDevice(
            "Microsoft Basic Display Adapter", 8L << 30, null),
        GpuCompute.MakeDevice(
            "Microsoft Remote Display Adapter", 8L << 30, null),
    };
    int before = os.PreferenceCalls.Count;
    var apply = await dispatcher.DispatchAsync(
        CommandObj.Create("gpu.applyCapCut", null,
            origin: "local"), local: true);
    Assert(apply.Ok, apply.Error?.Message);
    Assert(os.PreferenceCalls.Count == before,
        "bina GPU preference nahi lagi");
    Assert(apply.Data!.ToJsonString()
        .Contains("GPU nahi mila"), apply.Data.ToJsonString());
    // gpu.status bench sach: purani settings value bhi naap
    // nahi banti.
    settings.GpuBenchCpuMs = 900;
    settings.GpuBenchGpuMs = 100;
    var status = await dispatcher.DispatchAsync(
        CommandObj.Create("gpu.status"));
    var json = status.Data!.ToJsonString();
    Assert(json.Contains("\"benchCpuMs\":null") &&
        json.Contains("Bench naap abhi nahi hota"), json);
    Assert(json.Contains("\"excluded\":true"), json);
    Assert(json.Contains("\"gpuAvailable\":false"), json);
});

Test("areaC plan: mat/na negation block, kholo na mana nahi", () =>
{
    foreach (var hukum in new[]
    {
        "Settings mat kholo", "CapCut na kholo",
        "yeh mat karo", "Save dabao mat",
        "CapCut band mat karo", "file save na karo",
        "neeche scroll mat karo",
    })
    {
        var plan = TaskPlanner.Plan(hukum);
        Assert(plan.Blocked && plan.Intent == "negated" &&
            plan.Steps.Count == 0,
            hukum + " -> " + plan.Intent);
    }
    // Aakhir wala na = zara, mana nahi.
    var please = TaskPlanner.Plan("CapCut kholo na");
    Assert(!please.Blocked && please.Intent == "open",
        please.Intent);
    var mile = TaskPlanner.Plan(
        "CapCut kholo, na mile to batao");
    Assert(!mile.Blocked && mile.Intent == "open",
        mile.Intent);
});

Test("areaC plan: verb forms khol do/dabana/band/save/scroll", () =>
{
    var khol = TaskPlanner.Plan("CapCut khol do");
    Assert(khol.Intent == "open" &&
        khol.Steps[^1].Target == "CapCut",
        khol.Intent + "/" + khol.Steps[^1].Target);
    var dabana = TaskPlanner.Plan("Save button dabana hai");
    Assert(dabana.Intent == "click" &&
        dabana.Steps[^1].Target == "Save",
        dabana.Intent + "/" + dabana.Steps[^1].Target);
    var band = TaskPlanner.Plan("CapCut band karo");
    Assert(band.Intent == "close" &&
        band.Steps[^1].Action == "close" &&
        band.Steps[^1].Target == "CapCut",
        band.Intent + "/" + band.Steps[^1].Target);
    var save = TaskPlanner.Plan("file save karo");
    Assert(save.Intent == "save" &&
        save.Steps[^1].Target == "Save", save.Intent);
    var scroll = TaskPlanner.Plan("neeche scroll karo");
    Assert(scroll.Intent == "scroll" &&
        scroll.Steps[^1].Target == "down", scroll.Intent);
    var up = TaskPlanner.Plan("upar scroll karo");
    Assert(up.Intent == "scroll" &&
        up.Steps[^1].Target == "up", up.Intent);
});

Test("areaC plan: sensitive word boundary, facebook login/passcode", () =>
{
    var foot = TaskPlanner.Plan("footpath check karo");
    Assert(!foot.Blocked && foot.Intent == "check",
        "footpath mein otp nahi: " + foot.Intent);
    Assert(TaskPlanner.Plan("otp likho").Blocked);
    Assert(TaskPlanner.Plan("facebook login karo").Blocked,
        "facebook login block");
    Assert(TaskPlanner.Plan("passcode likho").Blocked,
        "passcode block");
    Assert(TaskPlanner.Plan("password likho").Blocked);
});

Test("areaC plan: type text filler se kharab nahi, do mein field sahi", () =>
{
    var t1 = TaskPlanner.Plan(
        "search box mein the cat likho");
    Assert(t1.Steps[^1].Text == "the cat" &&
        t1.Steps[^1].Target == "search box",
        $"text={t1.Steps[^1].Text} field={t1.Steps[^1].Target}");
    var t2 = TaskPlanner.Plan(
        "search box mein do likh do");
    Assert(t2.Steps[^1].Text == "do" &&
        t2.Steps[^1].Target == "search box",
        $"text={t2.Steps[^1].Text} field={t2.Steps[^1].Target}");
    var t3 = TaskPlanner.Plan(
        "name field mein Aamir likh do");
    Assert(t3.Steps[^1].Text == "Aamir" &&
        t3.Steps[^1].Target == "name field",
        $"text={t3.Steps[^1].Text} field={t3.Steps[^1].Target}");
    var t4 = TaskPlanner.Plan("the quick brown fox likho");
    Assert(t4.Steps[^1].Text == "the quick brown fox",
        t4.Steps[^1].Text ?? "null");
    var t5 = TaskPlanner.Plan("type the cat in search box");
    Assert(t5.Steps[^1].Text == "the cat" &&
        t5.Steps[^1].Target == "search box",
        $"text={t5.Steps[^1].Text} field={t5.Steps[^1].Target}");
    var t6 = TaskPlanner.Plan(
        "note mein likho ke ghar mein hoon");
    Assert(t6.Steps[^1].Text == "ghar mein hoon" &&
        t6.Steps[^1].Target == "note",
        $"text={t6.Steps[^1].Text} field={t6.Steps[^1].Target}");
});

Test("areaC speed: digest cache hit shart + collect hadd", () =>
{
    UiElementInfo El(string n, int i) => new(n, "", "Button",
        "", 0, 0, 10, 10, true, false, false, false,
        Array.Empty<string>(), null, 0, i);
    var disp = new UiDisplayInfo(1920, 1080, 1.5, 0, 0);
    var now = DateTimeOffset.UtcNow;
    // Chhoti screen (30 element, truncated nahi): baray max
    // par bhi hit — purani shart kabhi hit nahi deti thi.
    var small = new UiDigest("W", "p", disp,
        Enumerable.Range(0, 30).Select(i => El("E" + i, i))
            .ToList(), false, null);
    var cache = new DigestCache();
    cache.Put(small, now);
    Assert(cache.TryGetFor(500, now.AddMilliseconds(100),
        out var hit) && hit.Elements.Count == 30);
    // Truncated chhota digest baray max par hit nahi.
    var trunc = new UiDigest("W", "p", disp,
        Enumerable.Range(0, 50).Select(i => El("E" + i, i))
            .ToList(), true, null);
    cache.Put(trunc, now);
    int hitsBefore = cache.Hits;
    Assert(!cache.TryGetFor(500, now.AddMilliseconds(100),
        out _), "truncated 50, max 500 hit nahi");
    Assert(cache.Hits == hitsBefore,
        "miss par hit gintee nahi barhti");
    Assert(cache.TryGetFor(50, now.AddMilliseconds(100),
        out _), "truncated 50, max 50 hit");
    // Zyada elements: max tak trim, max paar nahi.
    var big = new UiDigest("W", "p", disp,
        Enumerable.Range(0, 500).Select(i => El("E" + i, i))
            .ToList(), true, null);
    cache.Put(big, now);
    Assert(cache.TryGetFor(50, now.AddMilliseconds(100),
        out var trimmed) && trimmed.Elements.Count == 50 &&
        trimmed.Truncated);
    // Collect hadd max ke hisaab se.
    AssertEq(200, UiMatching.CollectLimit(50));
    AssertEq(2000, UiMatching.CollectLimit(500));
    AssertEq(100, UiMatching.CollectLimit(10));
    AssertEq(2500, UiMatching.CollectLimit(5000));
});

TestAsync("areaC speed: batch before/after digest sirf zaroorat", async () =>
{
    // Bina guard/diff: batch koi before/after digest nahi
    // leta (wait step khud bhi digest nahi leta).
    var (d1, os1, _) = MakeDispatcher();
    var plain = await d1.DispatchAsync(
        CommandObj.Create("ui.batch", new
        {
            steps = new object[]
            {
                new { action = "wait", ms = 1 },
            },
        }));
    Assert(plain.Ok, plain.Error?.Message);
    Assert(!os1.Calls.Contains("ui.digest"),
        "plain batch digest nahi: " +
        string.Join(",", os1.Calls));
    Assert(plain.Data!.ToJsonString()
        .Contains("\"screenDiff\":null"));
    // screenDiff manga to before+after dono.
    var (d2, os2, _) = MakeDispatcher();
    var diff = await d2.DispatchAsync(
        CommandObj.Create("ui.batch", new
        {
            screenDiff = true,
            steps = new object[]
            {
                new { action = "wait", ms = 1 },
            },
        }));
    Assert(diff.Ok, diff.Error?.Message);
    AssertEq(2, os2.Calls.Count(c => c == "ui.digest"),
        "diff par before+after");
    Assert(diff.Data!.ToJsonString().Contains("screenDiff") &&
        !diff.Data.ToJsonString()
            .Contains("\"screenDiff\":null"));
    // Sirf guard: pehle wala ek digest, after wala nahi.
    var (d3, os3, _) = MakeDispatcher();
    var guard = await d3.DispatchAsync(
        CommandObj.Create("ui.batch", new
        {
            expectWindow = "PageCommand",
            steps = new object[]
            {
                new { action = "wait", ms = 1 },
            },
        }));
    Assert(guard.Ok, guard.Error?.Message);
    AssertEq(1, os3.Calls.Count(c => c == "ui.digest"),
        "guard par sirf before digest");
});

Test("areaC source pin: UIA cache asal, CapCut button GPU check, refresh layout", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }
            .Concat(parts).ToArray()));
    AssertEq("0.15.0", Read("VERSION").Trim(),
        "version bump nahi");
    var uia = Read("src", "PcAgent.App", "UiAutomationLayer.cs");
    Assert(uia.Contains("GetUpdatedCache(cache)") &&
        uia.Contains("GetFirstChild(el, cache)") &&
        uia.Contains("GetNextSibling(child, cache)") &&
        uia.Contains("TryGetCachedPattern") &&
        uia.Contains("el.Cached") &&
        uia.Contains("CollectLimit(maxElements)"),
        "CacheRequest asal istemal + collect hadd");
    Assert(!uia.Contains("_ = cached"),
        "cache bana kar phenkna khatam");
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(main.Contains("_capcutGpuBtn.Enabled = enabled") &&
        main.Contains("GpuCompute.Best(devices) is null") &&
        main.Contains("GpuCompute.ModeAuto") &&
        main.Contains("GetPreferredSize(") &&
        main.Contains("PerformLayout()"),
        "CapCut button GPU check + CPU Auto + refresh layout");
});



// ---------- area A: login/relay/STOP jad fixes ----------

Test("areaA settings: ek saath saves lock + unique tmp, file saaf", () =>
{
    var dir = TempDir("areaA-settings-save");
    var path = Path.Combine(dir, "settings.json");
    var results = new bool[32];
    Parallel.For(0, results.Length, i =>
    {
        results[i] = new AgentSettings
        {
            DeviceId = "dev-" + i,
            DeviceName = "PC-" + i,
        }.Save(path);
    });
    Assert(results.All(r => r), "sab concurrent saves kamyab");
    var loaded = AgentSettings.Load(path);
    Assert(loaded.DeviceId.StartsWith("dev-"),
        "aakhri save ki poori file, aadhi nahi: " + loaded.DeviceId);
    AssertEq(0, Directory.GetFiles(dir, "*.tmp").Length,
        "tmp files peeche nahi rahein");
});

Test("areaA login: startup STOP ON ho to mehfooz session revoke", () =>
{
    var dir = TempDir("areaA-stop-startup");
    var path = Path.Combine(dir, "login.json");
    var login = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path));
    Assert(login.SetupLocal(
        "aamir@gmail.com", "password123", "password123").Ok);
    Assert(login.Session.IsLoggedIn());
    // Restart, STOP persisted ON: session wapas nahi ana chahiye.
    var logs = new List<string>();
    var stopped = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path),
        logEvent: (evt, _) => logs.Add(evt),
        emergencyStopped: true);
    Assert(stopped.IsConfigured, "credential mehfooz rehta hai");
    Assert(!stopped.Session.IsLoggedIn(),
        "STOP ON + login ON ek saath nahi");
    Assert(logs.Contains("login_session_revoked_stop"),
        string.Join(",", logs));
    var saved = new ProtectedJsonStore<LoginCredentialDocument>(path)
        .Load();
    AssertEq("", saved.SessionId, "mehfooz session file se saaf");
    // Dobara ON ke baad aam login chalega.
    Assert(stopped.LoginLocal("aamir@gmail.com", "password123").Ok);
    Assert(stopped.Session.IsLoggedIn());
    // STOP OFF restart par session barqarar (purana rule).
    var restarted = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(path));
    Assert(restarted.Session.IsLoggedIn(),
        "STOP OFF ho to session mehfooz wapas");
});

Test("areaA login: session persist nakami log + status, khamosh nahi", () =>
{
    var dir = TempDir("areaA-persist-fail");
    var path = Path.Combine(dir, "login.json");
    int protectCalls = 0;
    bool failProtect = false;
    byte[] Protect(byte[] b)
    {
        protectCalls++;
        // Pehli save (credential) theek, session save nakam.
        if (failProtect || protectCalls > 1)
            throw new InvalidOperationException("dpapi band");
        return b;
    }
    var logs = new List<string>();
    var now = DateTimeOffset.UtcNow;
    var login = new LoginService(
        new ProtectedJsonStore<LoginCredentialDocument>(
            path, Protect, b => b),
        clock: () => now,
        logEvent: (evt, _) => logs.Add(evt));
    var setup = login.SetupLocal(
        "aamir@gmail.com", "password123", "password123");
    Assert(setup.Ok, setup.Message);
    Assert(setup.Message.Contains("mehfooz save nahi"),
        "message mein warning: " + setup.Message);
    Assert(login.SessionPersistFailed, "status flag on");
    Assert(login.PersistStatusText.Length > 0, "status line hai");
    Assert(logs.Contains("login_session_persist_failed"),
        string.Join(",", logs));
    // Save theek ho jaye to renewal par warning khatam.
    failProtect = false;
    protectCalls = 0;
    // Protect ab pehli call par theek hai; renewal save chalega.
    now = now.AddHours(10);
    Assert(login.Session.TouchActivity(now), "sliding renewal");
    Assert(!login.SessionPersistFailed,
        "kamyab save par warning saaf");
    // Clear nakami: logout par file mein purana session reh
    // jaye to flag/log, dobara logout par retry kamyab.
    failProtect = true;
    login.Logout();
    Assert(login.SessionPersistFailed, "clear nakami flag");
    failProtect = false;
    protectCalls = 0;
    login.Logout();
    Assert(!login.SessionPersistFailed, "clear retry kamyab");
    var saved = new ProtectedJsonStore<LoginCredentialDocument>(path)
        .Load();
    AssertEq("", saved.SessionId, "purana session file se saaf");
});

Test("areaA relay: benign error offline nahi, auth reject lamba backoff", () =>
{
    Assert(RelayReconnect.IsBenignRelayError("unknown_message_type"));
    Assert(RelayReconnect.IsBenignRelayError("already_authenticated"));
    Assert(!RelayReconnect.IsBenignRelayError("bad_device_token"));
    Assert(RelayReconnect.IsAuthRejectCode("unknown_device"));
    Assert(RelayReconnect.IsAuthRejectCode("bad_device_token"));
    Assert(!RelayReconnect.IsAuthRejectCode("unknown_message_type"));
    AssertEq(RelayReconnect.AuthRejectBackoffMs,
        RelayReconnect.WaitMs(100, 4003,
            authRejectedOrTokenMissing: true));
    Assert(RelayReconnect.AuthRejectBackoffMs >= 30_000,
        "lamba backoff");
    // Aam reconnect tez hi rehta hai.
    AssertEq(100, RelayReconnect.WaitMs(100, null));
    AssertEq(RelayReconnect.ReplacedWaitMs,
        RelayReconnect.WaitMs(100, 4000));
});

Test("areaA source pins: renewal relay, freshUntil, STOP tasdeeq", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(
            new[] { root }.Concat(parts).ToArray()))
            .Replace("\r\n", "\n");
    var host = Read("src", "PcAgent.App", "AgentHost.cs");
    Assert(host.Contains(
               "LoginSession.Renewed += _ => SendLoginStatusToRelay()"),
        "sliding renewal par relay ko login_status");
    Assert(host.Contains("freshUntilMs") &&
           host.Contains("emergencyStopped: Stop.IsStopped"),
        "fresh expiry alag + startup STOP session revoke");
    var relay = Read("src", "PcAgent.App", "RelayClient.cs");
    Assert(relay.Contains("freshUntil =") &&
           relay.Contains("IsBenignRelayError(code)") &&
           relay.Contains("conn.AuthRejected || conn.TokenMissing"),
        "relay freshUntil + benign offline jhoot nahi + lamba backoff");
    var main = Read("src", "PcAgent.App", "MainForm.cs");
    int tasdeeq = main.IndexOf("STOP ki tasdeeq",
        StringComparison.Ordinal);
    int stopCall = main.IndexOf("_host.Stop.Stop();",
        StringComparison.Ordinal);
    Assert(tasdeeq >= 0 && stopCall > tasdeeq &&
           main.Contains("MessageBoxDefaultButton.Button2") &&
           main.Contains("jawab != DialogResult.Yes"),
        "STOP pehle tasdeeq, default Nahi, phir stop");
});


// ---------- area B: patti/click/typing jad fix ----------
Test("area B patti: Region dispose, Show se pehle Place", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }
            .Concat(parts).ToArray())).Replace("\r\n", "\n");
    AssertEq("0.15.0", Read("VERSION").Trim());
    var pill = Read("src", "PcAgent.App", "StatusPillForm.cs");
    // Purana Region dispose hota hai (GDI leak nahi), paint
    // clip clone bhi.
    Assert(pill.Contains("old?.Dispose()") &&
           pill.Contains("using var oldClip = g.Clip"),
        "Region/clip dispose leak band");
    // PlacePill Show se pehle: default jagah ki jhalak nahi.
    int place = pill.IndexOf("PlacePill(forcePlace);",
        StringComparison.Ordinal);
    int show = pill.IndexOf("if (!Visible) Show();",
        StringComparison.Ordinal);
    Assert(place >= 0 && show > place,
        "Show se pehle Place");
});

Test("area B timer: lambi akeli command jhooti paused nahi, batch stall ruka", () =>
{
    var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    // Akeli lambi command: progress expected nahi, 5 minute
    // khamoshi par bhi Working, paused kabhi nahi.
    var id = tracker.Begin("Shell command", "Export chal raha",
        id: "c1", expectProgress: false);
    now = now.AddMinutes(5);
    var snap = tracker.Snapshot();
    AssertEq(WorkPillState.Working, snap.State);
    AssertEq("5:00", snap.ElapsedText);
    AssertEq("0:00", snap.PausedText);
    tracker.CompleteCommand(id);
    // Batch: har step progress expected hai, stall par ruka
    // wajah ke saath (purana usool barqarar).
    var batch = new WorkStatusTracker(() => now);
    var bid = batch.Begin("Batch kaam", "Step 1", 0, 10,
        id: "b1", groupKey: "Batch kaam",
        workNameExplicit: true, expectProgress: true);
    now = now.AddSeconds(65);
    snap = batch.Snapshot();
    AssertEq(WorkPillState.Paused, snap.State);
    Assert(snap.Reason.Contains("progress nahi"), snap.Reason);
    batch.Progress(bid, 1, 10, "Step 2");
    AssertEq(WorkPillState.Working, batch.Snapshot().State);
});

Test("area B timer: groupKey khali alag kaam purane timer mein join nahi", () =>
{
    var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    // Pehla kaam groupKey khali, darmiyan mein doosra khali
    // groupKey wala kaam: naya timer, purana join nahi.
    var id = tracker.Begin("Pehla kaam", "Step", id: "c1");
    now = now.AddSeconds(40);
    tracker.CompleteCommand(id);
    now = now.AddSeconds(10);
    var id2 = tracker.Begin("Doosra kaam", "Step", id: "c2");
    Assert(id != id2, "alag session");
    var snap = tracker.Snapshot();
    AssertEq("Doosra kaam", snap.WorkName);
    AssertEq("0:00", snap.ElapsedText);
    tracker.CompleteCommand(id2);
    // Khali groupKey purane par wazeh naya task bhi alag.
    now = now.AddSeconds(30);
    tracker.Begin("Wazeh task", "Step", id: "c3",
        groupKey: "Wazeh task", workNameExplicit: true);
    snap = tracker.Snapshot();
    AssertEq("Wazeh task", snap.WorkName);
    AssertEq("0:00", snap.ElapsedText);
    // Wazeh task ke andar khali groupKey step wahi task
    // jaari rakhta hai (timer reset nahi).
    now = now.AddSeconds(20);
    tracker.CompleteCommand(snap.StepName == "" ? null : "c3");
    now = now.AddSeconds(5);
    tracker.Begin("Screen ki tasveer li", null, id: "c4");
    snap = tracker.Snapshot();
    AssertEq("Wazeh task", snap.WorkName);
    AssertEq("0:25", snap.ElapsedText);
});

TestAsync("area B fast-lane: digest/find/search patti session nahi banate", async () =>
{
    var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    var (dispatcher, _, _) = MakeDispatcher(workStatus: tracker);
    // Akelay fast-lane command: na patti, na session.
    Assert((await dispatcher.DispatchAsync(
        CommandObj.Create("ui.digest"))).Ok);
    Assert((await dispatcher.DispatchAsync(
        CommandObj.Create("ui.find",
            new { name = "Settings" }))).Ok);
    Assert((await dispatcher.DispatchAsync(
        CommandObj.Create("pc.search",
            new { query = "capcut" }))).Ok);
    var snap = tracker.Snapshot();
    Assert(!snap.PillVisible && !snap.ViewWorkButtonVisible &&
           snap.ElapsedText == "0:00",
        "fast-lane se session nahi bana");
    // Chal rahe task ke darmiyan fast-lane task ko nahi
    // chhedega: naam/gintee/darmiyan halat wahi.
    var batch = await dispatcher.DispatchAsync(
        CommandObj.Create("gui.batch", new
        {
            workName = "Poora task",
            actions = new object[]
            {
                new { action = "wait", ms = 1 },
                new { action = "wait", ms = 1 },
            },
        }));
    Assert(batch.Ok, batch.Error?.Message);
    now = now.AddSeconds(30);
    Assert((await dispatcher.DispatchAsync(
        CommandObj.Create("ui.digest"))).Ok);
    Assert((await dispatcher.DispatchAsync(
        CommandObj.Create("pc.search",
            new { query = "capcut" }))).Ok);
    snap = tracker.Snapshot();
    AssertEq("Poora task", snap.WorkName);
    Assert(snap.BetweenCommands && snap.PillVisible,
        "task darmiyan barqarar");
    AssertEq("0:30", snap.ElapsedText);
});

TestAsync("area B click: image coordinate conversion production params + region dims", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    // Full screenshot 1280x720 (1920x1080 physical, 150%):
    // image (1130,167) -> physical (1695,250).
    var full = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new
        {
            imageX = 1130, imageY = 167,
            imageWidth = 1280, imageHeight = 720,
            expectName = "Notifications",
        }));
    Assert(full.Ok, full.Error?.Message);
    AssertEq((1695, 250),
        (os.LastMouseClick!.Value.X, os.LastMouseClick.Value.Y));
    Assert(full.Data!.ToJsonString()
        .Contains("\"convertedFromImage\":true"),
        full.Data.ToJsonString());
    // Region screenshot: origin (100,200), region 800x600,
    // image 400x300, point (100,50) -> (300,300).
    var region = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new
        {
            imageX = 100, imageY = 50,
            imageWidth = 400, imageHeight = 300,
            regionWidth = 800, regionHeight = 600,
            originX = 100, originY = 200,
        }));
    Assert(region.Ok, region.Error?.Message);
    AssertEq((300, 300),
        (os.LastMouseClick!.Value.X, os.LastMouseClick.Value.Y));
    // x/y image point ke tor par bhi (image dims ke saath).
    var xy = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new
        {
            x = 640, y = 360,
            imageWidth = 1280, imageHeight = 720,
        }));
    Assert(xy.Ok, xy.Error?.Message);
    AssertEq((960, 540),
        (os.LastMouseClick!.Value.X, os.LastMouseClick.Value.Y));
    // Adhooray dims / image se bahir point: click nahi.
    int clicksBefore = os.Calls.Count(c => c == "mouse.click");
    var badDims = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new
        { imageX = 10, imageY = 10 }));
    Assert(!badDims.Ok, "dims baghair image click mana");
    var outside = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new
        {
            imageX = 1280, imageY = 10,
            imageWidth = 1280, imageHeight = 720,
        }));
    Assert(!outside.Ok, "image se bahir point mana");
    var halfRegion = await dispatcher.DispatchAsync(
        CommandObj.Create("mouse.click", new
        {
            imageX = 10, imageY = 10,
            imageWidth = 400, imageHeight = 300,
            regionWidth = 800,
        }));
    Assert(!halfRegion.Ok, "aadha region mana");
    AssertEq(clicksBefore,
        os.Calls.Count(c => c == "mouse.click"));
    // Screenshot result region dims deta hai (resize se
    // pehle walay), image dims alag.
    var shot = await dispatcher.DispatchAsync(
        CommandObj.Create("screen.screenshot", new
        {
            x = 100, y = 200, width = 800, height = 600,
            maxWidth = 400,
        }));
    Assert(shot.Ok, shot.Error?.Message);
    var shotJson = shot.Data!.ToJsonString();
    Assert(shotJson.Contains("\"width\":400") &&
           shotJson.Contains("\"height\":300") &&
           shotJson.Contains("\"regionWidth\":800") &&
           shotJson.Contains("\"regionHeight\":600") &&
           shotJson.Contains("\"originX\":100") &&
           shotJson.Contains("\"originY\":200"), shotJson);
    // gui.batch click action mein bhi image params chalein.
    var batch = await dispatcher.DispatchAsync(
        CommandObj.Create("gui.batch", new
        {
            actions = new object[]
            {
                new
                {
                    action = "click", imageX = 1130,
                    imageY = 167, imageWidth = 1280,
                    imageHeight = 720,
                },
            },
        }));
    Assert(batch.Ok, batch.Error?.Message);
    AssertEq((1695, 250),
        (os.LastMouseClick!.Value.X, os.LastMouseClick.Value.Y));
    // Pure hisaab region ke saath.
    AssertEq((300, 300), CoordinateMap.ImageRegionToPhysical(
        100, 50, 400, 300, 100, 200, 800, 600));
});

Test("area B click: under null andha nahi, right/double Enter fallback nahi", () =>
{
    UiElementInfo El(string name, string id, int x, int y,
        int w, int h, bool off = false) => new(name, id,
        "Button", "", x, y, w, h, true, off, false, false,
        Array.Empty<string>(), null, 0, 0);
    var info = El("Save", "saveBtn", 100, 100, 80, 40);
    // Under wahi element: center click (right/double bhi).
    AssertEq(ClickFallback.CenterClick, UiClickPlan.Decide(
        "right", 1, info, El("Save", "saveBtn", 100, 100, 80, 40)).Action);
    AssertEq(ClickFallback.CenterClick, UiClickPlan.Decide(
        "left", 2, info, El("Save", "", 110, 110, 20, 20)).Action);
    // Under null: andha center click kabhi nahi; left single
    // Enter, right/double saaf refuse.
    AssertEq(ClickFallback.KeyboardEnter, UiClickPlan.Decide(
        "left", 1, info, null).Action);
    AssertEq(ClickFallback.Refuse, UiClickPlan.Decide(
        "right", 1, info, null).Action);
    AssertEq(ClickFallback.Refuse, UiClickPlan.Decide(
        "left", 2, info, null).Action);
    // Under doosra element: wahi usool.
    var other = El("Delete", "delBtn", 100, 100, 80, 40);
    AssertEq(ClickFallback.KeyboardEnter, UiClickPlan.Decide(
        "left", 1, info, other).Action);
    AssertEq(ClickFallback.Refuse, UiClickPlan.Decide(
        "right", 1, info, other).Action);
    AssertEq(ClickFallback.Refuse, UiClickPlan.Decide(
        "left", 2, info, other).Action);
    // Khali naam walay alag element same nahi bante.
    Assert(!UiMatching.SameElement(
        El("", "", 0, 0, 80, 40), El("", "", 500, 500, 80, 40)),
        "khali naam pehchan nahi");
    // Offscreen right click bhi refuse, Enter nahi.
    AssertEq(ClickFallback.Refuse, UiClickPlan.Decide(
        "right", 1, El("Save", "s", 0, 0, 80, 40, off: true),
        null).Action);
    // Source pin: purana andha rasta gaya.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var uia = File.ReadAllText(Path.Combine(dir!.FullName,
        "src", "PcAgent.App", "UiAutomationLayer.cs"));
    Assert(uia.Contains("UiClickPlan.Decide") &&
           !uia.Contains("same || under is null"),
        "under null andha click gaya");
});

TestAsync("area B typing: 200 truncation overwrite nahi, append repair before mehfooz, focus mismatch Ctrl+A nahi, readback poll", async () =>
{
    // 200 se lambi before value: expected/repair poori
    // before samet, kata hua hissa kabhi overwrite nahi.
    var before = new string('a', 250);
    AssertEq(before + "XYZ",
        TypingPlan.Expected(false, before, "XYZ"));
    AssertEq(before + "XYZ",
        TypingPlan.RepairText(false, before, "XYZ"));
    // Append round2 repair sirf naya text nahi.
    AssertEq("purana naya",
        TypingPlan.RepairText(false, "purana ", "naya"));
    // Before maloom nahi / newline wala: repair null,
    // Ctrl+A nahi chalega.
    Assert(TypingPlan.Expected(false, null, "x") is null);
    Assert(TypingPlan.RepairText(false, null, "x") is null);
    Assert(TypingPlan.RepairText(false, "line1\nline2", "x")
        is null, "newline before keyboard repair mana");
    AssertEq("x", TypingPlan.RepairText(true, before, "x"));
    // Focus match: wahi element / inner editor haan, doosri
    // field / null / password nahi.
    UiElementInfo Field(string name, string id, int x, int y,
        int w, int h, bool pw = false) => new(name, id, "Edit",
        "", x, y, w, h, true, false, true, pw,
        new[] { "value" }, "", 0, 0);
    var target = Field("Search", "searchBox", 400, 230, 300, 40);
    Assert(UiMatching.FocusMatches(target,
        Field("Search", "searchBox", 400, 230, 300, 40)));
    Assert(UiMatching.FocusMatches(target,
        Field("", "", 402, 232, 296, 36)), "inner editor");
    Assert(!UiMatching.FocusMatches(target,
        Field("Address", "addr", 400, 400, 300, 40)),
        "doosri field mismatch");
    Assert(!UiMatching.FocusMatches(target, null));
    Assert(!UiMatching.FocusMatches(target,
        Field("Search", "searchBox", 400, 230, 300, 40,
            pw: true)), "password focus kabhi match nahi");
    // Readback poll: sust value teesri read par exact.
    var values = new Queue<string?>(
        new[] { "purana ", "purana na", "purana naya" });
    var poll = await ReadbackPoll.UntilExactAsync(
        () => Task.FromResult(values.Dequeue()),
        "purana naya", timeoutMs: 1000, intervalMs: 100,
        CancellationToken.None, _ => Task.CompletedTask);
    Assert(poll.Exact && poll.Reads == 3, "poll exact");
    var timeout = await ReadbackPoll.UntilExactAsync(
        () => Task.FromResult<string?>("adhoora"),
        "poora", timeoutMs: 200, intervalMs: 100,
        CancellationToken.None, _ => Task.CompletedTask);
    Assert(!timeout.Exact && timeout.Last == "adhoora" &&
           timeout.Reads == 3, "poll hadd par rukay");
    // Dispatcher keyboard.type readback exact saboot.
    var (dispatcher, os, _) = MakeDispatcher();
    var typed = await dispatcher.DispatchAsync(
        CommandObj.Create("keyboard.type",
            new { text = "Settings" }));
    Assert(typed.Ok, typed.Error?.Message);
    Assert(typed.Data!.ToJsonString()
        .Contains("\"readbackExact\":true"),
        typed.Data.ToJsonString());
    // Source pin: Windows layer poori value, focus confirm,
    // poll; kata digest value before nahi banta.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }
            .Concat(parts).ToArray()));
    var uia = Read("src", "PcAgent.App", "UiAutomationLayer.cs");
    Assert(uia.Contains("string? beforeFull = SafeValue(el)") &&
           uia.Contains("TypingPlan.RepairText") &&
           uia.Contains("UiMatching.FocusMatches") &&
           uia.Contains("ReadbackPoll.UntilExactAsync") &&
           uia.Contains("valueTruncated") &&
           !uia.Contains("string before = info.Value"),
        "typing jad fix source mein");
    var win = Read("src", "PcAgent.App", "WindowsOsLayer.cs");
    Assert(win.Contains("rx, ry, rw, rh"),
        "screenshot region dims return");
});

// ---------- v0.14.0 STOP + devices version ----------
Test("v0.14.0: STOP patti visible, timer paused, gintee band, saaf halat", () =>
{
    var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    // Kaam na ho tab bhi STOP saaf dikhe, button nahi.
    tracker.SetExternal(stopped: true, offline: false);
    var snap = tracker.Snapshot();
    Assert(snap.PillVisible && !snap.TimerRunning &&
           !snap.ViewWorkButtonVisible &&
           snap.State == WorkPillState.Stopped &&
           snap.Label == "STOP hai" &&
           snap.Reason.Contains("Dobara ON"),
        "kaam baghair STOP halat saaf");
    tracker.SetExternal(stopped: false, offline: false);
    Assert(!tracker.Snapshot().PillVisible,
        "Dobara ON + kaam na ho to patti chhup jaye");

    var id = tracker.Begin("Video batch", "Export", 3, 10);
    now = now.AddSeconds(30);
    tracker.Progress(id, 4, 10, "Export");
    tracker.SetExternal(stopped: true, offline: false);
    now = now.AddMinutes(5);
    // STOP doran progress/step/complete sab band.
    tracker.Progress(id, 9, 10, "Agla step");
    tracker.UpdateStep(id, "Agla step", 9, 10);
    tracker.Complete(id);
    snap = tracker.Snapshot();
    Assert(snap.PillVisible && !snap.TimerRunning &&
           snap.State == WorkPillState.Stopped &&
           snap.Label == "STOP hai" &&
           snap.ProgressText == "4/10" &&
           snap.StepName == "Export" &&
           snap.ElapsedText == "0:30" &&
           snap.PausedText == "0:00" &&
           snap.StoppedText == "5:00",
        $"STOP freeze: {snap.ProgressText} {snap.ElapsedText} " +
        $"{snap.PausedText} {snap.StoppedText}");
    var payload = System.Text.Json.JsonSerializer.Serialize(
        snap.ToPayload());
    Assert(payload.Contains("\"timerRunning\":false") &&
           payload.Contains("\"pillVisible\":true") &&
           payload.Contains("\"stoppedText\":\"5:00\""),
        payload);
    // Dobara ON: timer wahin se jaari, jump nahi, gintee
    // phir barh sakti hai.
    tracker.SetExternal(stopped: false, offline: false);
    now = now.AddSeconds(10);
    snap = tracker.Snapshot();
    Assert(snap.TimerRunning && snap.PillVisible &&
           snap.ElapsedText == "0:40" &&
           snap.StoppedText == "5:00" &&
           snap.PauseEvents!.Any(e =>
               e.Reason.Contains("STOP hai") &&
               e.DurationText == "5:00"),
        "Dobara ON par wahin se jaari");
    tracker.Progress(id, 5, 10, "Export");
    AssertEq("5/10", tracker.Snapshot().ProgressText);
    // Source pin: auth par asal version relay ko jaye.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }
            .Concat(parts).ToArray()));
    AssertEq("0.15.0", Read("VERSION").Trim());
    var relayClient = Read("src", "PcAgent.App",
        "RelayClient.cs");
    Assert(relayClient.Contains("appVersion = AppVersion.Current") &&
           relayClient.Contains(
               "deviceName = _host.Settings.DeviceName"),
        "auth par appVersion/deviceName jaye");
});


Test("design area E: 150% kata fix, rail label, modal/right fit, normal size", () =>
{
    // 1920x1080 150% maximized: logical 1280, client height
    // ~1010-1040 physical. Rail: brand + 10 label button +
    // STOP/Settings sab fit, Settings icon poora.
    foreach (var heightPx in new[] { 1000, 1010, 1040, 1080 })
    {
        var fit = UiLayout.RailFit(heightPx, 1.5);
        Assert(fit.AllFit, $"rail fit {heightPx}px 150%");
        Assert(fit.ButtonHeight >= 40,
            "rail button icon+label ke liye kaafi");
        var total = fit.BrandHeight +
            10 * (fit.ButtonHeight + 4) + fit.BottomHeight;
        Assert(total <= heightPx / 1.5 + 0.5,
            $"rail total {total} <= {heightPx / 1.5}");
    }
    foreach (var item in UiLayout.RailItems)
    {
        Assert(item.Short.Length is > 0 and <= 8,
            item.Id + " short label rail mein fit");
        // 7.5pt par ~4.6 logical px/char, button 64 chaura.
        Assert(item.Short.Length * 4.6 <=
            UiLayout.RailButtonSize - 6,
            item.Id + " label kata nahi");
    }
    // Settings modal: content chauraai Relay/Pair/Login/Update
    // ke liye kaafi; list Help/Log out samet modal ke andar.
    var (mw, mh) = UiLayout.SettingsModalSizeFor(1920, 1040, 1.5);
    AssertEq(980, mw);
    AssertEq(600, mh);
    var content = mw - UiLayout.SettingsListWidth;
    AssertEq(752, content);
    var stack = UiLayout.SettingsStackLogical(1920, 1040, 1.5);
    AssertEq(720, stack);
    // SettingRow: control column 55% mein 200 button + margin,
    // Relay box ko 300+ jagah.
    var controlCol = (stack - UiLayout.CardPadding * 2) * 55 / 100;
    Assert(controlCol >= 200 + 12, "Pair/Login/Update poora");
    Assert(controlCol - 12 >= 300, "Relay URL box poora");
    Assert(UiLayout.SettingsMenuTotalHeight(
        UiLayout.SettingsMenuItems.Length) <= mh,
        "Help & support + Log out modal ke andar");
    // Wheel step chhota: beech card (GPU) par ruk sakta hai,
    // ek notch mein poora page jump nahi.
    Assert(UiLayout.ScrollStepLogical is >= 48 and <= 96);
    // Right panel: padding+scrollbar ke baad bhi tab label fit
    // (Health icon 17 + gap 7 + text ~40 <= tab chauraai).
    var rightContent = UiLayout.RightPanelContentLogical();
    AssertEq(263, rightContent);
    var tabW = (rightContent - 8 - 12) / 3;
    Assert(tabW >= 17 + 7 + 40, $"Health tab poora {tabW}");
    Assert(rightContent >= 240, "Today/Kharcha kata nahi");
    // Center stack asal hisaab: Health tiles chaaron ek row,
    // live paanchon ek row (GPU/TEMP saamne), buttons 3.
    var centerStack = UiLayout.CenterStackLogical(1920, 1.5);
    AssertEq(848, centerStack);
    AssertEq(4, UiLayout.TileColumnsFor(centerStack, 4));
    AssertEq(3, UiLayout.TileColumnsFor(centerStack, 13) > 3
        ? 3 : UiLayout.TileColumnsFor(centerStack, 13));
    AssertEq(5, UiLayout.LiveMetricColumns(
        centerStack - UiLayout.CardPadding * 2));
    var liveW = (centerStack - UiLayout.CardPadding * 2 -
        UiLayout.LiveMetricGap * 4) / 5;
    Assert(liveW >= 148, $"GPU/TEMP card chauraai {liveW}");
    AssertEq(3, UiLayout.ButtonColumnsFor(centerStack));
    AssertEq(2, UiLayout.QuickColumnsFor(centerStack));
    // Modal stack par grids tang hisaab se.
    AssertEq(3, UiLayout.LiveMetricColumns(
        stack - UiLayout.CardPadding * 2));
    // Normal size: button/score/tile oversized nahi.
    Assert(UiLayout.StopButtonHeight <= 52);
    Assert(UiLayout.PrimaryButtonHeight <= 44);
    Assert(UiLayout.SecondaryButtonHeight <= 40);
    Assert(UiLayout.CareScoreHeight <= 60);
    Assert(UiLayout.StatusTileHeight <= 80);
    Assert(UiLayout.SaveButtonWidth <= 220);
    // Colourful Home/Settings: settings hero slate nahi.
    var (_, setFrom, setTo) = UiLayout.PageHero("settings");
    Assert(setFrom != "#64748B" && setTo != "#334155",
        "Settings hero rang-daar");
    Assert(UiLayout.SectionAccent("settings") == "#6366F1");
    // Source pin: asal code mein label/scroll/cap/gradient hai.
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    Assert(dir is not null, "repo root mila");
    var root = dir!.FullName;
    var main = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "MainForm.cs"));
    foreach (var needle in new[]
             {
                 "AttachSmoothScroll", "RailFit",
                 "SettingsStackLogical", "CenterStackLogical",
                 "HorizontalScroll.Enabled = false",
                 "stack.MaximumSize", "FitListHeight",
                 "shortLabel", "GradientFrom",
             })
        Assert(main.Contains(needle), "area E code: " + needle);
    var theme = File.ReadAllText(Path.Combine(root,
        "src", "PcAgent.App", "Theme.cs"));
    foreach (var needle in new[]
             {
                 "ShortLabel", "IconSize",
                 "Sensor maloom nahi", "Accent",
             })
        Assert(theme.Contains(needle) || main.Contains(needle),
            "area E theme: " + needle);
    AssertEq("0.15.0",
        File.ReadAllText(Path.Combine(root, "VERSION")).Trim());
});


// ---------- area D foreground asal problems ----------
TestAsync("area D patti: pehli status command se visible, Step N/total gintee + asal naam, ruka na barhe", async () =>
{
    var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    int changed = 0;
    tracker.Changed += () => changed++;
    var (dispatcher, _, _) = MakeDispatcher(
        workStatus: tracker);
    // Pehli command hi status check hai wazeh work ke saath:
    // patti usi se bane, gintee 1/28, step naam asal.
    var first = await dispatcher.DispatchAsync(
        CommandObj.Create("status.ping", new
        {
            workName = "PC Agent complete check",
            workStep = "Step 1/28: Status check",
        }));
    Assert(first.Ok, first.Error?.Message);
    var snap = tracker.Snapshot();
    Assert(snap.PillVisible && snap.ViewWorkButtonVisible,
        "pehli command se patti + button");
    AssertEq("1/28", snap.ProgressText);
    AssertEq(1, snap.Completed);
    AssertEq(28, snap.Total);
    AssertEq("Status check", snap.StepName);
    Assert(snap.DetailLine.Contains("1/28") &&
           snap.DetailLine.Contains("Status check"),
        snap.DetailLine);
    Assert(changed > 0, "Changed event patti foran refresh");
    // Darmiyan 60s: ruka waqt bilkul na barhe, asal barhe,
    // step naam/gintee wahin.
    now = now.AddSeconds(60);
    snap = tracker.Snapshot();
    AssertEq("0:00", snap.PausedText);
    AssertEq("1:00", snap.ActiveText);
    AssertEq("1:00", snap.ElapsedText);
    AssertEq("Status check", snap.StepName);
    AssertEq("1/28", snap.ProgressText);
    Assert(!snap.DetailLine.Contains("ruka"),
        snap.DetailLine);
    // Agli fast-lane command (ui.digest) wazeh step ke saath
    // wahi task jaari kare, timer reset nahi.
    var digest = await dispatcher.DispatchAsync(
        CommandObj.Create("ui.digest", new
        {
            workName = "PC Agent complete check",
            workStep = "Step 2/28: Screen elements",
        }));
    Assert(digest.Ok, digest.Error?.Message);
    snap = tracker.Snapshot();
    AssertEq("1:00", snap.ElapsedText);
    AssertEq("2/28", snap.ProgressText);
    AssertEq("Screen elements", snap.StepName);
    AssertEq("0:00", snap.PausedText);
    // Batch andar ki gintee 3/3 task gintee 25/28 nahi
    // badlegi; action sub-step mein dikhega.
    var batch = await dispatcher.DispatchAsync(
        CommandObj.Create("gui.batch", new
        {
            workName = "PC Agent complete check",
            workStep = "Step 25/28: Batch check",
            actions = new object[]
            {
                new { action = "wait", ms = 1 },
                new { action = "wait", ms = 1 },
                new { action = "wait", ms = 1 },
            },
        }));
    Assert(batch.Ok, batch.Error?.Message);
    snap = tracker.Snapshot();
    AssertEq("25/28", snap.ProgressText);
    AssertEq("Batch check", snap.StepName);
    Assert(snap.SubStepName.Length > 0,
        "batch action sub-step: " + snap.SubStepName);
});

Test("area D timer: grace ke baad wahi naam wapas, reset/jump nahi; Samne/Background farq", () =>
{
    var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    var id = tracker.Begin("Complete check",
        "Step 5/28: Screenshot", id: "c1",
        groupKey: "Complete check", workNameExplicit: true);
    now = now.AddSeconds(30);
    tracker.CompleteCommand(id);
    // Grace paar: report, patti chhupne wali halat.
    now = now.AddSeconds(120);
    var snap = tracker.Snapshot();
    // Khamoshi par mukammal jhoot nahi: ruka + wajah.
    AssertEq(WorkPillState.Paused, snap.State);
    AssertEq("0:30", snap.ElapsedText);
    AssertEq("5/28", snap.ProgressText);
    // 10 minute baad wahi task wapas: timer wahin se jaari
    // (0:30), na 0 se reset, na gap jod kar jump.
    now = now.AddMinutes(10);
    var id2 = tracker.Begin("Complete check",
        "Step 6/28: Samne dekho check", id: "c2",
        groupKey: "Complete check", workNameExplicit: true);
    AssertEq(id, id2);
    snap = tracker.Snapshot();
    Assert(snap.PillVisible && snap.ViewWorkButtonVisible,
        "wapas aane par patti/button");
    AssertEq("0:30", snap.ElapsedText);
    AssertEq("6/28", snap.ProgressText);
    AssertEq("Samne dekho check", snap.StepName);
    AssertEq("0:00", snap.PausedText);
    // Samne dekho ON: showWorkInFront true, button
    // Background; phir OFF wapas Samne dekho. Timer wahin.
    Assert(!snap.ShowWorkInFront &&
           snap.ViewWorkButtonText == "Samne dekho",
        "default background");
    Assert(tracker.ToggleShowWorkInFront(), "Samne ON");
    snap = tracker.Snapshot();
    Assert(snap.ShowWorkInFront &&
           snap.ViewWorkButtonText == "Background" &&
           snap.ElapsedText == "0:30", "ON farq saaf");
    Assert(!tracker.ToggleShowWorkInFront(), "Background OFF");
    snap = tracker.Snapshot();
    Assert(!snap.ShowWorkInFront &&
           snap.ViewWorkButtonText == "Samne dekho",
        "OFF farq saaf");
    // Chal rahe task ke andar wahi naam ki command naya
    // timer nahi banayegi; andar wali khatam honay se task
    // darmiyan bhi nahi jayega jab bahar wali chal rahi ho.
    now = now.AddSeconds(20);
    tracker.Begin("Complete check",
        "Step 6/28: Status darmiyan", id: "c3",
        groupKey: "Complete check", workNameExplicit: true);
    snap = tracker.Snapshot();
    AssertEq("0:50", snap.ElapsedText);
    tracker.CompleteCommand("c3");
    snap = tracker.Snapshot();
    Assert(!snap.BetweenCommands && snap.PillVisible,
        "andar wali khatam, bahar wali jaari");
    AssertEq("0:50", snap.ElapsedText);
    tracker.CompleteCommand("c2");
    Assert(tracker.Snapshot().BetweenCommands,
        "sab khatam to darmiyan");
    // Parse saboot.
    var (step, done, total) =
        WorkStatusTracker.ParseStepProgress(
            "Step 12/28: Home screen");
    Assert(step == "Home screen" && done == 12 && total == 28,
        step);
    var (plain, d2, t2) =
        WorkStatusTracker.ParseStepProgress("Dashboard");
    Assert(plain == "Dashboard" && d2 is null && t2 is null);
});

Test("area D plan: multi hukum CapCut target sahi, dono hisse tartib se", () =>
{
    var plan = TaskPlanner.Plan(
        "CapCut kholo aur video check karo");
    Assert(!plan.Blocked, plan.BlockReason);
    Assert(plan.Steps.Any(st => st.Action == "open" &&
           st.Target == "CapCut"),
        "open target CapCut: " + string.Join(",",
            plan.Steps.Select(st =>
                st.Action + ":" + st.Target)));
    Assert(!plan.Steps.Any(st =>
           (st.Target ?? "").Contains("aur video")),
        "ghalat target nahi");
    Assert(plan.Steps.Any(st => st.Action == "assert" ||
           st.Action == "digest"),
        "check wala hissa bhi plan mein");
    var openAt = plan.Steps.First(st =>
        st.Action == "open").Index;
    var checkAt = plan.Steps.Last().Index;
    Assert(openAt < checkAt, "tartib: pehle kholo phir check");
    // Doosra multi: kholo + dabao.
    var p2 = TaskPlanner.Plan(
        "CapCut kholo aur Export dabao");
    Assert(p2.Steps.Any(st => st.Action == "open" &&
           st.Target == "CapCut") &&
           p2.Steps.Any(st => st.Action == "click" &&
           st.Target == "Export"),
        string.Join(",", p2.Steps.Select(st =>
            st.Action + ":" + st.Target)));
    // Type text mein aur ho to ek hi hukum, text na tootay.
    var p3 = TaskPlanner.Plan("hello aur world likho");
    AssertEq("type", p3.Intent);
    AssertEq("hello aur world", p3.Steps[^1].Text);
    // Baghair multi ke bhi baad wala hukum target nahi.
    var p4 = TaskPlanner.Plan("CapCut kholo, na mile to batao");
    Assert(p4.Intent == "open" &&
           p4.Steps[^1].Target == "CapCut",
        p4.Steps[^1].Target);
});

Test("area D ui-digest/button source: asal Button UIA naam, patti window merge, root fail par tree jaari", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }
            .Concat(parts).ToArray()));
    var pill = Read("src", "PcAgent.App",
        "StatusPillForm.cs");
    Assert(pill.Contains("new Button") ||
           pill.Contains("Button _viewWorkButton"),
        "asal Button control");
    Assert(pill.Contains("AccessibleName") &&
           pill.Contains("AccessibleRole.PushButton") &&
           pill.Contains("TabStop = false") &&
           pill.Contains("_viewWorkButton.Click") &&
           pill.Contains("ToggleViewWork()"),
        "UIA naam + click asal toggle");
    Assert(pill.Contains("WorkStatus.Changed +=") &&
           pill.Contains("OnWorkStatusChanged"),
        "pehli command foran patti");
    var uia = Read("src", "PcAgent.App",
        "UiAutomationLayer.cs");
    Assert(uia.Contains("OwnPillWindows") &&
           uia.Contains("\"PC Agent Status\"") &&
           uia.Contains("CollectFromWindow"),
        "patti window digest/find mein shamil");
    Assert(uia.Contains("GetUpdatedCache(cache)") &&
           uia.Contains("asal root barqarar") &&
           uia.Contains("bachay lazmi dekho"),
        "root/info fail par elements=0 nahi");
    Assert(uia.Contains("GetWindowText(hwnd, sb"),
        "windowTitle fallback");
    // Trim mein Samne button kabhi na katay.
    UiElementInfo El(string n, int i, string[] pats) => new(
        n, "", "Button", "", 0, 0, 10, 10, true, false,
        false, false, pats, null, 1, i);
    var many = Enumerable.Range(0, 300)
        .Select(i => El("E" + i, i, new[] { "invoke" }))
        .Concat(new[]
        {
            El("Samne dekho", 999, new[] { "invoke" }),
        }).ToList();
    var (kept, _) = UiMatching.TrimDigest(many, 50);
    Assert(kept.Any(e => e.Name == "Samne dekho"),
        "trim mein Samne dekho mehfooz");
    AssertEq("0.15.0", Read("VERSION").Trim());
});


int passed = 0, failed = 0;

TestAsync("v0.14.2: gui-batch naam wala click element-first, Chrome samne Settings ghalat nahi", async () =>
{
    var (dispatcher, os, _) = MakeDispatcher();
    // Naam + coordinate dono: naam jeetay, andha coordinate nahi.
    var r = await dispatcher.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            task = "Settings kholo",
            actions = new object[]
            {
                new { action = "click", name = "Settings",
                      x = 5, y = 5 },
            },
        }));
    Assert(r.Ok, r.Error?.Message);
    Assert(os.Calls.Contains("ui.click") &&
           !os.Calls.Contains("mouse.click"),
        string.Join(",", os.Calls));
    // expectName bhi element-first.
    var (d2, os2, _) = MakeDispatcher();
    var r2 = await d2.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            task = "Settings kholo",
            actions = new object[]
            {
                new { action = "click", expectName = "Settings",
                      x = 5, y = 5 },
            },
        }));
    Assert(r2.Ok, r2.Error?.Message);
    Assert(os2.Calls.Contains("ui.click") &&
           !os2.Calls.Contains("mouse.click"),
        string.Join(",", os2.Calls));
    // expectWindow match na ho (samne Chrome/PageCommand hai,
    // Settings window manga) to coordinate click hi nahi.
    var (d3, os3, _) = MakeDispatcher();
    var r3 = await d3.DispatchAsync(CommandObj.Create(
        "gui.batch", new
        {
            task = "Settings kholo",
            actions = new object[]
            {
                new { action = "click", x = 100, y = 100,
                      expectWindow = "PC Agent Settings" },
            },
        }));
    Assert(!r3.Ok, "ghalat window par click rukna chahiye");
    Assert(!os3.Calls.Contains("mouse.click"),
        string.Join(",", os3.Calls));
});

Test("v0.14.2 source pins: UIA self-extract, banner periodic, inner wajah", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    var csproj = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.App", "PcAgent.App.csproj"));
    Assert(csproj.Contains(
        "<IncludeAllContentForSelfExtract>true" +
        "</IncludeAllContentForSelfExtract>"),
        "UIA client providers file disk par milegi");
    var mainForm = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.App", "MainForm.cs"));
    Assert(mainForm.Contains("PeriodicUpdateCheckAsync") &&
           mainForm.Contains("_updateBanner.BringToFront()"),
        "banner periodic check + samne");
    var dispatcher = File.ReadAllText(Path.Combine(root, "src",
        "PcAgent.Core", "Dispatcher.cs"));
    Assert(dispatcher.Contains("ex.InnerException"),
        "asal inner wajah report mein");
});

// ---------- Remote Help (host ki ijazat wala full control) ----------

(RemoteHelpHostManager Mgr, CommandDispatcher D, FakeOs Os,
    byte[] Secret, string SessionId, string Code) MakeRemoteHelp(
    bool grant = true,
    Func<CommandObj, string, Task<bool>>? approval = null,
    LoginSessionState? session = null,
    EmergencyStopState? stop = null,
    RemoteHelpLog? log = null,
    Func<DateTimeOffset>? clock = null)
{
    var mgr = new RemoteHelpHostManager(log, clock);
    var (d, os, _) = MakeDispatcher(remoteHelp: mgr,
        remoteHelpApproval: approval, session: session, stop: stop);
    var sessionId = Guid.NewGuid().ToString();
    var code = "ABCD-EFGH";
    mgr.BeginWaiting(sessionId, code,
        (clock?.Invoke() ?? DateTimeOffset.UtcNow).AddMinutes(10));
    var secret = RandomNumberGenerator.GetBytes(32);
    var wire = RemoteHelpCrypto.EncryptPayload(code,
        new RemoteHelpPayloadData
        {
            ControllerName = "Aamir",
            ControllerDeviceName = "Aamir-PC",
            SessionId = sessionId,
            SharedSecret = Convert.ToBase64String(secret),
        });
    Assert(mgr.AcceptPayload(code, wire, d, "host-device-1"),
        "payload qabool hona chahiye");
    if (grant) Assert(mgr.GrantConsent(), "consent grant hona chahiye");
    return (mgr, d, os, secret, sessionId, code);
}

Test("remote-help: state machine consent se pehle control nahi", () =>
{
    var now = DateTimeOffset.UtcNow;
    var session = new RemoteHelpSession(() => now);
    Assert(!session.CanAcceptCommands);
    session.BeginWaiting("s1", "ABCD-EFGH", now.AddMinutes(10));
    AssertEq(RemoteHelpState.WaitingJoin, session.State);
    Assert(!session.CanAcceptCommands, "code milna ijazat nahi");
    Assert(!session.GrantConsent(), "join se pehle consent nahi");
    Assert(session.ControllerJoined("Aamir", "Aamir-PC", "K7QX-3M9P"));
    AssertEq(RemoteHelpState.ConsentPending, session.State);
    Assert(!session.CanAcceptCommands, "join hona bhi ijazat nahi");
    Assert(session.GrantConsent());
    Assert(session.CanAcceptCommands);
    Assert(session.Code is null, "consent ke baad code screen se gaya");
    Assert(session.End("host_stop"));
    Assert(!session.CanAcceptCommands, "band session dobara nahi");
    Assert(!session.GrantConsent());

    var rejected = new RemoteHelpSession(() => now);
    rejected.BeginWaiting("s2", "ABCD-EFGH", now.AddMinutes(10));
    rejected.ControllerJoined("Aamir", "", "AAAA-BBBB");
    Assert(rejected.RejectConsent());
    AssertEq(RemoteHelpState.Rejected, rejected.State);
    Assert(!rejected.CanAcceptCommands);
});

Test("remote-help: code/consent/idle/session expiry", () =>
{
    var now = DateTimeOffset.UtcNow;
    var clock = now;
    var s = new RemoteHelpSession(() => clock);
    s.BeginWaiting("s1", "ABCD-EFGH", now.AddMinutes(10));
    clock = now.AddMinutes(11);
    AssertEq("code_expired", s.CheckExpiry());
    AssertEq(RemoteHelpState.Expired, s.State);

    clock = now;
    var s2 = new RemoteHelpSession(() => clock);
    s2.BeginWaiting("s2", "ABCD-EFGH", now.AddMinutes(10));
    s2.ControllerJoined("Aamir", "", "AAAA-BBBB");
    clock = now.AddMinutes(4);
    AssertEq("consent_expired", s2.CheckExpiry());

    clock = now;
    var s3 = new RemoteHelpSession(() => clock);
    s3.BeginWaiting("s3", "ABCD-EFGH", now.AddMinutes(10));
    s3.ControllerJoined("Aamir", "", "AAAA-BBBB");
    s3.GrantConsent();
    clock = now.AddMinutes(31);
    AssertEq("idle_timeout", s3.CheckExpiry());
    Assert(!s3.CanAcceptCommands);

    clock = now;
    var s4 = new RemoteHelpSession(() => clock);
    s4.BeginWaiting("s4", "ABCD-EFGH", now.AddMinutes(10));
    s4.ControllerJoined("Aamir", "", "AAAA-BBBB");
    s4.GrantConsent();
    // Activity hoti rahe to bhi 4 ghante ki sakht hadd hai.
    for (int i = 0; i < 16; i++)
    {
        clock = clock.AddMinutes(15);
        s4.TouchActivity("mouse.click");
    }
    AssertEq("session_timeout", s4.CheckExpiry());
});

Test("remote-help: payload crypto + fingerprint", () =>
{
    var secret = RandomNumberGenerator.GetBytes(32);
    var wire = RemoteHelpCrypto.EncryptPayload("ABCD-EFGH",
        new RemoteHelpPayloadData
        {
            ControllerName = "Aamir",
            ControllerDeviceName = "Aamir-PC",
            SessionId = "session-1",
            SharedSecret = Convert.ToBase64String(secret),
        });
    var data = RemoteHelpCrypto.DecryptPayload("abcdefgh", wire);
    AssertEq("Aamir", data.ControllerName);
    AssertEq(Convert.ToBase64String(secret), data.SharedSecret);
    var wrongCodeFailed = false;
    try { RemoteHelpCrypto.DecryptPayload("WXYZ-2345", wire); }
    catch { wrongCodeFailed = true; }
    Assert(wrongCodeFailed, "ghalat code se payload nahi khulna chahiye");
    var fp1 = RemoteHelpCrypto.Fingerprint(secret, "session-1");
    AssertEq(fp1, RemoteHelpCrypto.Fingerprint(secret, "session-1"));
    Assert(fp1 != RemoteHelpCrypto.Fingerprint(secret, "session-2"),
        "har session ka nishan alag");
    AssertEq(9, fp1.Length);
});

TestAsync("remote-help: ijazat ke baad full control, login ke baghair bhi", async () =>
{
    // Host login nahi hai: consent hi ijazat hai.
    var loggedOut = new LoginSessionState();
    var (mgr, d, os, _, sessionId, _) = MakeRemoteHelp(
        grant: false, session: loggedOut);
    var before = await d.DispatchAsync(CommandObj.Create(
        "mouse.click",
        new { x = 10, y = 10, helpSessionId = sessionId },
        origin: "remote-help"));
    Assert(!before.Ok, "consent se pehle command mana");
    AssertEq(ErrorCodes.RemoteHelpNotActive, before.Error!.Code);
    Assert(!os.Calls.Contains("mouse.click"));

    Assert(mgr.GrantConsent());
    var click = await d.DispatchAsync(CommandObj.Create(
        "mouse.click",
        new { x = 10, y = 10, helpSessionId = sessionId },
        origin: "remote-help"));
    Assert(click.Ok, click.Error?.Message);
    Assert(os.Calls.Contains("mouse.click"));
    var shot = await d.DispatchAsync(CommandObj.Create(
        "screen.screenshot", new { helpSessionId = sessionId },
        origin: "remote-help"));
    Assert(shot.Ok, shot.Error?.Message);
    var shell = await d.DispatchAsync(CommandObj.Create(
        "shell.run",
        new
        {
            shell = "powershell",
            script = "Get-Service wuauserv",
            helpSessionId = sessionId,
        },
        origin: "remote-help"));
    Assert(shell.Ok, shell.Error?.Message);

    // Ghalat session id bandhi command mana hai.
    var wrong = await d.DispatchAsync(CommandObj.Create(
        "mouse.click",
        new { x = 1, y = 1, helpSessionId = "doosra-session" },
        origin: "remote-help"));
    Assert(!wrong.Ok);
    AssertEq(ErrorCodes.RemoteHelpNotActive, wrong.Error!.Code);

    // Manager hi na ho to fail closed.
    var (d2, os2, _) = MakeDispatcher(session: loggedOut);
    var noMgr = await d2.DispatchAsync(CommandObj.Create(
        "mouse.click",
        new { x = 1, y = 1, helpSessionId = sessionId },
        origin: "remote-help"));
    Assert(!noMgr.Ok);
    Assert(!os2.Calls.Contains("mouse.click"));

    // Host band kare to foran control khatam.
    Assert(mgr.End("host_stop"));
    var after = await d.DispatchAsync(CommandObj.Create(
        "mouse.click",
        new { x = 1, y = 1, helpSessionId = sessionId },
        origin: "remote-help"));
    Assert(!after.Ok);
    AssertEq(ErrorCodes.RemoteHelpNotActive, after.Error!.Code);
});

TestAsync("remote-help: envelope end-to-end consent ke baad hi", async () =>
{
    var (mgr, _, os, secret, sessionId, _) = MakeRemoteHelp(
        grant: false);
    string EnvelopeFor(string type)
    {
        var command = CommandObj.Create(type,
            new { helpSessionId = sessionId },
            origin: "remote-help");
        return EnvelopeCrypto.Serialize(
            EnvelopeCrypto.Encrypt("command", command.Id,
                "host-device-1",
                System.Text.Json.JsonSerializer.Serialize(
                    command, JsonUtil.Options),
                secret, origin: "remote-help"));
    }
    var before = await mgr.HandleEnvelopeJsonAsync(
        EnvelopeFor("screen.screenshot"));
    Assert(before is null, "consent se pehle envelope reject");
    Assert(!os.Calls.Contains("screenshot"));

    Assert(mgr.GrantConsent());
    var resultJson = await mgr.HandleEnvelopeJsonAsync(
        EnvelopeFor("screen.screenshot"));
    Assert(resultJson is not null, "ijazat ke baad result ana chahiye");
    var resultEnv = EnvelopeCrypto.Deserialize(resultJson!);
    AssertEq("remote-help", resultEnv.Origin);
    var result = System.Text.Json.JsonSerializer
        .Deserialize<ResultObj>(
            EnvelopeCrypto.Decrypt(resultEnv, secret),
            JsonUtil.Options);
    Assert(result!.Ok, result.Error?.Message);

    Assert(mgr.End("host_stop"));
    var after = await mgr.HandleEnvelopeJsonAsync(
        EnvelopeFor("screen.screenshot"));
    Assert(after is null, "band honay ke baad envelope reject");
});

TestAsync("remote-help: hamesha-mana kaam kabhi nahi", async () =>
{
    var (_, d, os, _, sessionId, _) = MakeRemoteHelp(
        approval: (_, _) => Task.FromResult(true));
    async Task AssertRefused(string type, object p, string why)
    {
        var r = await d.DispatchAsync(CommandObj.Create(type, p,
            approved: true, origin: "remote-help"));
        Assert(!r.Ok, why + " mana hona chahiye tha: " + type);
    }
    await AssertRefused("clipboard.get",
        new { helpSessionId = sessionId }, "clipboard parhna");
    await AssertRefused("task.create",
        new { title = "x", helpSessionId = sessionId },
        "session se aage ka kaam");
    await AssertRefused("shell.scheduleCreate",
        new { title = "x", helpSessionId = sessionId }, "schedule");
    await AssertRefused("shell.run",
        new
        {
            shell = "powershell",
            script = "taskkill /im PcAgent.exe /f",
            helpSessionId = sessionId,
        }, "control chhupana");
    await AssertRefused("file.delete",
        new
        {
            path = @"C:\Users\host\AppData\Roaming\PcAgent\remote-help.jsonl",
            helpSessionId = sessionId,
        }, "log mitana");
    await AssertRefused("shell.run",
        new
        {
            shell = "powershell",
            script = "Set-MpPreference -DisableRealtimeMonitoring $true",
            helpSessionId = sessionId,
        }, "Defender band");
    await AssertRefused("keyboard.type",
        new
        {
            text = "password type karo host ka",
            helpSessionId = sessionId,
        }, "password likhna");
    await AssertRefused("shell.run",
        new
        {
            shell = "powershell",
            script = "payment karo jazzcash par paisay bhejo",
            helpSessionId = sessionId,
        }, "payment");
    await AssertRefused("permission.set",
        new { helpSessionId = sessionId }, "ijazat badalna local-only");
    Assert(!os.Calls.Contains("clipboard.get"));
});

TestAsync("remote-help: sensitive/admin par host ki ijazat lazmi", async () =>
{
    var dir = TempDir("remote-help-delete");
    var file = Path.Combine(dir, "purani.tmp");
    File.WriteAllText(file, "x");

    // Host mana kare to controller ka approved=true bhi kafi nahi.
    var (_, dNo, _, _, sidNo, _) = MakeRemoteHelp(
        approval: (_, _) => Task.FromResult(false));
    var refused = await dNo.DispatchAsync(CommandObj.Create(
        "file.delete",
        new { path = file, helpSessionId = sidNo },
        approved: true, origin: "remote-help"));
    Assert(!refused.Ok);
    AssertEq(ErrorCodes.ApprovalRequired, refused.Error!.Code);
    Assert(File.Exists(file), "host mana kare to file nahi urni chahiye");

    // Approval UI hi na ho to fail closed.
    var (_, dNull, _, _, sidNull, _) = MakeRemoteHelp();
    var noUi = await dNull.DispatchAsync(CommandObj.Create(
        "file.delete",
        new { path = file, helpSessionId = sidNull },
        approved: true, origin: "remote-help"));
    Assert(!noUi.Ok);
    Assert(File.Exists(file));

    // Host haan kahe to delete + admin shell dono chalte hain.
    string? askedReason = null;
    var (_, dYes, osYes, _, sidYes, _) = MakeRemoteHelp(
        approval: (_, reason) =>
        {
            askedReason = reason;
            return Task.FromResult(true);
        });
    var deleted = await dYes.DispatchAsync(CommandObj.Create(
        "file.delete",
        new { path = file, helpSessionId = sidYes },
        origin: "remote-help"));
    Assert(deleted.Ok, deleted.Error?.Message);
    Assert(!File.Exists(file));
    var elevated = await dYes.DispatchAsync(CommandObj.Create(
        "shell.run",
        new
        {
            shell = "powershell",
            script = "pnputil /add-driver driver.inf /install",
            elevated = true,
            helpSessionId = sidYes,
        },
        origin: "remote-help"));
    Assert(elevated.Ok, elevated.Error?.Message);
    AssertEq("admin_elevation", askedReason);
    Assert(osYes.Calls.Contains("shell.run.elevated"));

    // Chat par bhi admin elevation sensitive hai (fresh+approved).
    var (dChat, osChat, _) = MakeDispatcher(
        session: LoggedInSession(fresh: false));
    var chatElevated = await dChat.DispatchAsync(CommandObj.Create(
        "shell.run",
        new
        {
            shell = "powershell",
            script = "Get-Service",
            elevated = true,
        },
        approved: true, origin: "chat"));
    Assert(!chatElevated.Ok,
        "chat admin shell fresh login ke baghair mana");
    Assert(!osChat.Calls.Contains("shell.run.elevated"));
});

TestAsync("remote-help: STOP aur Ijazat OFF dono rok dete hain", async () =>
{
    var stop = new EmergencyStopState();
    var (_, d, os, _, sessionId, _) = MakeRemoteHelp(stop: stop);
    stop.Stop();
    var stopped = await d.DispatchAsync(CommandObj.Create(
        "mouse.click",
        new { x = 1, y = 1, helpSessionId = sessionId },
        origin: "remote-help"));
    Assert(!stopped.Ok);
    AssertEq(ErrorCodes.Stopped, stopped.Error!.Code);
    Assert(!os.Calls.Contains("mouse.click"));

    var settings = new AgentSettings { LoginEmail = "aamir@gmail.com" };
    settings.Permissions[PermissionCatalog.PcPower] = false;
    var mgr = new RemoteHelpHostManager();
    var (d2, _, _) = MakeDispatcher(settings: settings,
        remoteHelp: mgr,
        remoteHelpApproval: (_, _) => Task.FromResult(true));
    var sid = Guid.NewGuid().ToString();
    mgr.BeginWaiting(sid, "ABCD-EFGH",
        DateTimeOffset.UtcNow.AddMinutes(10));
    var secret = RandomNumberGenerator.GetBytes(32);
    Assert(mgr.AcceptPayload("ABCD-EFGH",
        RemoteHelpCrypto.EncryptPayload("ABCD-EFGH",
            new RemoteHelpPayloadData
            {
                ControllerName = "Aamir",
                SessionId = sid,
                SharedSecret = Convert.ToBase64String(secret),
            }), d2, "host-device-1"));
    Assert(mgr.GrantConsent());
    var power = await d2.DispatchAsync(CommandObj.Create(
        "power.restart", new { helpSessionId = sid },
        origin: "remote-help"));
    Assert(!power.Ok, "Ijazat page OFF ho to restart mana");
    AssertEq(ErrorCodes.PermissionOff, power.Error!.Code);
});

TestAsync("remote-help: har action log mein, secret/text kabhi nahi", async () =>
{
    var logPath = Path.Combine(TempDir("remote-help-log"),
        "remote-help.jsonl");
    var log = new RemoteHelpLog(logPath);
    var (mgr, d, _, _, sessionId, code) = MakeRemoteHelp(log: log);
    var typed = await d.DispatchAsync(CommandObj.Create(
        "keyboard.type",
        new { text = "driver theek karo", helpSessionId = sessionId },
        origin: "remote-help"));
    Assert(typed.Ok, typed.Error?.Message);
    Assert(mgr.End("host_stop"));
    var text = File.ReadAllText(logPath);
    Assert(text.Contains("code_created"), text);
    Assert(text.Contains("controller_joined"), text);
    Assert(text.Contains("consent_granted"), text);
    Assert(text.Contains("keyboard.type"), text);
    Assert(text.Contains("session_ended"), text);
    Assert(!text.Contains(code), "code log mein kabhi nahi");
    Assert(!text.Contains("driver theek karo"),
        "typed text log mein kabhi nahi");
});

Test("remote-help: rate limit alag bucket, chat hadd mehfooz", () =>
{
    var limiter = new RateLimiter();
    for (int i = 0; i < 40; i++)
        Assert(limiter.TryAcquire("screen.screenshot",
            CommandOrigin.RemoteHelp), "interactive screenshot " + i);
    for (int i = 0; i < 20; i++)
        Assert(limiter.TryAcquire("screen.screenshot",
            CommandOrigin.Chat), "chat screenshot " + i);
    Assert(!limiter.TryAcquire("screen.screenshot",
        CommandOrigin.Chat), "chat hadd phir bhi hai");
});

Test("remote-help source pins: banner, consent, page, relay, version", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    var root = dir!.FullName;
    string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { root }.Concat(parts)
            .ToArray()));
    var forms = Read("src", "PcAgent.App", "RemoteHelpForms.cs");
    Assert(forms.Contains("Band karo") &&
           forms.Contains("Ijazat do") &&
           forms.Contains("control kar raha hai"),
        "banner + consent screen");
    var page = Read("src", "PcAgent.App", "MainForm.RemoteHelp.cs");
    Assert(page.Contains("Madad lo") && page.Contains("Madad karo"),
        "host + controller page");
    var mainForm = Read("src", "PcAgent.App", "MainForm.cs");
    Assert(mainForm.Contains("\"remotehelp\""), "nav mein Remote Help");
    var relay = Read("relay", "src", "logic.js");
    Assert(relay.Contains("createHelpSession") &&
           relay.Contains("help_consent") &&
           relay.Contains("remote-help"), "relay help session");
    var worker = Read("relay", "src", "worker.js");
    Assert(worker.Contains("/help/join") &&
           worker.Contains("help_auth"), "relay help routes");
    // Version bump/publish parent karega, yahan nahi.
    AssertEq("0.15.0", Read("VERSION").Trim());
});

Test("v0.15.0: patti jhoot nahi, relay URL bhara, UIA win32 fallback", () =>
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null &&
           !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        dir = dir.Parent;
    string Read(params string[] parts) => File.ReadAllText(
        Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    AssertEq("0.15.0", Read("VERSION").Trim());
    // Relay URL app mein bhara: team member likhe nahi.
    var settings = new AgentSettings();
    AssertEq(AgentSettings.DefaultRelayUrl, settings.RelayUrl);
    settings.RelayUrl = "";
    settings.Normalize();
    AssertEq(AgentSettings.DefaultRelayUrl, settings.RelayUrl);
    Assert(Read("controller", "pc_agent.py")
        .Contains("DEFAULT_RELAY_URL"), "controller relay default");
    // UIA fail ho to Win32 fallback digest/click.
    var uia = Read("src", "PcAgent.App", "UiAutomationLayer.cs");
    Assert(uia.Contains("CollectElementsWin32") &&
           uia.Contains("PreloadUiaProviders") &&
           uia.Contains("win32-bm-click"), "UIA fallback pins");
    // Mukammal signal par gintee khud poori nahi banti.
    var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0,
        TimeSpan.Zero);
    var tracker = new WorkStatusTracker(() => now);
    var id = tracker.Begin("Kaam", "Step", 5, 28, id: "x1",
        progressExplicit: true);
    tracker.Complete(id);
    var snap = tracker.Snapshot();
    AssertEq("5/28", snap.ProgressText);
});

foreach (var (name, run) in tests)
{
    try
    {
        await run();
        passed++;
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"FAIL {name}: {ex.Message}");
    }
}
Console.WriteLine($"---\n{passed} passed, {failed} failed, {passed + failed} total");
try { Directory.Delete(tempRoot, recursive: true); } catch { }
return failed == 0 ? 0 : 1;

sealed class SyncProgress<T> : IProgress<T>
{
    private readonly Action<T> _report;
    public SyncProgress(Action<T> report) => _report = report;
    public void Report(T value) => _report(value);
}

/// <summary>Fake OS layer: records calls, file ops real (temp dirs), shell via /bin/sh.</summary>
sealed class FakeOs : IOsLayer
{
    public List<string> Calls { get; } = new();
    public Action<string>? OnCall { get; set; }
    public string ScreenshotBase64 { get; set; } = Convert.ToBase64String(new byte[] { 1, 2, 3 });
    private string _clipboard = "";
    // Fake shell must exist on the test OS: /bin/sh on Linux, cmd.exe on
    // Windows CI. The real script is never executed (echo only), so policy
    // tests can use destructive-looking scripts safely.
    private readonly ShellRunner _shell = new((shell, script) =>
        OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", "echo fake-shell-output" })
            : ("/bin/sh", new[] { "-c", "echo fake-shell-output" }));

    private Task Done(string name) { Calls.Add(name); OnCall?.Invoke(name); return Task.CompletedTask; }
    private Task<T> Done<T>(string name, T value) { Calls.Add(name); OnCall?.Invoke(name); return Task.FromResult(value); }

    public ScreenSize GetScreenSize() => new(1920, 1080);
    public int? LastScreenshotMaxWidth { get; private set; }
    public ScreenshotOptions? LastScreenshotOptions { get; private set; }
    public (int?, int?, int?, int?) LastScreenshotRegion { get; private set; }
    public Task<ScreenshotResult> ScreenshotAsync(int? x, int? y, int? w, int? h, int? mw,
        ScreenshotOptions? options, CancellationToken ct)
    {
        LastScreenshotMaxWidth = mw;
        LastScreenshotOptions = options;
        LastScreenshotRegion = (x, y, w, h);
        // Asal layer jaisa: region physical dims alag, image
        // dims resize ke baad walay.
        int regionW = w ?? 1920, regionH = h ?? 1080;
        int imageW = Math.Min(mw ?? regionW, regionW);
        int imageH = Math.Max(1, regionH * imageW / regionW);
        return Done("screenshot", new ScreenshotResult(
            options?.NormalizedFormat ?? "jpeg", imageW, imageH,
            ScreenshotBase64, 1920, 1080, 1.5, x ?? 0, y ?? 0,
            regionW, regionH));
    }
    public Task MouseMoveAsync(int x, int y, CancellationToken ct) => Done("mouse.move");
    public (int? X, int? Y, string Button, int Count)?
        LastMouseClick { get; private set; }
    public Task MouseClickAsync(int? x, int? y, string b, int c, CancellationToken ct)
    {
        LastMouseClick = (x, y, b, c);
        return Done("mouse.click");
    }
    public Task MouseDragAsync(int a, int b, int c, int d, int dur, CancellationToken ct) => Done("mouse.drag");
    public Task MouseScrollAsync(int? x, int? y, int dy, int dx, CancellationToken ct) => Done("mouse.scroll");
    public Task KeyboardTypeAsync(string text, CancellationToken ct)
    {
        // Asal field jaisa: focused element ki value badhe,
        // taake readback poll exact par rukay.
        var focused = UiElements.FirstOrDefault(e => e.Focused);
        if (focused is not null && !focused.IsPassword &&
            focused.Value is not null)
            UiElements[UiElements.IndexOf(focused)] =
                focused with { Value = focused.Value + text };
        return Done("keyboard.type");
    }
    public Task KeyboardKeyAsync(string key, CancellationToken ct) => Done("keyboard.key");
    public Task KeyboardHotkeyAsync(IReadOnlyList<string> keys, CancellationToken ct) => Done("keyboard.hotkey");
    public Task<string> ClipboardGetAsync(CancellationToken ct) => Done("clipboard.get", _clipboard);
    public Task ClipboardSetAsync(string text, CancellationToken ct) { _clipboard = text; return Done("clipboard.set"); }
    public string? LastAppTarget { get; private set; }
    public Task<string> AppOpenAsync(string target, string? args, CancellationToken ct)
    {
        LastAppTarget = target;
        return Done("app.open", target);
    }
    public Task<List<WindowInfo>> WindowListAsync(CancellationToken ct) =>
        Done("window.list", new List<WindowInfo> { new(1, "CapCut", "CapCut", 111) });
    public Task WindowFocusAsync(long? h, string? t, CancellationToken ct) => Done("window.focus");
    public Task<List<ProcessInfo>> ProcessListAsync(CancellationToken ct) =>
        Done("process.list", new List<ProcessInfo> { new(111, "CapCut", 123456) });
    public Task ProcessKillAsync(int pid, CancellationToken ct) => Done("process.kill");
    public async Task<ShellResult> ShellRunAsync(string shell, string script, string? cwd, int timeoutMs, CancellationToken ct)
    {
        Calls.Add("shell.run");
        return await _shell.RunAsync(shell, script, cwd, timeoutMs, ct);
    }
    public Task<ShellResult> ShellRunElevatedAsync(string shell, string script, string? cwd, int timeoutMs, CancellationToken ct)
    {
        Calls.Add("shell.run.elevated");
        return Task.FromResult(new ShellResult(0, "elevated-ok", "", false));
    }
    public Task<string> AppOpenElevatedAsync(string target, string? args, CancellationToken ct)
    {
        LastAppTarget = target;
        return Done("app.open.elevated", target);
    }
    public Task<List<FileEntry>> FileListAsync(string path, CancellationToken ct) =>
        Done("file.list", FileOps.List(path));
    public Task<FileReadResult> FileReadAsync(string path, int maxBytes, CancellationToken ct) =>
        Done("file.read", FileOps.Read(path, maxBytes));
    public Task FileWriteAsync(string path, byte[] content, bool overwrite, CancellationToken ct)
    { FileOps.Write(path, content, overwrite); return Done("file.write"); }
    public Task FileCopyAsync(string from, string to, bool overwrite, CancellationToken ct)
    { FileOps.Copy(from, to, overwrite); return Done("file.copy"); }
    public Task FileMoveAsync(string from, string to, bool overwrite, CancellationToken ct)
    { FileOps.Move(from, to, overwrite); return Done("file.move"); }
    public Task FileMkdirAsync(string path, CancellationToken ct)
    { FileOps.Mkdir(path); return Done("file.mkdir"); }
    public Task FileDeleteAsync(string path, bool recursive, CancellationToken ct)
    { FileOps.Delete(path, recursive); return Done("file.delete"); }
    public Task FileZipAsync(IReadOnlyList<string> sources, string zipPath, CancellationToken ct)
    { FileOps.Zip(sources, zipPath); return Done("file.zip"); }
    public Task FileUnzipAsync(string zipPath, string destDir, CancellationToken ct)
    { FileOps.Unzip(zipPath, destDir); return Done("file.unzip"); }
    public Task<List<FileEntry>> FileSearchAsync(string root, string nameContains, int maxResults, CancellationToken ct) =>
        Done("file.search", FileOps.Search(root, nameContains, maxResults));
    public Task<SystemInfoResult> SystemInfoAsync(CancellationToken ct) =>
        Done("system.info", new SystemInfoResult("Windows 11", "TestPC", 12.5,
            16L << 30, 8L << 30, new List<DiskInfo> { new("C:\\", 500L << 30, 200L << 30) }, 3600));
    public Task<List<StartupEntry>> SystemStartupAsync(CancellationToken ct) =>
        Done("system.startup", new List<StartupEntry>());
    public Task<List<ServiceEntry>> SystemServicesAsync(CancellationToken ct) =>
        Done("system.services", new List<ServiceEntry>());
    public Task<List<EventEntry>> SystemEventsAsync(int count, CancellationToken ct) =>
        Done("system.events", new List<EventEntry>());
    public Task PowerAsync(string action, CancellationToken ct) => Done("power." + action);
    public Task<SecurityStatusSnapshot> SecurityStatusAsync(CancellationToken ct) =>
        Done("security.status", new SecurityStatusSnapshot(true, true, true, "fake"));
    public Task BlockIpAsync(string ip, CancellationToken ct) => Done("security.blockIp");
    public HealthSignalSnapshot HealthSnapshot { get; set; } = new();
    public List<string> IsolatedAdapters { get; } = new();
    public Task<HealthSignalSnapshot> HealthSignalsAsync(CancellationToken ct) =>
        Done("health.signals", HealthSnapshot);
    public Task<List<string>> IsolateNetworkAsync(CancellationToken ct)
    {
        Calls.Add("health.isolateNetwork");
        IsolatedAdapters.Add("Wi-Fi");
        return Task.FromResult(new List<string> { "Wi-Fi" });
    }
    public Task RestoreNetworkAsync(IReadOnlyList<string> adapters, CancellationToken ct) =>
        Done("health.restoreNetwork");
    public Task<int> GracefulCloseAppsAsync(CancellationToken ct) =>
        Done("health.gracefulClose", 2);
    public CareSnapshot CareSnapshot { get; set; } = new(
        new HealthSignalSnapshot(), new CareExtraSignals(),
        DateTimeOffset.UtcNow.ToString("o"), false);
    public Task<CareSnapshot> CareSignalsAsync(bool deep, CancellationToken ct) =>
        Done("care.signals", CareSnapshot with { Deep = deep });
    public Task<List<(string Name, string Path, long? Bytes)>>
        CareFolderReportAsync(CancellationToken ct) =>
        Done("care.folderReport", new List<(string, string, long?)>
            { ("Documents", "C:\\Users\\Test\\Documents", 1024L),
              ("Desktop", "C:\\Users\\Test\\Desktop", null) });
    public int BackupRuns { get; private set; }
    public Task<(bool Ok, string Detail, int Files, long Bytes)>
        RunCareBackupAsync(CareBackupConfig config, CancellationToken ct)
    {
        BackupRuns++;
        return Done("care.backup", (true, "fake backup", 3, 2048L));
    }
    public Task<LiveHealthSample> LiveHealthAsync(
        CancellationToken ct) =>
        Done("health.live", new LiveHealthSample(
            DateTimeOffset.UtcNow, CpuPercent: 42,
            RamUsedPercent: 55, DiskFreePercent: 40,
            GpuPercent: 20, CpuTempC: 61,
            EditingRunning: true, EditingApp: "CapCut"));
    public Task<List<RunningAppInfo>> RunningAppsAsync(
        CancellationToken ct) =>
        Done("apps.running", new List<RunningAppInfo>
        {
            new(111, "CapCut", "C:\\CapCut.exe", "CapCut", 1000),
            new(222, "GoogleUpdate", "C:\\GoogleUpdate.exe", "",
                1000),
        });
    public Task CloseAppAsync(int pid, CancellationToken ct) =>
        Done("app.close");
    public Task StartAppAsync(string exePath,
        CancellationToken ct) => Done("app.start");
    public WakePlan? LastWakePlan { get; private set; }
    public Task<WakeScheduleResult> ScheduleWakeAsync(
        WakePlan plan, CancellationToken ct)
    {
        LastWakePlan = plan;
        return Done("wake.schedule", new WakeScheduleResult(
            true, "wake_timer", "fake wake timer set"));
    }
    public Task<bool> HibernateAsync(CancellationToken ct) =>
        Done("power.hibernate", true);

    // v0.11.0 element-first fake: PageCommand jaisi screen.
    public List<UiElementInfo> UiElements { get; } = new()
    {
        new("PageCommand Pro", "", "Window", "Chrome_WidgetWin_1",
            0, 0, 1920, 1080, true, false, false, false,
            Array.Empty<string>(), null, 0, 0),
        new("Notifications", "bell", "Button", "",
            1660, 230, 44, 40, true, false, false, false,
            new[] { "invoke" }, null, 3, 1),
        new("Settings", "", "Button", "",
            100, 760, 180, 40, true, false, false, false,
            new[] { "invoke" }, null, 3, 2),
        new("Search", "searchBox", "Edit", "",
            400, 230, 300, 40, true, false, true, false,
            new[] { "value" }, "", 3, 3),
        new("Password", "", "Edit", "",
            400, 400, 300, 40, true, false, false, true,
            new[] { "value" }, null, 3, 4),
    };
    public List<string> UiActions { get; } = new();
    public Task<UiDigest> UiDigestAsync(int max, CancellationToken ct)
    {
        Calls.Add("ui.digest");
        var (kept, truncated) = UiMatching.TrimDigest(UiElements, max);
        return Task.FromResult(new UiDigest("PageCommand Pro",
            "chrome", new UiDisplayInfo(1920, 1080, 1.5, 10, 10),
            kept, truncated,
            UiElements.FirstOrDefault(e => e.Focused)));
    }
    public Task<UiActionResult> UiActAsync(UiActionRequest request,
        CancellationToken ct)
    {
        Calls.Add("ui." + request.Action);
        UiActions.Add(request.Action + ":" +
            (request.Query.Name ?? request.Query.AutomationId ?? ""));
        var match = UiMatching.FindOne(UiElements, request.Query);
        if (match is null)
            return Task.FromResult(new UiActionResult(false,
                "none", 0, null, null, null, "nahi mila"));
        if (request.Action == "type")
        {
            if (match.IsPassword)
                return Task.FromResult(new UiActionResult(false,
                    "refused", 0, match, null, null,
                    "password mana"));
            var expected = request.ClearFirst
                ? request.Text ?? ""
                : (match.Value ?? "") + request.Text;
            var updated = match with { Value = expected };
            UiElements[UiElements.IndexOf(match)] = updated;
            return Task.FromResult(new UiActionResult(true,
                "value", 1, updated, expected, true, "ok"));
        }
        return Task.FromResult(new UiActionResult(true, "invoke",
            1, match, null, null, "ok"));
    }
    public Task<UiElementInfo?> UiFocusedAsync(CancellationToken ct) =>
        Task.FromResult(UiElements.FirstOrDefault(e => e.Focused));
    public Task<UiElementInfo?> UiAtPointAsync(int x, int y,
        CancellationToken ct) =>
        Task.FromResult(UiMatching.AtPoint(UiElements, x, y));
    public Task<UiDisplayInfo> UiDisplayAsync(CancellationToken ct) =>
        Task.FromResult(new UiDisplayInfo(1920, 1080, 1.5, 10, 10));
    public Task<List<SearchHit>> SearchLocalAsync(string query,
        IReadOnlySet<string> kinds, CancellationToken ct)
    {
        Calls.Add("pc.search.local");
        var hits = new List<SearchHit>();
        if (kinds.Contains("app"))
            hits.Add(new SearchHit("app", "CapCut", "lnk",
                "C:\\CapCut.lnk", SearchRank.Score("CapCut", query)));
        if (kinds.Contains("file"))
            hits.Add(new SearchHit("file", "capcut-video.mp4",
                "path", "C:\\capcut-video.mp4",
                SearchRank.Score("capcut-video.mp4", query)));
        return Task.FromResult(
            hits.Where(h => h.Score >= 0).ToList());
    }
    public List<GpuDevice> GpuDevicesList { get; set; } = new()
    {
        GpuCompute.MakeDevice("NVIDIA GeForce RTX 4060",
            8L << 30, "560.94"),
    };
    public string? CapCutExePath { get; set; } =
        @"C:\CapCut\CapCut.exe";
    public List<string> PreferenceCalls { get; } = new();
    public string CapCutPreference { get; set; } = "auto";
    public Task<List<GpuDevice>> GpuDevicesAsync(
        CancellationToken ct)
    {
        Calls.Add("gpu.devices");
        return Task.FromResult(GpuDevicesList);
    }
    public Task<string?> ResolveAppExeAsync(string target,
        CancellationToken ct)
    {
        Calls.Add("app.resolve:" + target);
        return Task.FromResult(
            target == "CapCut" ? CapCutExePath : null);
    }
    public Task<string> GetGraphicsPreferenceAsync(
        string exePath, CancellationToken ct) =>
        Task.FromResult(CapCutPreference);
    public Task<(bool Ok, string Detail)>
        SetGraphicsPreferenceAsync(string exePath, string mode,
            CancellationToken ct)
    {
        Calls.Add("gpu.preference:" + mode);
        PreferenceCalls.Add(mode);
        CapCutPreference = GpuCompute.NormalizeMode(mode);
        return Task.FromResult((true,
            GpuCompute.PreferenceDetail(mode)));
    }
    public Func<string, HealthRepairActionResult>? RepairHandler { get; set; }
    public List<string> RepairCalls { get; } = new();
    public Task<HealthRepairActionResult> RunHealthRepairAsync(
        string actionCode, CancellationToken ct)
    {
        Calls.Add("health.repair." + actionCode);
        RepairCalls.Add(actionCode);
        return Task.FromResult(RepairHandler?.Invoke(actionCode) ??
            new HealthRepairActionResult(true, "fake repair ok"));
    }
}

sealed class FakeEmailSender : IHealthAlertEmailSender
{
    public bool IsConfigured { get; set; } = true;
    public bool FailSend { get; set; }
    public List<(string To, string Subject, string Body)> HealthAlerts { get; } = new();
    public Task SendHealthAlertAsync(string toEmail, string subject, string body,
        CancellationToken ct = default)
    {
        if (FailSend) throw new InvalidOperationException("smtp down");
        HealthAlerts.Add((toEmail, subject, body));
        return Task.CompletedTask;
    }
}

sealed class HealthHarness
{
    public DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
    public HealthSignalSnapshot Snapshot = new();
    public AgentSettings Settings = new() { LoginEmail = "aamir@gmail.com" };
    public List<HealthAlert> Alerts = new();
    public FakeEmailSender Email = new();
    public int Shutdowns, Isolations, GracefulCloses, EvidenceExports;
    public List<WakePlan> WakePlans = new();
    public bool HibernateOk;
    public int Hibernates;
    public List<string> Order = new();
    public TaskCheckpointManager Tasks = null!;
    public ProtectedJsonStore<HealthStateDocument> StateStore = null!;
    public HealthMonitor Monitor = null!;
    public Func<string, HealthRepairActionResult>? RepairHandler;
    public Func<TimeSpan, Task<bool>>? VideoWait;

    public HealthHarness(string dir)
    {
        Tasks = new TaskCheckpointManager(
            new ProtectedJsonStore<TaskStoreDocument>(
                Path.Combine(dir, "tasks.json")));
        StateStore = new ProtectedJsonStore<HealthStateDocument>(
            Path.Combine(dir, "health.json"));
        Monitor = new HealthMonitor(new HealthMonitorOptions
        {
            Settings = () => Settings,
            Clock = () => Now,
            ReadSignalsAsync = _ => Task.FromResult(Snapshot),
            AlertSink = new DelegateHealthAlertSink((alert, _) =>
            {
                Alerts.Add(alert);
                return Task.CompletedTask;
            }),
            EmailSender = Email,
            Security = new SecurityMonitor(new SecurityLog(null)),
            StateStore = StateStore,
            RunRepairAsync = (code, _) =>
            {
                Order.Add("repair." + code);
                return Task.FromResult(RepairHandler?.Invoke(code) ??
                    new HealthRepairActionResult(true, "fake repair ok"));
            },
            BlockAttackerIpsAsync = _ =>
            {
                Order.Add("repair.block_attacker_ip");
                return Task.FromResult(1);
            },
            Actions = new HealthShutdownActions
            {
                CheckpointRunningTasksAsync = reason =>
                {
                    Order.Add("checkpoint");
                    return Task.FromResult(Tasks.PauseActive(reason));
                },
                WaitForVideoTasksAsync = async (wait, _) =>
                {
                    Order.Add("video_wait");
                    return VideoWait is null ? true : await VideoWait(wait);
                },
                IsolateNetworkAsync = _ =>
                {
                    Order.Add("isolate");
                    Isolations++;
                    return Task.FromResult(new List<string> { "Wi-Fi" });
                },
                RestoreNetworkAsync = (_, _) =>
                {
                    Order.Add("restore_network");
                    return Task.CompletedTask;
                },
                GracefulCloseAppsAsync = _ =>
                {
                    Order.Add("graceful_close");
                    GracefulCloses++;
                    return Task.FromResult(2);
                },
                ExportEvidenceAsync = _ =>
                {
                    Order.Add("evidence");
                    EvidenceExports++;
                    return Task.FromResult<string?>("/tmp/evidence.zip");
                },
                ShutdownAsync = _ =>
                {
                    Order.Add("shutdown");
                    Shutdowns++;
                    return Task.CompletedTask;
                },
                ScheduleWakeAsync = (plan, _) =>
                {
                    Order.Add("wake_schedule");
                    WakePlans.Add(plan);
                    return Task.FromResult(new WakeScheduleResult(
                        true, "wake_timer", "fake wake set"));
                },
                HibernateAsync = _ =>
                {
                    Order.Add("hibernate");
                    Hibernates++;
                    return Task.FromResult(HibernateOk);
                },
            },
        });
    }

    public void AdvanceMinutes(double minutes) => Now = Now.AddMinutes(minutes);
}

