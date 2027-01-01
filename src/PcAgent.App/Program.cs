using System.Diagnostics;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Single-instance WinForms entry. `--tray` starts minimized to tray
/// (used by the Start-with-Windows registry entry).
///
/// Startup speed (user 2026-12-24: app khulne mein dair): splash
/// window sab se pehle foran nazar aati hai, phir host/form banta
/// hai, bhaari kaam (relay, health/care check) background mein.
/// Doosri dafa double-click par maujooda window foran saamne
/// aati hai (named event signal). Har step ka waqt startup.log
/// mein likha jata hai.
///
/// v0.5.2 urgent crash fix (user: double-click par icon aata hai
/// phir kuch second baad hat jata hai, app khulti hi nahi):
/// global exception handlers, crash.log, splash ke baad window
/// lazmi nazar aaye (watchdog), pichli crash ke baad safe mode
/// (sirf Home, prebuild/care/health band), aur saaf Roman Urdu
/// message dobara kholne ke button ke saath. Khamoshi se band
/// kabhi nahi.
/// </summary>
internal static class Program
{
    private enum CrashChoice { Continue, Restart, Exit }

    [STAThread]
    private static void Main(string[] args)
    {
        var timing = new StartupTiming();
        var tray = args.Contains("--tray");
        var forceSafeMode = args.Contains("--safe-mode");
        var restartAfterCrash = args.Contains("--restart-after-crash");

        using var mutex = new Mutex(false, "PcAgent-SingleInstance");
        using var showSignal = new EventWaitHandle(false,
            EventResetMode.AutoReset, "PcAgent-ShowWindow");
        if (!TryAcquireMutex(mutex,
                restartAfterCrash ? TimeSpan.FromSeconds(15)
                    : TimeSpan.Zero))
        {
            if (!restartAfterCrash)
            {
                // App pehle se chal rahi hai (shayad tray mein
                // chhupi): usi window ko saamne lao.
                try { showSignal.Set(); } catch { /* purani copy */ }
                return;
            }
            // "Dobara kholo" wali copy: purani copy 15 second mein
            // band nahi hui. Khamoshi se marna nahi (v0.5.3, user:
            // dobara kholo par kuch nahi aya) — saaf paigham do,
            // Dobara kholo dabane par phir intezar karo.
            var earlyGuard = new StartupGuard(Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.ApplicationData),
                "PcAgent"));
            while (true)
            {
                earlyGuard.RecordError(new TimeoutException(
                    "Purani copy band nahi hui, nayi copy ruk gayi."),
                    "restart_mutex_wait");
                if (!ShowStandaloneCrashDialog(
                        StartupGuard.RomanUrduCrashMessage(
                            "restart_mutex_wait",
                            appStillRunning: false,
                            "Wajah: step=restart_mutex_wait " +
                            "purani copy band nahi hui.")))
                    return;
                if (TryAcquireMutex(mutex, TimeSpan.FromSeconds(15)))
                    break;
            }
        }

        var dataDir = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "PcAgent");
        var guard = new StartupGuard(dataDir);
        var decision = guard.BeginLaunch(forceSafeMode);
        timing.Mark(decision.SafeMode
            ? "safe_mode" : "normal_mode");

        MainForm? form = null;
        SplashForm? splash = null;
        var windowShown = 0;
        var showRequested = 0;
        var dialogShowing = 0;

        void CloseSplash()
        {
            try { splash?.Close(); } catch { }
            try { splash?.Dispose(); } catch { }
            splash = null;
        }

        CrashChoice ShowCrashDialog(string phase,
            bool appStillRunning, bool allowContinue,
            string? detailLine = null)
        {
            if (Interlocked.Exchange(ref dialogShowing, 1) == 1)
                return CrashChoice.Continue;
            try
            {
                var choice = CrashChoice.Continue;
                void Show()
                {
                    using var dialog = new CrashDialog(
                        StartupGuard.RomanUrduCrashMessage(
                            phase, appStillRunning, detailLine),
                        allowContinue);
                    dialog.ShowDialog();
                    choice = dialog.Choice;
                }
                if (Thread.CurrentThread.GetApartmentState() ==
                    ApartmentState.STA)
                {
                    Show();
                }
                else
                {
                    // Watchdog/background thread se dialog: alag
                    // STA thread par dikhao, UI thread phansa ho
                    // tab bhi paigham nazar aaye.
                    var thread = new Thread(Show);
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                    thread.Join();
                }
                return choice;
            }
            catch
            {
                return CrashChoice.Continue;
            }
            finally
            {
                Interlocked.Exchange(ref dialogShowing, 0);
            }
        }

        bool RestartInSafeMode()
        {
            try
            {
                var exe = Environment.ProcessPath ??
                    Application.ExecutablePath;
                var start = new ProcessStartInfo(exe)
                {
                    UseShellExecute = true,
                };
                start.ArgumentList.Add("--restart-after-crash");
                start.ArgumentList.Add("--safe-mode");
                guard.Step("restart_launch");
                return Process.Start(start) is not null;
            }
            catch (Exception ex)
            {
                guard.RecordError(ex, "restart_launch");
                return false;
            }
        }

        // Dialog + restart ek saath (v0.5.3): restart fail ho to
        // dialog wahin dobara aaye wajah ke saath — "Dobara kholo"
        // dabane par khamoshi kabhi nahi. True = nayi copy chal
        // padi, ab is copy ko band hona hai.
        bool CrashDialogWithRestart(string phase,
            bool appStillRunning, bool allowContinue,
            string? detailLine)
        {
            while (true)
            {
                var choice = ShowCrashDialog(phase, appStillRunning,
                    allowContinue, detailLine);
                if (choice != CrashChoice.Restart) return false;
                if (RestartInSafeMode()) return true;
                detailLine = "Wajah: step=restart_launch nayi copy " +
                    "chal nahi saki, dobara try karein.";
                allowContinue = true;
            }
        }

        void ExitApp()
        {
            try
            {
                if (form is { IsDisposed: false })
                {
                    if (form.InvokeRequired)
                        form.BeginInvoke(form.RequestExitForRestart);
                    else
                        form.RequestExitForRestart();
                    return;
                }
            }
            catch { }
            try { Application.Exit(); } catch { }
        }

        // Global handlers: koi exception khamoshi se app na giraye.
        Application.SetUnhandledExceptionMode(
            UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            // v0.10.3: window nazar aa chuki ho to kaam beech
            // modal crash dialog kabhi nahi. Log karo, khud
            // recover karo (patti/floating dobara, refresh),
            // kaam jaari rahe. Dialog sirf startup par jab
            // window hi nazar na aayi ho.
            if (Volatile.Read(ref windowShown) == 1)
            {
                guard.RecordError(e.Exception, "ui_thread_recovered");
                try { form?.RecoverFromUiException(); } catch { }
                return;
            }
            guard.RecordCrash(e.Exception, "ui_thread");
            if (CrashDialogWithRestart("ui_thread",
                    appStillRunning: true, allowContinue: true,
                    StartupGuard.CrashDetailLine(e.Exception,
                        guard.LastStep)))
                ExitApp();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception ??
                new Exception("Unknown unhandled exception: " +
                    e.ExceptionObject);
            guard.RecordCrash(ex, "appdomain");
            if (e.IsTerminating)
            {
                // v0.11.1 watchdog kami fix: window nazar aa
                // chuki ho aur crash terminating ho to dialog
                // par user ka intezar nahi — app khud safe mode
                // mein restart-after-crash ho jati hai (hadd:
                // 10 minute mein 3 dafa, crash loop nahi).
                // Hadd paar/startup crash par dialog hi ayega.
                if (guard.TryClaimAutoRestart(
                        Volatile.Read(ref windowShown) == 1) &&
                    RestartInSafeMode())
                    return;
                CrashDialogWithRestart("startup",
                    appStillRunning: false, allowContinue: false,
                    StartupGuard.CrashDetailLine(ex, guard.LastStep));
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // Background task ka exception app band na kare.
            guard.RecordError(e.Exception, "background_task");
            e.SetObserved();
        };

        // Doosri dafa click: maujooda window foran saamne. Window
        // abhi bani na ho to darkhwast yaad rakho, Shown par poori
        // karo — click kabhi ghayb na ho.
        ThreadPool.RegisterWaitForSingleObject(showSignal,
            (_, _) =>
            {
                Interlocked.Exchange(ref showRequested, 1);
                try
                {
                    if (form is { IsDisposed: false,
                            IsHandleCreated: true })
                        form.BeginInvoke(() =>
                        {
                            Interlocked.Exchange(
                                ref showRequested, 0);
                            form.ShowWindowFromSecondLaunch();
                        });
                }
                catch { /* Shown par darkhwast poori hogi */ }
            }, null, Timeout.Infinite, false);

        AgentHost? host = null;
        System.Threading.Timer? watchdog = null;
        try
        {
            guard.Step("app_initialize");
            ApplicationConfiguration.Initialize();
            // v0.12.0 Dark mode Windows setting se (AppsUseLightTheme
            // 0 = dark). Fail ho to Light, app kabhi na ruke.
            try
            {
                using var themeKey = Microsoft.Win32.Registry
                    .CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                Theme.Dark = themeKey?.GetValue(
                    "AppsUseLightTheme") is int light && light == 0;
            }
            catch { Theme.Dark = false; }

            // Splash pehle: double-click ke foran baad kuch nazar
            // aaye. Splash fail ho to bhi app khule.
            if (!tray)
            {
                guard.TryRun(() =>
                {
                    splash = new SplashForm();
                    splash.Show();
                    splash.Update();
                    timing.Mark("splash_shown");
                }, "splash");
            }

            guard.Step("host_create");
            host = new AgentHost(decision.SafeMode, guard, timing);
            timing.Mark("host_ready");
            guard.TryRun(host.StartTransports, "start_transports",
                safeModeNextLaunch: true);
            timing.Mark("transports_started");

            guard.Step("form_create");
            form = new MainForm(host, timing);
            timing.Mark("form_built");
            form.Shown += (_, _) =>
            {
                Interlocked.Exchange(ref windowShown, 1);
                guard.MarkWindowShown();
                timing.Mark("window_shown");
                CloseSplash();
                timing.AppendToFile(Path.Combine(dataDir,
                    "startup.log"));
                if (Interlocked.Exchange(ref showRequested, 0) == 1)
                    form.ShowWindowFromSecondLaunch();
            };
            if (tray)
            {
                form.WindowState = FormWindowState.Minimized;
                form.ShowInTaskbar = false;
                form.Load += (_, _) =>
                {
                    form.Hide();
                    // Tray launch mukammal: agli launch safe mode
                    // nahi hogi sirf is liye ke window chhupi thi.
                    Interlocked.Exchange(ref windowShown, 1);
                    guard.MarkWindowShown();
                };
                timing.AppendToFile(Path.Combine(dataDir,
                    "startup.log"));
            }
            else
            {
                // Watchdog: splash ke baad main window lazmi nazar
                // aaye. 20 second mein na aaye to pehle saamne lane
                // ki koshish, phir saaf error + dobara kholne ka
                // button — khamoshi se band kabhi nahi.
                var watchdogStage = 0;
                watchdog = new System.Threading.Timer(_ =>
                {
                    if (Volatile.Read(ref windowShown) == 1)
                        return;
                    if (Interlocked.Increment(ref watchdogStage) == 1)
                    {
                        guard.RecordError(
                            new TimeoutException(
                                "Main window 20 second mein nazar " +
                                "nahi aayi."),
                            "window_watchdog",
                            safeModeNextLaunch: true);
                        try
                        {
                            if (form is { IsDisposed: false,
                                    IsHandleCreated: true })
                                form.BeginInvoke(
                                    form.ShowWindowFromSecondLaunch);
                        }
                        catch { }
                        watchdog?.Change(TimeSpan.FromSeconds(5),
                            Timeout.InfiniteTimeSpan);
                        return;
                    }
                    if (Volatile.Read(ref windowShown) == 1)
                        return;
                    guard.RecordCrash(
                        new TimeoutException(
                            "Main window splash ke baad nazar " +
                            "nahi aayi."),
                        "window_watchdog");
                    CloseSplash();
                    if (CrashDialogWithRestart("window_watchdog",
                            appStillRunning: true,
                            allowContinue: true,
                            "Wajah: step=" + guard.LastStep +
                            " window nazar nahi aayi."))
                        ExitApp();
                    else
                    {
                        try
                        {
                            form?.ShowWindowFromSecondLaunch();
                        }
                        catch { }
                    }
                }, null, TimeSpan.FromSeconds(20),
                    Timeout.InfiniteTimeSpan);
            }

            guard.Step("window_run");
            using (host)
                Application.Run(form);

            guard.MarkCleanExit();
        }
        catch (Exception ex)
        {
            // Startup crash: log + saaf paigham + dobara kholne ka
            // button (safe mode). Icon khamoshi se ghayb nahi hoga.
            guard.RecordCrash(ex, "startup");
            CloseSplash();
            CrashDialogWithRestart("startup",
                appStillRunning: false, allowContinue: false,
                StartupGuard.CrashDetailLine(ex, guard.LastStep));
            try { host?.Dispose(); } catch { }
        }
        finally
        {
            watchdog?.Dispose();
            CloseSplash();
            try { mutex.ReleaseMutex(); } catch { }
        }
    }

    /// <summary>Mutex se pehle wala dialog (restart copy ruki ho):
    /// True = "Dobara kholo" dabaya, phir intezar karo.</summary>
    private static bool ShowStandaloneCrashDialog(string message)
    {
        var restart = false;
        var thread = new Thread(() =>
        {
            ApplicationConfiguration.Initialize();
            using var dialog = new CrashDialog(message,
                allowContinue: false);
            dialog.ShowDialog();
            restart = dialog.Choice == CrashChoice.Restart;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return restart;
    }

    private static bool TryAcquireMutex(Mutex mutex, TimeSpan wait)
    {
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            // Pichli copy crash ho kar mutex chhor gayi: ab hamari hai.
            return true;
        }
    }

    /// <summary>Crash paigham Roman Urdu buttons ke saath:
    /// "Dobara koshish" / "Band karke dobara kholo" / "Band karo".</summary>
    private sealed class CrashDialog : Form
    {
        public CrashChoice Choice { get; private set; } =
            CrashChoice.Exit;

        public CrashDialog(string message, bool allowContinue)
        {
            Text = "PC Agent";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            ShowInTaskbar = true;
            ClientSize = new Size(540, 320);
            Font = new Font("Segoe UI", 11f);

            var label = new Label
            {
                Text = message,
                Location = new Point(24, 24),
                Size = new Size(492, 210),
            };
            Controls.Add(label);

            var x = 24;
            void AddButton(string text, CrashChoice choice,
                int width)
            {
                var button = new Button
                {
                    Text = text,
                    Location = new Point(x, 256),
                    Size = new Size(width, 40),
                };
                button.Click += (_, _) =>
                {
                    Choice = choice;
                    Close();
                };
                Controls.Add(button);
                x += width + 12;
            }

            if (allowContinue)
                AddButton("Dobara koshish", CrashChoice.Continue, 150);
            AddButton(allowContinue
                    ? "Band karke dobara kholo"
                    : "Dobara kholo",
                CrashChoice.Restart, 190);
            AddButton("Band karo", CrashChoice.Exit, 110);
        }
    }
}

/// <summary>Halki splash screen: sirf logo + naam, koi bhaari load
/// nahi. Asli window aate hi band ho jati hai.</summary>
internal sealed class SplashForm : Form
{
    public SplashForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(360, 240);
        BackColor = Color.FromArgb(11, 18, 38);
        ShowInTaskbar = false;
        TopMost = true;
        Image? logoImage = null;
        try { logoImage = Logo.CreateBitmap(96); }
        catch { /* logo fail ho to bhi window khule */ }
        var logo = new PictureBox
        {
            Image = logoImage,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(96, 96),
            Location = new Point(132, 36),
            BackColor = Color.Transparent,
        };
        var title = new Label
        {
            Text = "PC Agent",
            Font = new Font("Segoe UI", 20f, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = false,
            Size = new Size(360, 40),
            Location = new Point(0, 140),
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.Transparent,
        };
        var sub = new Label
        {
            Text = "Khul raha hai…",
            Font = new Font("Segoe UI", 11f),
            ForeColor = Color.FromArgb(148, 163, 184),
            AutoSize = false,
            Size = new Size(360, 28),
            Location = new Point(0, 182),
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.Transparent,
        };
        Controls.Add(logo);
        Controls.Add(title);
        Controls.Add(sub);
    }
}
