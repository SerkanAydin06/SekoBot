using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// PARDUS closing by itself (an error) is opened again (the user: "PARDUS kendi kendine kapanırsa açılsın"). Each
/// PARDUS starts a small copy of itself with no window that only waits for it to end. Closed on purpose (the X, an
/// update, Windows shutting down) it leaves a mark and the watcher just ends; gone without the mark, the watcher starts
/// PARDUS again, which reconnects to its game and goes on with the work it was doing. At most
/// <see cref="MaxRestarts"/> times in <see cref="RestartWindow"/>: an error that comes back at once isn't looped on.
/// </summary>
internal static class Watchdog
{
    public const string WatchArg = "--bekci", RestartedArg = "--cokme";
    public const int MaxRestarts = 3;
    public static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(30);
    /// <summary>After PARDUS is gone, this long before it is started again (its game and its number let go).</summary>
    public static readonly TimeSpan RestartAfter = TimeSpan.FromSeconds(3);

    /// <summary>This PARDUS was started by the watcher after a crash.</summary>
    public static bool Restarted => Environment.GetCommandLineArgs().Any(a => a.Equals(RestartedArg, StringComparison.OrdinalIgnoreCase));

    private static string ClosedFile(int pid) => Path.Combine(ProfileStore.Directory, $"kapandi-{pid}.ok");
    private static string CrashFile(int number) => Path.Combine(ProfileStore.Directory, $"cokme-{number}.txt");
    private static string RestartsFile(int number) => Path.Combine(ProfileStore.Directory, $"cokme-sayisi-{number}.txt");
    private static string WorkFile(int number) => Path.Combine(ProfileStore.Directory, $"calisiyor-{number}.json");

    /// <summary>Whether one more restart is allowed after the ones at <paramref name="recent"/>.</summary>
    internal static bool MayRestart(IEnumerable<DateTime> recent, DateTime now) =>
        recent.Count(at => now - at < RestartWindow && at <= now) < MaxRestarts;

