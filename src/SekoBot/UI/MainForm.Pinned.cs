using System.Globalization;
using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The bot stopped because the character couldn't get away from a place (<see cref="BotEngine.PinnedReason"/>): it used
/// to stand there until someone came (2026-12-23 04:54: hours at night). Now it goes on by itself: started again after a
/// minute (the mobs around move on, the way is looked for anew), the next time the game is started again, after that
/// tried now and then. The user's stop ends it.
/// </summary>
internal sealed partial class MainForm
{
    internal enum PinnedStep { StartAgain, RestartGame, GiveUp }

    private readonly List<DateTime> _pinnedStops = [];
    private DateTime? _pinnedAgainAt;
    private PinnedStep _pinnedStep;
    private bool _pinnedLogRead;
    /// <summary>What is started again: the farm, or the market watch that ended by itself.</summary>
    private int _pinnedMode = FarmMode;

    /// <summary>Stops older than this don't count any more.</summary>
    internal static readonly TimeSpan PinnedCounts = TimeSpan.FromHours(2);

    /// <summary>What is done after this many such stops lately, and how long after the stop.</summary>
    internal static (PinnedStep Step, TimeSpan After) PinnedNext(int stops) => stops switch
    {
        <= 1 => (PinnedStep.StartAgain, TimeSpan.FromMinutes(1)),
        2 => (PinnedStep.RestartGame, TimeSpan.FromSeconds(20)),
        <= 6 => (PinnedStep.StartAgain, TimeSpan.FromMinutes(15)),
        _ => (PinnedStep.GiveUp, TimeSpan.Zero),
    };

    /// <summary>The bot stopped by itself (see BotStopped).</summary>
    private void PinnedStopped(string reason)
    {
        _pinnedAgainAt = null;
        if (!reason.StartsWith(BotEngine.PinnedReason, StringComparison.Ordinal))
            return;
        var now = DateTime.Now;
        _pinnedStops.RemoveAll(t => now - t > PinnedCounts);
        _pinnedStops.Add(now);
        var (step, after) = PinnedNext(_pinnedStops.Count);
        if (step == PinnedStep.GiveUp)
        {
            WriteLog($"🧱 {_pinnedStops.Count}. kez sıkışıldı; kendiliğinden yeniden denenmeyecek, elle kurtarılmalı.");
            return;
        }
        _pinnedStep = step;
        _pinnedMode = FarmMode;
        _pinnedAgainAt = now + after;
        string wait = after.TotalMinutes >= 1 ? $"{after.TotalMinutes:0} dakika" : $"{after.TotalSeconds:0} saniye";
        WriteLog($"🧱 Karakter sıkıştı; {wait} sonra " + (step == PinnedStep.RestartGame ? "oyun yeniden başlatılıp devam edilecek." : "kendiliğinden yeniden denenecek.") +
                 " (Durdur / F11 bunu iptal eder.)");
    }

    /// <summary>The market watch ended by an error (a shop window that never closed…): tried again like a pinned farm.</summary>
    private void MarketFailed()
    {
        var now = DateTime.Now;
        _pinnedStops.RemoveAll(t => now - t > PinnedCounts);
        _pinnedStops.Add(now);
        var (step, after) = PinnedNext(_pinnedStops.Count);
        if (step == PinnedStep.GiveUp)
        {
            WriteLog($"🛒 Pazar takibi {_pinnedStops.Count}. kez hatayla bitti; kendiliğinden yeniden denenmeyecek.");
            return;
        }
        _pinnedStep = step;
        _pinnedMode = MarketMode;
        _pinnedAgainAt = now + after;
        string wait = after.TotalMinutes >= 1 ? $"{after.TotalMinutes:0} dakika" : $"{after.TotalSeconds:0} saniye";
        WriteLog($"🛒 Pazar takibi hatayla bitti; {wait} sonra " + (step == PinnedStep.RestartGame ? "oyun yeniden başlatılıp devam edilecek." : "kendiliğinden yeniden denenecek.") +
                 " (Durdur / F11 bunu iptal eder.)");
    }

    private readonly DateTime _openedAt = DateTime.Now;

    /// <summary>
    /// No game a minute after PARDUS updated itself, and the log says the market watch had ended by an error with the
    /// game closing right after: the game is opened again and the watch gone on with.
    /// </summary>
    private void LostGameTick(DateTime now)
    {
        if (_pinnedLogRead || Vision || now - _openedAt < TimeSpan.FromMinutes(1))
            return;
        _pinnedLogRead = true;
        if (_resume != null || _games.Count > 0 || _updating || _updatingAll || !LeftWithTheGame(LastLogLines(), now))
            return;
        WriteLog("🛒 Güncellemeden önce pazar takibi hatayla bitmiş, oyun da kapanmıştı; oyun açılıp devam edilecek.");
        if (OpenGameCommand(true, "Kapanan oyun yeniden açıldı", MarketMode) is { } reply && _resume == null)
            WriteLog(reply);
    }

