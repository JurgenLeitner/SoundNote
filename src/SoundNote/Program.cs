namespace SoundNote;

internal static class Program
{
    private const string MutexName = "SoundNote_SingleInstance_7F3A";
    private const string ShowSettingsEvent = "SoundNote_ShowSettings_7F3A";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out bool isFirst);
        if (!isFirst)
        {
            // Already running: opening the app again brings up its settings.
            if (!args.Contains("--startup", StringComparer.OrdinalIgnoreCase)
                && EventWaitHandle.TryOpenExisting(ShowSettingsEvent, out var ev))
            {
                ev.Set();
                ev.Dispose();
            }
            return;
        }

        ApplicationConfiguration.Initialize();
        // Needed before any COM / forms work so events marshal to this thread.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        bool firstRun = !AppSettings.Exists;
        var app = new TrayApp(firstRun);

        using var showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEvent);
        var ui = SynchronizationContext.Current!;
        var reg = ThreadPool.RegisterWaitForSingleObject(showSettings,
            (_, _) => ui.Post(_ => app.OpenSettings(), null), null, Timeout.Infinite, executeOnlyOnce: false);

        Application.Run(app);
        reg.Unregister(null);
    }
}
