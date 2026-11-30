namespace SekoBot;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // The watcher (no window): waits for its PARDUS and opens it again if it crashed.
        if (args.Length > 0 && args[0] == UI.Watchdog.WatchArg)
        {
            UI.Watchdog.Watch(args);
            return;
        }
        ApplicationConfiguration.Initialize();
        Instance.Claim();
        // An error ends PARDUS (noted) instead of leaving it on an error box: the watcher then opens it again.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => UI.Watchdog.NoteCrash(e.ExceptionObject);
        UI.Watchdog.StartWatching();
        Application.Run(new UI.MainForm());
        UI.Watchdog.ClosedOnPurpose();
    }
}