    /// <summary>The user's stop: nothing tried again.</summary>
    private void PinnedCancel()
    {
        if (_pinnedAgainAt == null)
            return;
        _pinnedAgainAt = null;
        WriteLog("🧱 Yeniden deneme iptal edildi; bot durdu.");
    }

    private void PinnedTick(BotEngine e, DateTime now)
    {
        if (!_pinnedLogRead)
        {
            _pinnedLogRead = true;
            if (!Vision && LeftPinned(LastLogLines(), now))
            {
                _pinnedStops.Add(now);
                _pinnedStep = PinnedStep.StartAgain;
                _pinnedAgainAt = now + TimeSpan.FromSeconds(15);
                WriteLog("🧱 Güncellemeden önce bot sıkıştığı için durmuştu; birazdan yeniden denenecek.");
            }
            else if (!Vision && LeftMarket(LastLogLines(), now))
            {
                _pinnedMode = MarketMode;
                _pinnedStep = PinnedStep.StartAgain;
                _pinnedAgainAt = now + TimeSpan.FromSeconds(15);
                WriteLog("🛒 Güncellemeden önce pazar takibi kendiliğinden bitmişti; birazdan yeniden denenecek.");
            }
        }
        if (_pinnedAgainAt is not DateTime at)
            return;
        if (e.BotRunning || e.Fishing || e.ScanningMarket || e.ScanningArea || Vision)
        {
            _pinnedAgainAt = null; // something else started meanwhile
            return;
        }
        if (now < at || _updating || _updatingAll || _pendingUpdate != null || WaitingToGoOn || e.World is not { Dead: false } world
            || world.MapName.Length == 0 || BotEngine.IsLoginScreen(world.MapName))
            return;
        _pinnedAgainAt = null;
        if (_pinnedStep == PinnedStep.RestartGame)
        {
            RestartGameCommand(work: true);
            if (_restart != RestartStage.None || _resume != null)
                return;
            WriteLog("🧱 Oyun yeniden başlatılamadı; bot olduğu yerden yeniden deniyor.");
        }
        StartWork(e, _pinnedMode, _pinnedMode == MarketMode ? "Pazar takibi yeniden deneniyor" : "Sıkışmadan sonra yeniden deneniyor");
        _pinnedMode = FarmMode;
    }

    private DateTime _heavyLookedAt, _heavyNotBefore;

    /// <summary>The market watch in a game that mostly stands still: the game closed and opened anew, the watch gone on with.</summary>
    private void HeavyGameTick(BotEngine e, DateTime now)
    {
        if (now - _heavyLookedAt < TimeSpan.FromSeconds(30) || !_profile.MarketFreshGame || !_profile.AutoLogin || now < _heavyNotBefore)
            return;
        _heavyLookedAt = now;
        if (!e.ScanningMarket || _updating || _updatingAll || _pendingUpdate != null || _restart != RestartStage.None)
            return;
        TimeSpan open;
        double gb, has = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824d;
        try
        {
            using var game = System.Diagnostics.Process.GetProcessById((int)e.Window.ProcessId);
            open = now - game.StartTime;
            gb = game.PrivateMemorySize64 / 1073741824d;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return; }
        if (e.GameHeavy(open, has > 0 && gb > has) is not double share)
            return;
        _heavyNotBefore = now + BotEngine.HeavyAfter;
        WriteLog($"🔄 Oyun ağırlaştı: son 10 dakikada donuk geçen süre %{share * 100:0} ({open.TotalHours:0.0} saattir açık, {gb:0.0} GB bellek tutuyor; bilgisayarda {has:0.0} GB var). Pazar yeniden hızlansın diye oyun kapatılıp açılacak.");
        string said = RestartGameCommand(work: true);
        if (_restart == RestartStage.None && _resume == null)
            WriteLog("🔄 Oyun yeniden açılamadı: " + said);
    }

    private readonly SekoBot.Native.LostLine _lostLine = new();

