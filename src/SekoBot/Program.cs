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
        // Only the window with every bot's log: beside a running PARDUS or without one, no game needed.
        if (args.Length > 0 && args[0] == UI.AllLogsForm.Arg)
        {
            Application.Run(new UI.AllLogsForm());
            return;
        }
        // One PARDUS at a time: opened again, the one running is shown instead (after a crash or an update the one
        // before may still be closing: waited for).
        // "PARDUS Merkez": the panel for all bots, no game here (also after an update or a crash of one opened so).
        bool center = args.Length > 0 && args[0] == UI.CenterForm.Arg;
        bool restarted = UI.Watchdog.Restarted || Environment.GetEnvironmentVariable("SEKOBOT_UPDATED_VERSION") != null;
        if (!Instance.ClaimOnly(TimeSpan.FromSeconds(restarted ? 20 : 2)))
        {
            UI.WindowLayout.TellAll(center ? UI.WindowLayout.ShowCenter : UI.WindowLayout.ShowYourself);
            return;
        }
        // The item list changes asked for in chat, put in before the settings are read.
        Config.ListFixes.Apply(Config.ProfileStore.Directory);
        Config.ListFixes.ApplyOrder(Config.ProfileStore.Directory);
        // An error ends PARDUS (noted) instead of leaving it on an error box: the watcher then opens it again.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => UI.Watchdog.NoteCrash(e.ExceptionObject);
        // A task that failed with nobody waiting for it: .NET drops the error silently; kept in the log file instead.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Background.Quiet("Beklenmeyen arka plan görevi hatası", e.Exception.Flatten());
            e.SetObserved();
        };
        Bot.OldPictures.KeepClean(Config.ProfileStore.Directory);
        UI.Watchdog.StartWatching();
        Application.Run(new UI.MainForm(center || UI.MainForm.CenterWasAlone(restarted)));
        UI.Watchdog.ClosedOnPurpose();
    }
}
