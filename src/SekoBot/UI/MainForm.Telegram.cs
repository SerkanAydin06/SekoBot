using System.Diagnostics;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Native;
using SekoBot.Recording;
using SekoBot.Update;
using SekoBot.Vision;

namespace SekoBot.UI;

/// <summary>Commands written to the Telegram bot and their answers (status, screenshot, whispers, update), the shared status file.</summary>
internal sealed partial class MainForm
{
    // ── Telegram commands ──

    private readonly CancellationTokenSource _telegramCts = new();

    /// <summary>
    /// The next Telegram update to read; -1: none read yet, the ones waiting are skipped (written while PARDUS was
    /// closed or the commands were off). Kept here, not in the loop, so a restart after an error goes on from where it
    /// was and the commands written meanwhile are still answered.
    /// </summary>
    private long _telegramOffset = -1;

    /// <summary>The bot key whose "/" command menu was set (setMyCommands); a new key gets it again.</summary>
    private string? _telegramMenuFor;

    /// <summary>
    /// Reads what the user writes to their Telegram bot and answers (runs on the UI thread between waits): "durum" the
    /// numbers, "dur" stops, "başla" starts. Only the saved chat counts. Kept going by <see cref="Background"/>: an
    /// unexpected error is logged and the loop started again (it used to end silently, commands then went unanswered).
    /// </summary>
    private Task TelegramCommandsAsync(CancellationToken cancel) =>
        Background.SuperviseAsync(TelegramCommandLoopAsync, "Telegram komut dinleyicisi", cancel);

    private async Task TelegramCommandLoopAsync(CancellationToken cancel)
    {
        string? lastError = null;
        while (!cancel.IsCancellationRequested)
        {
            string token = _profile.TelegramToken, chat = _profile.TelegramChatId.Trim();
            if (!_profile.TelegramEnabled || !_profile.TelegramCommands || token.Length == 0 || chat.Length == 0)
            {
                _telegramOffset = -1;
                await Task.Delay(5000, cancel);
                continue;
            }
            // The "/" menu set once for each bot key (a new key gets it too).
            if (_telegramMenuFor != token && await TelegramNotifier.SetMenuAsync(token, TelegramText.Menu, cancel) == null)
                _telegramMenuFor = token;
            bool skipOld = _telegramOffset < 0;
            var (messages, error) = await TelegramNotifier.ReadAsync(token, Math.Max(0, _telegramOffset), skipOld ? 0 : 25, cancel);
            if (error != null)
            {
                if (error != lastError)
                    WriteLog(error);
                lastError = error;
                await Task.Delay(15000, cancel);
                continue;
            }
            lastError = null;
            if (skipOld)
                _telegramOffset = 0;
            foreach (var (id, from, text, replyTo) in messages)
            {
                // Moved past first: a command that fails is not read (and failed) again and again.
                _telegramOffset = Math.Max(_telegramOffset, id + 1);
                if (skipOld || from != chat || text.Length == 0)
                    continue;
                await TelegramCommandAsync(token, chat, text, replyTo, cancel);
            }
        }
    }