    /// <summary>The game without its server but still showing the world (no login screen comes): closed and opened anew, the work gone on with.</summary>
    private void LostLineTick(BotEngine e, DateTime now)
    {
        if (_link is not { Looked: true } link || _restart != RestartStage.None)
            return;
        var world = e.World;
        bool playing = !Vision && !_updating && !_updatingAll && (e.BotRunning || e.Fishing || e.ScanningMarket)
            && world is { MapName.Length: > 0 } && !BotEngine.IsLoginScreen(world.MapName) && !world.MapName.StartsWith('_');
        if (_lostLine.Tick(now, e.Window.ProcessId, playing, link.Server, world?.Progress?.Exp, link.Online, e.GameStillMsNow >= StillGame.TellMs) is not { } gone)
            return;
        string text = $"{SekoBot.Native.LostLine.Told} ({gone.TotalSeconds:0} saniyedir bağlantı yok, EXP değişmiyor) ama giriş ekranına düşmedi.";
        WriteLog(text);
        string said = RestartGameCommand(work: true, atOnce: true);
        e.Notify(text + "\n" + said);
        if (_restart == RestartStage.None && _resume == null)
            WriteLog("🔌 Oyun yeniden açılamadı: " + said);
    }

    private static IReadOnlyList<string> LastLogLines()
    {
        try
        {
            using var file = new FileStream(LogFile.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(Math.Max(0, file.Length - 64 * 1024), SeekOrigin.Begin);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd().Split('\n');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// The log says: stopped pinned (within the last 8 hours), not started since, and PARDUS closed after that only to
    /// update itself (a PARDUS the user opened starts nothing by itself).
    /// </summary>
    internal static bool LeftPinned(IReadOnlyList<string> lines, DateTime now) =>
        LeftBy(lines, now, ["] Bot başladı"], ["] Bot durdu:"], BotEngine.PinnedReason);

    /// <summary>The same for the continuous market watch that ended because no shop opened.</summary>
    internal static bool LeftMarket(IReadOnlyList<string> lines, DateTime now) =>
        LeftBy(lines, now, ["] Bot başladı", "Sürekli pazar takibi başladı", "Pazar taraması başladı", "Balık tutma başladı"],
            ["] Bot durdu:", "Sürekli pazar takibi bitti", BotEngine.ScanFault], "bitti (" + BotEngine.ShopClicksWithoutOpen + " " + BotEngine.NoShopOpened)
        || LeftByFault(lines, now);

    private static bool LeftByFault(IReadOnlyList<string> lines, DateTime now) =>
        LeftBy(lines, now, ["] Bot başladı", "Sürekli pazar takibi başladı", "Pazar taraması başladı", "Balık tutma başladı"],
            ["] Bot durdu:", "Sürekli pazar takibi bitti", BotEngine.ScanFault], BotEngine.ScanFault);

    /// <summary>The market watch ended by an error and the game closed within ten minutes after it.</summary>
    internal static bool LeftWithTheGame(IReadOnlyList<string> lines, DateTime now)
    {
        if (!LeftByFault(lines, now))
            return false;
        int fault = lines.Count - 1;
        while (!lines[fault].Contains(BotEngine.ScanFault, StringComparison.Ordinal))
            fault--;
        return At(lines[fault]) is DateTime ended && lines.Skip(fault + 1).Any(l =>
            l.Contains("Seçilen pencere kapandı", StringComparison.Ordinal) && At(l) is DateTime closed && closed - ended <= TimeSpan.FromMinutes(10))
            // Closed by PARDUS itself to open it anew, the watch ended by an error in between.
            || At(lines[fault]) is DateTime failed && lines.Take(fault).Any(l =>
                l.Contains("Oyun sonlandırıldı (yeniden başlatma için)", StringComparison.Ordinal) && At(l) is DateTime killed && failed - killed <= TimeSpan.FromMinutes(5));
    }

    private static DateTime? At(string line) =>
        line.Length >= 21 && DateTime.TryParseExact(line[..21], "yyyy-MM-dd '['HH:mm:ss']'", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;

    private static bool LeftBy(IReadOnlyList<string> lines, DateTime now, string[] started, string[] stopped, string reason)
    {
        int stop = -1;
        for (int i = lines.Count - 1; i >= 0 && stop < 0; i--)
        {
            if (started.Any(x => lines[i].Contains(x, StringComparison.Ordinal)))
                return false;
            if (stopped.Any(x => lines[i].Contains(x, StringComparison.Ordinal)))
                stop = i;
        }
        if (stop < 0 || !lines[stop].Contains(reason, StringComparison.Ordinal) || At(lines[stop]) is not DateTime at || now - at > TimeSpan.FromHours(8))
            return false;
        int opened = 0, updated = 0;
        for (int i = stop + 1; i < lines.Count; i++)
        {
            if (lines[i].Contains("PARDUS yeniden başlatılıyor…", StringComparison.Ordinal))
                updated++;
            else if (lines[i].Contains("] PARDUS ", StringComparison.Ordinal) && lines[i].TrimEnd().EndsWith("başlatıldı.", StringComparison.Ordinal))
                opened++;
        }
        return updated > 0 && opened <= updated;
    }
}
