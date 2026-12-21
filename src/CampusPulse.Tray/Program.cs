namespace CampusPulse.Tray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var singleInstance = new Mutex(initiallyOwned: true, @"Local\CampusPulse.Tray.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show("Campus Pulse is already running in your Windows System Tray (bottom-right).", "Campus Pulse", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        bool startMinimized = args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        ApplicationConfiguration.Initialize();

        var syncService = new TraySyncService();
        var form = new TrayPopupForm(syncService);

        // Ensure handle exists so background events can marshal onto the UI thread.
        _ = form.Handle;
        _ = Task.Run(async () => await syncService.InitializeAsync());

        if (!startMinimized)
        {
            form.ShowNearTray();
        }
        Application.Run(form);
    }
}