    /// <summary>One command answered. Its error is logged and answered; the next commands are still read.</summary>
    private async Task TelegramCommandAsync(string token, string chat, string text, string replyTo, CancellationToken cancel)
    {
        string? reply;
        try
        {
            if (TelegramNotifier.IsUpdateCommand(text, replyTo))
            {
                if (!TelegramUpdateAllowed(token, chat))
                    return;
                if (_updating || _updatingAll || _checkingUpdate)
                    reply = "⬆ Güncelleme zaten denetleniyor ya da kuruluyor; biraz bekle.";
                else
                {
                    WindowLayout.TellAll(WindowLayout.AllUpdate, Handle);
                    await UpdateAndResumeAsync(chat);
                    reply = null;
                }
            }
            else if (TelegramNotifier.Command(text) == "ekran" && (text.TrimStart().StartsWith('/') || WhisperSender.WhisperFrom(replyTo) == null))
                reply = await TelegramScreenshotAsync(token, chat, cancel);
            else if (TelegramNotifier.Command(text) == "rapor" && (text.TrimStart().StartsWith('/') || WhisperSender.WhisperFrom(replyTo) == null))
                reply = await TelegramReportAsync(token, chat, string.Join(' ', text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)), cancel);
            else if (TelegramNotifier.Command(text) is "ara" or "fiyat" && (text.TrimStart().StartsWith('/') || WhisperSender.WhisperFrom(replyTo) == null))
                reply = await TelegramMarketAsync(token, chat, TelegramNotifier.Command(text) == "fiyat", MarketAnswers.Words(text), cancel);
            else
                reply = TelegramMessage(text, replyTo);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            string command = TelegramNotifier.Command(text);
            Background.Fault($"Telegram komutu \"{command}\"", ex);
            reply = $"⚠ \"{command}\" komutu yerine getirilemedi; ayrıntı PARDUS günlüğünde.";
        }
        if (reply == null)
            return;
        if (await TelegramNotifier.SendAsync(token, chat, reply) is string sendError)
            WriteLog(sendError);
    }

    private async Task<string?> TelegramScreenshotAsync(string token, string chat, CancellationToken cancel)
    {
        var engine = _engine;
        if (engine == null) return "Oyun penceresi bağlı değil.";
        long requested = Stopwatch.GetTimestamp();
        try
        {
            while (Stopwatch.GetElapsedTime(requested) < TimeSpan.FromSeconds(4))
            {
                cancel.ThrowIfCancellationRequested();
                if (engine != _engine || !WindowService.IsAlive(engine.Window, out _)) return "Oyun penceresi kapandı veya bağlantı değişti.";
                if (engine.GameMinimized) return "Oyun penceresi küçültülmüş; fotoğraf için bilgisayarda oyunu geri aç.";
                if (!engine.UsesWindowCapture) return "Bu ekran yakalama yöntemiyle oyunun fotoğrafı gönderilemiyor.";
                using var image = engine.CopyWindowFrameSince(requested);
                if (image == null)
                {
                    await Task.Delay(100, cancel);
                    continue;
                }
                byte[] jpeg = await Task.Run(() => ScreenshotJpeg(image), cancel);
                if (!_profile.TelegramCommands || !_profile.TelegramEnabled || _profile.TelegramToken != token ||
                    _profile.TelegramChatId.Trim() != chat || engine != _engine) return null;
                return await TelegramNotifier.SendScreenshotAsync(token, chat, jpeg, cancel);
            }
            return "Oyun penceresinden dört saniye içinde yeni görüntü alınamadı.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            return "Oyun penceresinin görüntüsü hazırlanamadı.";
        }
    }

    internal static byte[] ScreenshotJpeg(Bitmap image)
    {
        double scale = Math.Min(1d, 2560d / Math.Max(image.Width, image.Height));
        using var resized = new Bitmap(image, Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
        using var buffer = new MemoryStream();
        resized.Save(buffer, System.Drawing.Imaging.ImageFormat.Jpeg);
        return buffer.ToArray();
    }

    /// <summary>
    /// An answer to a whisper notice ("Yanıtla" on "💬 Fısıltı — Ali …") is sent to that player in the
    /// game; "yaz Ali merhaba" too. Anything else is a command (durum / dur / başla).
    /// </summary>
    private string TelegramMessage(string text, string replyTo)
    {
        if (WhisperSender.WhisperFrom(replyTo) is string player)
            return Whisper(WhisperInbox.CharacterOf(replyTo), player, text.Trim());
        string command = TelegramNotifier.Command(text);
        // Telegram writes "/start" by itself when the bot is first opened: the list, not the farm started.
        if (command == "start" && text.TrimStart().StartsWith('/'))
            return TelegramText.Help;
        if (command is "yaz" or "cevap")
        {
            string rest = text.Trim().TrimStart('/');
            rest = rest[(rest.IndexOf(' ') is int space and > 0 ? space + 1 : rest.Length)..];
            // Answering a notice of another character ("Yanıtla" + "yaz Ali …"): written from that character.
            return WhisperSender.Parse(rest) is (string to, string message)
                ? Whisper(WhisperInbox.CharacterOf(replyTo), to, message)
                : "✍ Kullanım: yaz İsim mesaj\nÖrnek: yaz Ali selam, birazdan geliyorum\nYa da fısıltı bildirimine \"Yanıtla\" deyip cevabını yaz.";
        }
        return TelegramCommand(command, text);
    }

    /// <summary>
    /// A message to a player from <paramref name="character"/>'s game: this one's when it plays it (or none
    /// is named), else handed to the SekoBot that plays it (only the first SekoBot reads Telegram).
    /// </summary>
    private string Whisper(string? character, string to, string text)
    {
        string mine = _engine?.CharacterName ?? "";
        if (character == null || character.Equals(mine, StringComparison.OrdinalIgnoreCase))
            return _engine?.QueueWhisper(to, text) ?? "Oyun bağlı değil.";
        if (WhisperInbox.SekoBotOf(character) is int other && other != Instance.Number)
            return WhisperInbox.Send(other, to, text)
                ? $"✉ {character} ({other}. PARDUS) {to} kişisine yazacak: \"{text}\". Gidince ondan haber gelir."
                : "Mesaj öbür PARDUS'a iletilemedi; birazdan tekrar dene.";
        return $"{character} şu an açık bir PARDUS'ta görünmüyor; mesaj gönderilemedi.";
    }

    /// <summary>Answers the first SekoBot handed to this one (its character was whispered to): written in this game.</summary>
    private void CheckWhisperInbox()
    {
        if (_engine is not { } engine)
            return;
        List<WhisperInbox.Letter> letters;
        try { letters = WhisperInbox.Take(Instance.Number); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        foreach (var letter in letters)
        {
            string result = engine.QueueWhisper(letter.To, letter.Text);
            WriteLog(result);
            engine.Notify(result);
        }
    }

    internal static string? ActiveWorkName(bool farm, bool market, bool fishing, bool area) =>
        fishing ? ModeName(FishingMode) : market ? ModeName(MarketMode) : farm ? ModeName(FarmMode)
        : area ? "alan taraması" : null;

    private string? ActiveWork => _engine is { } e
        ? ActiveWorkName(e.BotRunning, e.ScanningMarket, e.Fishing, e.ScanningArea) : null;

    private string TelegramCommand(string command, string text = "")
    {
        switch (command)
        {
            case "yardim" or "help" or "komutlar" or "komut" or "?":
                return TelegramText.Help;
            case "durum" or "status" or "d":
                return AllStatuses();
            case "dur" or "stop":
                if (_ipBack != null && _engine == null) { _ipBack = null; WriteLog("⏹ Eski IP beklenmiyor artık; oyun açılmayacak."); return "⏹ Eski IP'nin dönmesi artık beklenmiyor; oyun kendiliğinden açılmayacak.\nAçmak için: /basla"; }
                if (CancelGoingOn("Telegram'dan durduruldu")) return "⏹ Mola / yeniden giriş iptal edildi; bot durdu.\nYeniden başlatmak için: /basla";
                if (ActiveWork is not string stopping) return "⏸ Bot zaten duruyor.\nBaşlatmak için: /basla";
                StopBot("Telegram'dan durduruldu", byUser: true, afterFight: true);
                return $"⏹ Durduruluyor ({stopping}); dövüşteyse dövüş bitince duracak.\nDurumu görmek için: /durum";
            case "restart" or "yenidenbaslat":
                return OpenGameCommand(false, "Telegram'dan oyun açıldı") ?? RestartGameCommand();
            case "kapat" or "oyunukapat" or "close":
                return CloseGameCommand();
            case "basla" or "start":
                if (ActiveWork is string active) return $"▶ Bot zaten çalışıyor ({active}).\nDurumu görmek için: /durum";
                if (_updating || _updatingAll) return "⬆ PARDUS şu an güncelleniyor; bitince bot kendisi devam eder.";
                if (_engine is not { } engine) return OpenGameCommand(true, "Telegram'dan başlatıldı") ?? "⚠ Başlatılamadı: oyun bağlı değil.";
                // On the login screen or the character select: logged in, "Başla" pressed, then the work started.
                if (_mode == FarmMode && EnterGameAndWork(engine, "Telegram'dan başlatıldı") is string entering) return entering;
                bool started = TryStartMode(engine, _mode, _dryRun.Checked, out string error);
                if (started) _stopReason = null;
                UpdateControls();
                UpdateStats();
                string reply = started ? $"▶ {char.ToUpper(ModeName(_mode)[0])}{ModeName(_mode)[1..]} başladı.\nDurumu görmek için: /durum" : $"⚠ Başlatılamadı: {error}";
                WriteLog(reply);
                return reply;
            default:
                return TelegramText.Unknown(text);
        }
    }

    private DateTime _statusSharedAt;

    /// <summary>This SekoBot's status for "durum" on Telegram: every SekoBot writes it (durum-N.txt) every
    /// 10 s, the first one (the one Telegram talks to) puts them all together.</summary>
    private DateTime _cardMadeAt;
    private string _cardMadeFor = "";

    private void ShareStatus(string name)
    {
        // Sent on once a second: no need to be made more often.
        if (DateTime.UtcNow - _cardMadeAt >= TimeSpan.FromSeconds(1) || name != _cardMadeFor)
        {
            (_cardMadeAt, _cardMadeFor) = (DateTime.UtcNow, name);
            ShareCard(name);
        }
        if (DateTime.UtcNow - _statusSharedAt < TimeSpan.FromSeconds(10))
            return;
        _statusSharedAt = DateTime.UtcNow;
        try
        {
            Directory.CreateDirectory(ProfileStore.Directory);
            File.WriteAllText(StatusFile(Instance.Number), StatusTitle(name) + "\n" + TelegramStatus());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>This bot's column in "Tüm günlükler" (written by <see cref="AllLogs"/>'s own thread).</summary>
    private void ShareCard(string name)
    {
        var e = _engine;
        var sum = SummaryNow();
        var session = e?.Stats.Session;
        var (hp, mp) = e == null ? (null, null) : _profile.ScreenPlay ? e.VisionPotionsLeft : e.PotionsLeft();
        var state = e?.State;
        AllLogs.Show(new BotCard(name, e?.World?.Level ?? e?.VisionExp?.Last?.Level ?? 0, sum.Now, sum.NowTone,
            e is { BotRunning: true } or { ScanningMarket: true } or { Fishing: true }, state?.Hp, state?.Mp,
            e?.World?.Progress?.FreeSlots(), hp, mp,
            _profile.ScreenPlay ? e?.VisionKills ?? 0 : session?.Kills ?? 0, _profile.ScreenPlay ? e?.VisionExp?.Gained ?? 0 : session?.Exp ?? 0,
            _profile.ScreenPlay ? e?.VisionYang ?? 0 : session?.Yang ?? 0, _profile.ScreenPlay ? e?.VisionDeaths ?? 0 : e?.Stats.Deaths ?? 0,
            sum.RunTime, sum.Alerts.Count > 0 ? sum.Alerts[0].Text : "", _link?.PublicIp ?? "", Environment.MachineName,
            e is { Fishing: true } or { FishingPaused: true } ? "Balık" : e is { ScanningMarket: true } ? "Pazar" : e is { BotRunning: true } ? "Farm" : "",
            Money: e?.World?.Progress?.Yang, Bag: BagNow(e?.World?.Progress), Use: _profile.ScreenPlay ? null : e?.TimeUse.Minutes,
            Potions: _profile.ScreenPlay || session == null ? null : session.HpPotionsUsed + session.MpPotionsUsed, Place: e?.PlaceNow(), Death: e?.LastDeath is { } death && DateTime.Now - death.At < TimeSpan.FromMinutes(10) ? death : null,
            Got: _profile.ScreenPlay ? null : e?.DayItems.Today(name, DateTime.Now),
            LevelExp: _profile.ScreenPlay ? null : e?.World?.Progress?.Exp, LevelLeft: _profile.ScreenPlay ? null : e?.World?.Progress?.NeedExp,
            Ping: _link?.PingMs, Vpn: _link?.Vpn ?? "", Link: _link?.Meter.Recent(), Points: _profile.ScreenPlay ? "" : e?.PointsLeft ?? ""));
    }

    private (DateTime At, BagLot[]? Lots) _bagLots;

    /// <summary>The bag for "Servet" (put together again every half minute at most).</summary>
    private BagLot[]? BagNow(SekoBot.Memory.CharacterProgress? progress)
    {
        if (progress is not { Inventory.Count: > 0 })
            return null;
        if (_bagLots.Lots == null || DateTime.UtcNow - _bagLots.At > TimeSpan.FromSeconds(30))
            _bagLots = (DateTime.UtcNow, Wealth.Lots(progress.Inventory));
        return _bagLots.Lots;
    }

    private static string StatusFile(int number) => Path.Combine(ProfileStore.Directory, $"durum-{number}.txt");

    private static string StatusTitle(string name) =>
        $"👤 {(name.Length > 0 ? name : "Karakter henüz bilinmiyor")}" + (Instance.IsFirst ? "" : $" · {Instance.Number}. PARDUS");

    /// <summary>"durum": this SekoBot's status and every other SekoBot's open now (written within the last minute).</summary>
    private string AllStatuses()
    {
        var parts = new List<string> { StatusTitle(_engine?.CharacterName ?? "") + "\n" + TelegramStatus() };
        for (int n = 1; n <= 6; n++)
        {
            if (n == Instance.Number)
                continue;
            try
            {
                var file = new FileInfo(StatusFile(n));
                if (file.Exists && DateTime.UtcNow - file.LastWriteTimeUtc < TimeSpan.FromMinutes(1))
                    parts.Add(File.ReadAllText(file.FullName).Trim());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return string.Join("\n\n", parts);
    }

    private string TelegramStatus()
    {
        if (_engine == null)
            return "🔌 PARDUS açık ama oyun bağlı değil.\nOyunu açıp farmı başlatmak için: /basla";
        if (_profile.ScreenPlay)
            return VisionTelegramStatus(_engine);
        var s = _engine.Stats;
        var world = _engine.World;
        var lines = new List<string> { _engine.BotRunning ? "▶ Bot çalışıyor" : WaitingToGoOn ? "▶ Bot çalışıyor · " + WaitingText() : "⏸ Bot duruyor" + (_stopReason != null ? $" ({_stopReason})" : "") };
        if (_engine.ScanningMarket)
        {
            var c = _engine.MarketCounts;
            lines.Add((_engine.MarketWatching ? $"🔁 Pazar takibi ({c.Round}. tur)" : "🛒 Pazar taraması") +
                      $": {c.Read:N0} dükkan okundu, {c.Deals} kelepir, {c.Wanted} aranan bulundu");
        }
        if (world is { Progress: { } progress })
            lines.Add($"Sv {world.Level} · %{100.0 * progress.Exp / Math.Max(1, progress.Exp + progress.NeedExp):0.0}" +
                      (s.Session?.ToLevel is TimeSpan t ? $" (seviyeye ~{Duration(t)})" : ""));
        if (world?.Stats is { } stats)
            lines.Add($"Can %{stats.HpFraction * 100:0} · MP %{stats.MpFraction * 100:0}");
        // GÖRÜNTÜ: the mobs / EXP / yang of the memory not there (it would say 0): the screen's own counts below.
        if (_profile.ScreenPlay && s.BotUptime.TotalMinutes >= 1)
            lines.Add($"{Duration(s.BotUptime)}: {_engine.VisionKills:N0} mob, yang {Short(_engine.VisionYang)}, {_engine.VisionItems:N0} eşya");
        else if (s.Session is { } session && s.BotUptime.TotalMinutes >= 1)
        {
            double hours = s.BotUptime.TotalHours;
            lines.Add($"{Duration(s.BotUptime)}: {session.Kills:N0} mob, {Short(session.Exp)} EXP (saatte {Short((long)(session.Exp / hours))}), yang {Short(session.Yang)}");
        }
        // GÖRÜNTÜ: the EXP by the character window read once a minute.
        if (_profile.ScreenPlay && _engine.VisionExp is { Last: { } sheet } exp)
            lines.Add($"Sv {sheet.Level} · bu oturumda {Short(exp.Gained)} EXP" + (exp.PerHour is double rate ? $" (saatte {Short((long)rate)})" : "")
                      + $" · seviyeye {Short(sheet.Needed)} EXP" + (exp.ToLevel is { } left ? $" (~{Duration(left)})" : ""));
        var (hp, mp) = _profile.ScreenPlay ? _engine.VisionPotionsLeft : _engine.PotionsLeft();
        lines.Add($"İksir: HP {Count(hp)} · MP {Count(mp)}");
        if (world != null)
        {
            lines.Add($"Harita {world.MapName}, yakında {world.OtherPlayers} oyuncu");
            // The nearest five: name, level, class, guild, how far.
            foreach (var pl in (world.Players ?? []).OrderBy(pl => pl.Position.DistanceXY(world.Player)).Take(5))
            {
                var bits = new List<string> { pl.IsGm ? "GM " + pl.Name : pl.Name };
                if (pl.Level > 0) bits.Add($"Sv {pl.Level}");
                if (LiveMap.PlayerClass(pl.Class) is { Length: > 0 } cls) bits.Add(cls);
                if (LiveMap.EmpireName(pl.Empire) is { Length: > 0 } empire) bits.Add(empire);
                if (pl.Guild.Length > 0) bits.Add($"[{pl.Guild}]");
                bits.Add($"{pl.Position.DistanceXY(world.Player) / 100:0} m");
                lines.Add("  👤 " + string.Join(" · ", bits) + (pl.TargetsMe ? " ⚠ seni hedef aldı" : ""));
            }
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// "durum" in GÖRÜNTÜ mode: what the bot does, the bars, then this run's numbers, the bag and the potions —
    /// everything read from the screen (no game memory).
    /// </summary>
    private string VisionTelegramStatus(BotEngine e)
    {
        var s = e.Stats;
        bool running = e.BotRunning;
        var lines = new List<string>();
        if (running)
            lines.Add("▶ Çalışıyor" + (s.BotUptime.TotalMinutes >= 1 ? " · " + Duration(s.BotUptime) : ""));
        else if (WaitingToGoOn)
            lines.Add("⏳ " + WaitingText().TrimStart('☕', '⏳', ' '));
        else if (_visionOut)
            lines.Add("🔌 Oyundan düşüldü; bot giriş ekranında, kendisi yeniden girmeye çalışıyor");
        else
            lines.Add("⏸ Duruyor" + (_stopReason != null ? $" · {_stopReason}" : ""));
        if (running && e.VisionDoingText is { Length: > 0 } doing && doing != "Durduruldu")
            lines.Add("🎯 " + doing);
        if (e.State is { } state && (state.Hp != null || state.Mp != null))
            lines.Add((state.Hp is double hp ? "❤ Can " + TelegramText.Bar(hp) : "❤ Can —") +
                      (state.Mp is double mp ? $" · 💧 Mana %{mp * 100:0}" : ""));
        if (e.VisionExp is { Last: { } sheet } exp)
            lines.Add($"⭐ Sv {sheet.Level}" + (exp.Gained > 0 ? $" · bu oturumda {Short(exp.Gained)} EXP" : "")
                      + (exp.PerHour is double rate ? $" (saatte {Short((long)rate)})" : "")
                      + (exp.ToLevel is { } left ? $" · seviyeye ~{Duration(left)}" : ""));
        if (running || s.BotUptime.TotalMinutes >= 1)
        {
            int deaths = e.VisionDeaths;
            lines.Add($"⚔ {e.VisionKills:N0} mob · 📦 {e.VisionItems:N0} eşya · 💰 {Short(e.VisionYang)} yang"
                      + (deaths > 0 ? $" · 💀 {deaths} ölüm" : " · ölüm yok"));
        }
        var (bag, bagSub, _) = BagWords(e);
        if (bag != "—")
            lines.Add("🎒 Çanta: " + bag + (bagSub.Length > 0 ? $" ({bagSub})" : ""));
        var (hpLeft, mpLeft) = e.VisionPotionsLeft;
        if (hpLeft != null || mpLeft != null)
            lines.Add($"🧪 İksir: kırmızı {Count(hpLeft)} · mavi {Count(mpLeft)}"
                      + (hpLeft is int few && _profile.BuyPotions && few < _profile.BuyPotionsBelow ? " (azaldı, satıcıdan alınacak)" : ""));
        string area = SekoBot.Vision.VisionAreas.Selected;
        if (area.Length > 0)
            lines.Add("🗺 Farm alanı: " + area);
        return string.Join("\n", lines);
    }
}