    /// <summary>At the start of PARDUS: the watcher started beside it.</summary>
    public static void StartWatching()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe == null || !File.Exists(exe))
                return;
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
            };
            start.ArgumentList.Add(WatchArg);
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(Instance.Number.ToString(CultureInfo.InvariantCulture));
            // Not passed on: a PARDUS opened after a crash would say it was just updated.
            start.Environment.Remove("SEKOBOT_UPDATED_CHAT");
            start.Environment.Remove("SEKOBOT_UPDATED_VERSION");
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Closed on purpose: the watcher doesn't open it again.</summary>
    public static void ClosedOnPurpose()
    {
        try { File.WriteAllText(ClosedFile(Environment.ProcessId), DateTime.Now.ToString("O")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The log's last line: PARDUS was closed, not gone by an error (2027-01-02 15:20: closed seconds after an update, and the
    /// log just ended). A program closing its own window looks like the X to Windows, so both are named.
    /// </summary>
    public static void TellClosing(CloseReason reason) => Log(Instance.Number, ClosingText(reason));

    internal static string ClosingText(CloseReason reason) => "⏹ PARDUS kapandı: " + reason switch
    {
        CloseReason.WindowsShutDown => "Windows kapanıyor ya da oturum kapatılıyor.",
        CloseReason.TaskManagerClosing => "Görev Yöneticisi'nden kapatıldı.",
        CloseReason.UserClosing => "penceresi kapatıldı (elle, ya da güncelleme / komut için kendisi).",
        _ => "programdan çıkıldı.",
    };

    /// <summary>Closing takes a second or two; after this long it is stuck.</summary>
    public static readonly TimeSpan CloseWithin = TimeSpan.FromSeconds(15);
    private static int _closing;

    /// <summary>
    /// PARDUS is closing (its user, an update): ended by force when it is still there after <see cref="CloseWithin"/>.
    /// Stuck, it would stand there with its window frozen and the update never put in (2026-12-20, until closed by hand).
    /// </summary>
    public static void CloseForSure()
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0)
            return;
        new Thread(() =>
        {
            Thread.Sleep(CloseWithin);
            ClosedOnPurpose();
            Log(Instance.Number, $"⚠ PARDUS {CloseWithin.TotalSeconds:0} sn içinde kapanamadı; zorla kapatılıyor.");
            using var me = Process.GetCurrentProcess();
            me.Kill();
        }) { IsBackground = true, Name = "Kapanış bekçisi" }.Start();
    }

    /// <summary>The error that ends PARDUS, kept for the PARDUS opened after it.</summary>
    public static void NoteCrash(object error)
    {
        try
        {
            string text = error is Exception ex ? $"{ex.GetType().Name}: {ex.Message}" : error.ToString() ?? "";
            File.WriteAllText(CrashFile(Instance.Number), text.ReplaceLineEndings(" ") + Environment.NewLine + error);
        }
        // Called while the app is going down with an error: nothing may be thrown from here, whatever went wrong.
        catch (Exception) { /* ending anyway */ }
    }

    /// <summary>After a crash: the error noted (its first line), once.</summary>
    public static string? TakeCrash()
    {
        try
        {
            string file = CrashFile(Instance.Number);
            if (!File.Exists(file))
                return null;
            string first = File.ReadLines(file).FirstOrDefault() ?? "";
            File.Delete(file);
            return first.Length > 160 ? first[..160] + "…" : first;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>What this PARDUS is doing, kept while it runs (only written when it changes).</summary>
    internal sealed record Work(string Character, int Mode, bool Running);
    private static Work? _written;

    public static void NoteWork(Work now)
    {
        if (now == _written || now.Character.Length == 0)
            return;
        try
        {
            Config.Trouble.WriteSafely(WorkFile(Instance.Number), JsonSerializer.Serialize(now));
            _written = now;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>After a crash: what the PARDUS before was doing.</summary>
    public static Work? WorkBefore()
    {
        try
        {
            string file = WorkFile(Instance.Number);
            return File.Exists(file) ? JsonSerializer.Deserialize<Work>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The watcher itself (args: its PARDUS's process id and number): waits, then opens it again if it crashed.</summary>
    public static void Watch(string[] args)
    {
        if (args.Length < 3 || !int.TryParse(args[1], CultureInfo.InvariantCulture, out int pid)
            || !int.TryParse(args[2], CultureInfo.InvariantCulture, out int number))
            return;
        try
        {
            using var pardus = Process.GetProcessById(pid);
            pardus.WaitForExit();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        string closed = ClosedFile(pid);
        if (File.Exists(closed))
        {
            try { File.Delete(closed); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return;
        }
        var now = DateTime.Now;
        var recent = new List<DateTime>();
        try
        {
            if (File.Exists(RestartsFile(number)))
                foreach (var line in File.ReadAllLines(RestartsFile(number)))
                    if (DateTime.TryParse(line, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
                        recent.Add(at);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (!MayRestart(recent, now))
        {
            string text = $"⚠ PARDUS {RestartWindow.TotalMinutes:0} dakikada {MaxRestarts} kez beklenmedik şekilde kapandı; bu sefer kendisi açılmıyor (elle aç).";
            Log(number, text);
            // Nobody may be at the computer: without this, PARDUS stayed closed and nothing said so.
            TellTelegram(number, text);
            return;
        }
        recent = [.. recent.Where(at => now - at < RestartWindow), now];
        try { File.WriteAllLines(RestartsFile(number), recent.Select(at => at.ToString("O"))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Thread.Sleep(RestartAfter);
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe == null || !File.Exists(exe))
                return;
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            start.ArgumentList.Add(RestartedArg);
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    /// <summary>
    /// A message to the user's Telegram from the watcher (PARDUS itself is gone): its settings read from that PARDUS's
    /// profile file (the token kept encrypted for this Windows user, readable here: the same user). Nothing is sent when
    /// Telegram is off or not set up; a failure is noted in the log.
    /// </summary>
    private static void TellTelegram(int number, string text)
    {
        try
        {
            string file = Path.Combine(ProfileStore.Directory, number == 1 ? "profile.json" : $"profile-{number}.json");
            if (!File.Exists(file))
                return;
            var profile = JsonSerializer.Deserialize<BotProfile>(File.ReadAllText(file), ProfileStore.JsonOptions);
            if (profile is not { TelegramEnabled: true } || string.IsNullOrWhiteSpace(profile.TelegramToken)
                || string.IsNullOrWhiteSpace(profile.TelegramChatId))
                return;
            // The watcher has nothing else to do and no window: waiting here is fine.
            if (Update.TelegramNotifier.SendSurelyAsync(profile.TelegramToken, profile.TelegramChatId, $"PARDUS · {Environment.MachineName}\n{text}", tries: Update.TelegramNotifier.FewTries)
                    .GetAwaiter().GetResult() is string error)
                Log(number, error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Log(number, "Telegram'a haber verilemedi: " + ex.Message);
        }
    }

    /// <summary>A line in that PARDUS's log (the watcher has no window of its own).</summary>
    private static void Log(int number, string text)
    {
        try
        {
            string name = number == 1 ? "gunluk.txt" : $"gunluk-{number}.txt";
            File.AppendAllText(Path.Combine(ProfileStore.Directory, name), $"{DateTime.Now:yyyy-MM-dd} [{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
