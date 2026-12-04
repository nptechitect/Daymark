namespace Daymark;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Keep the legacy mutex so old and renamed builds cannot write the same history concurrently.
        using var mutex = new Mutex(true, "DailyLogger.Tray", out var firstInstance);
        if (!firstInstance) return;
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApplication());
    }
}
