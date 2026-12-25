using PcAgent.Core;

namespace PcAgent.App;

internal static class Program
{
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
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        var timing = new StartupTiming();
        using var mutex = new Mutex(true, "PcAgent-SingleInstance",
            out bool isNew);
        using var showSignal = new EventWaitHandle(false,
            EventResetMode.AutoReset, "PcAgent-ShowWindow");
        if (!isNew)
        {
            // App pehle se chal rahi hai: usi window ko saamne lao,
            // doosri copy mat kholo.
            try { showSignal.Set(); } catch { /* purani copy */ }
            return;
        }

        ApplicationConfiguration.Initialize();
        var tray = args.Contains("--tray");

        // Splash pehle: double-click ke foran baad kuch nazar aaye,
        // host/form banne ka intezar screen par khali na lage.
        SplashForm? splash = null;
        if (!tray)
        {
            splash = new SplashForm();
            splash.Show();
            splash.Update();
            timing.Mark("splash_shown");
        }

        var host = new AgentHost();
        timing.Mark("host_ready");
        host.StartTransports();
        timing.Mark("transports_started");

        var form = new MainForm(host);
        timing.Mark("form_built");
        form.Shown += (_, _) =>
        {
            timing.Mark("window_shown");
            splash?.Close();
            splash?.Dispose();
            splash = null;
            timing.AppendToFile(Path.Combine(host.DataDir,
                "startup.log"));
        };
        if (tray)
        {
            form.WindowState = FormWindowState.Minimized;
            form.ShowInTaskbar = false;
            form.Load += (_, _) => form.Hide();
            timing.AppendToFile(Path.Combine(host.DataDir,
                "startup.log"));
        }

        // Doosri dafa click: maujooda window foran saamne.
        ThreadPool.RegisterWaitForSingleObject(showSignal,
            (_, _) =>
            {
                try
                {
                    if (!form.IsDisposed)
                        form.BeginInvoke(form.ShowWindowFromSecondLaunch);
                }
                catch { /* band ho rahi hai */ }
            }, null, Timeout.Infinite, false);

        using (host)
            Application.Run(form);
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
        var logo = new PictureBox
        {
            Image = Logo.CreateBitmap(96),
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
