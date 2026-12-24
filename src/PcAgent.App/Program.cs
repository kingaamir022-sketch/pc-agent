namespace PcAgent.App;

internal static class Program
{
    /// <summary>
    /// Single-instance WinForms entry. `--tray` starts minimized to tray
    /// (used by the Start-with-Windows registry entry).
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "PcAgent-SingleInstance", out bool isNew);
        if (!isNew) return; // already running

        ApplicationConfiguration.Initialize();
        using var host = new AgentHost();
        host.StartTransports();
        var form = new MainForm(host);
        if (args.Contains("--tray"))
        {
            form.WindowState = FormWindowState.Minimized;
            form.ShowInTaskbar = false;
            form.Load += (_, _) => form.Hide();
        }
        Application.Run(form);
    }
}
