using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Update;

namespace SekoBot.UI;

/// <summary>Telegram from the computer that keeps all the logs: bots in trouble (<see cref="BotWatch"/>); and the market's questions
/// (<see cref="MarketAnswers"/>).</summary>
internal sealed partial class MainForm
{
    private readonly BotWatch _botWatch = new();

    /// <summary>The bag of the character here, for an item's card.</summary>
    private (string Who, IEnumerable<(int Vnum, int Count)> Lots)? BagHere()
    {
        if (_engine is not { CharacterName: { Length: > 0 } who } || _engine.World?.Progress?.Inventory is not { Count: > 0 } bag)
            return null;
        return (who, bag.Where(i => i.Vnum > 0).Select(i => (i.Vnum, Math.Max(1, i.Count))).ToList());
    }

    private bool _watchingBots;
    private DateTime _botsWatchedAt;

    /// <summary>Once a minute: a bot that went silent, farms nothing or stands stopped is told of.</summary>
    private async void WatchBots()
    {
        InsightForm.SoldToNpc ??= vnum => BotEngine.MaySellToNpc(vnum, _profile);
        ItemCard.BookNow ??= () => _engine?.CurrentMarket();
        ItemCard.BagNow ??= BagHere;
        ItemCard.OpenMarket ??= name => { OpenMarketWindow(); _marketWindow?.ShowItem(name); };
        if (_watchingBots || DateTime.UtcNow - _botsWatchedAt < TimeSpan.FromMinutes(1) || !Instance.IsFirst || !AllLogs.Listening || !_profile.TelegramWatch
            || !_profile.TelegramEnabled || _profile.TelegramToken.Length == 0 || _profile.TelegramChatId.Length == 0)
            return;
        _watchingBots = true;
        _botsWatchedAt = DateTime.UtcNow;
        try
        {
            var tell = await Task.Run(() =>
                // The laptop leaves it to the computer the machines run on, when that one is on.
                AllLogsNet.HostAddress() == null && MachineNotes.Hosts(ProfileStore.Directory).Any(h => !h.Far) ? []
                : _botWatch.Tick(BotWatch.Read(AllLogs.HostFolder), DateTime.UtcNow));
            var names = tell.Count > 0 ? await Task.Run(() => HubBots().ConvertAll(b => b.Name)) : [];
            foreach (string text in tell)
            {
                WriteLog(text.Replace("\n", " "));
                var buttons = TelegramHub.NoticeButtons(text, names);
                // Something is wrong with one that still answers: what its game shows goes along.
                if (buttons != null && text.StartsWith('⚠') && names.OrderByDescending(n => n.Length).FirstOrDefault(n => text.Contains(" " + n + " ", StringComparison.Ordinal)) is { } troubled
                    && await HubOrderAsync(troubled, "ekran", _engine?.CharacterName ?? "") is (_, { } screen)
                    && await TelegramNotifier.SendScreenshotAsync(_profile.TelegramToken, _profile.TelegramChatId, screen, CancellationToken.None, text, buttons) == null)
                    continue;
                if (await TelegramNotifier.SendSurelyAsync(_profile.TelegramToken, _profile.TelegramChatId, text, buttons) is string error)
                    WriteLog(error);
            }
        }
        catch (Exception ex) { Background.Fault("Botların takibi", ex); }
        finally { _watchingBots = false; }
    }

    private DateTime _diskLookedAt;

    /// <summary>Every ten minutes: the disk running full is told (every computer of its own).</summary>
    private async void WatchDisk()
    {
        if (!Instance.IsFirst || DateTime.UtcNow - _diskLookedAt < TimeSpan.FromMinutes(10))
            return;
        _diskLookedAt = DateTime.UtcNow;
        try
        {
            if (await Task.Run(() => LowDisk(DateTime.UtcNow)) is not { } text)
                return;
            WriteLog(text);
            if (_profile is { TelegramEnabled: true, TelegramToken.Length: > 0, TelegramChatId.Length: > 0 }
                && await TelegramNotifier.SendSurelyAsync(_profile.TelegramToken, _profile.TelegramChatId, text) is string error)
                WriteLog(error);
        }
        catch (Exception ex) { Background.Fault("Disk takibi", ex); }
    }

    /// <summary>When it was told is kept on the disk: an update isn't a reason to tell it again.</summary>
    private static string? LowDisk(DateTime now)
    {
        if (Path.GetPathRoot(Path.GetFullPath(ProfileStore.Directory)) is not { Length: > 0 } root)
            return null;
        var drive = new DriveInfo(root);
        if (!drive.IsReady)
            return null;
        string note = Path.Combine(ProfileStore.Directory, "disk-uyarisi.txt");
        (DateTime, long)? told = File.Exists(note) && long.TryParse(File.ReadAllText(note), out long free) ? (File.GetLastWriteTimeUtc(note), free) : null;
        string? text = DiskWatch.Say(Environment.MachineName, root, drive.AvailableFreeSpace, drive.TotalSize, told, now);
        if (text != null)
            File.WriteAllText(note, drive.AvailableFreeSpace.ToString());
        return text;
    }

    private DateTime _goalsLookedAt;
    private bool _lookingAtGoals;

    /// <summary>Once a minute: a goal of "Analiz → Hedefler" reached is told (by the computer the logs come to).</summary>
    private async void WatchGoals()
    {
        if (_lookingAtGoals || DateTime.UtcNow - _goalsLookedAt < TimeSpan.FromMinutes(1) || !Instance.IsFirst || !AllLogs.Listening)
            return;
        (_lookingAtGoals, _goalsLookedAt) = (true, DateTime.UtcNow);
        try
        {
            foreach (string text in await Task.Run(() => Goals.Tick(AllLogs.HostFolder, DateTime.Now)))
            {
                WriteLog(text);
                if (_profile is { TelegramEnabled: true, TelegramToken.Length: > 0, TelegramChatId.Length: > 0 }
                    && await TelegramNotifier.SendSurelyAsync(_profile.TelegramToken, _profile.TelegramChatId, text) is string error)
                    WriteLog(error);
            }
        }
        catch (Exception ex) { Background.Fault("Hedeflerin takibi", ex); }
        finally { _lookingAtGoals = false; }
    }

    /// <summary>"/firsat", "/olum", "/hedef", "/servet": from what this computer has written down.</summary>
    private Task<string> TelegramAnswerAsync(string command, CancellationToken cancel)
    {
        var junk = _profile.LootThrow.ToArray();
        return Task.Run(() =>
        {
            var now = DateTime.Now;
            string folder = AllLogs.HostFolder;
            bool Junk(string name) => junk.Any(v => string.Equals(Memory.ItemBook.NameOf(v), name, StringComparison.CurrentCultureIgnoreCase));
            if (command == "olum")
                return TelegramAnswers.Deaths(DeathBook.All(folder), now);
            if (command == "hedef")
                return TelegramAnswers.GoalsOf(Goals.Of(Goals.Load(folder), Goals.Now(folder), Growth.All(folder), Goals.Levels(folder), now), now);
            if (command == "alislar")
                return TelegramAnswers.BoughtOf(BuyBook.Read(folder).All, now);
            if (command == "ping")
                return TelegramAnswers.Pings(LinkBook.All(folder), now.ToUniversalTime());
            if (command == "oyuncular")
                return TelegramAnswers.Met(PlayerBook.Load(Path.Combine(folder, PlayerBook.FileName))?.Players ?? [], BlackList.Has, now);
            if (command == "oneri")
                return TelegramAnswers.Tips(Advice.Read(folder, InsightForm.SellNow(folder, Junk), now));
            var source = ItemSearchSource();
            var sales = source.Book is { } read ? MarketSales.Load(BotEngine.MarketFolder, read.Map) : null;
            if (command == "servet")
            {
                var sold = new Dictionary<string, MarketSales.SoldItem>(MarketBook.NameComparer);
                foreach (var s in sales?.SoldSince(now) ?? [])
                    sold.TryAdd(s.Key, s);
                return TelegramAnswers.WealthOf(Wealth.Of(folder, source.Stats, sold, Junk, now), now);
            }
            return source.Book is not { } book || sales == null ? "🔎 Bu bilgisayarda kayıtlı pazar listesi yok; önce bir kez pazar taraması gerekiyor."
                : TelegramAnswers.Flips(Flips.Of(book.AllListings(), sales.All(), book.Own, Junk, now), now);
        }, cancel);
    }

    private async Task<string?> TelegramMarketAsync(string token, string chat, bool price, string words, CancellationToken cancel)
    {
        var (answer, picture) = await MarketAnswerAsync(price, words, cancel);
        return picture != null ? await TelegramNotifier.SendScreenshotAsync(token, chat, picture, cancel) : answer;
    }

    private async Task<(string? Text, byte[]? Picture)> MarketAnswerAsync(bool price, string words, CancellationToken cancel)
    {
        if (words.Length == 0)
            return (price ? MarketAnswers.PriceUse : MarketAnswers.SearchUse, null);
        return await Task.Run<(string?, byte[]?)>(() =>
        {
            var source = ItemSearchSource();
            if (source.Book is not { } book)
                return ("🔎 Bu bilgisayarda kayıtlı pazar listesi yok; önce bir kez pazar taraması gerekiyor.", null);
            var search = new ItemSearch(book.AllListings());
            var now = DateTime.Now;
            if (!price)
                return (MarketAnswers.Search(search, source.Stats, words, now), null);
            if (MarketAnswers.Pick(search, words) is not { } key)
                return ($"📈 \"{words}\": okunan dükkânlarda böyle bir eşya yok.", null);
            var days = MarketHistory.Load(BotEngine.MarketFolder, book.Map).Of(key).Where(d => d.Way == MarketHistory.MarketWay && d.Average > 0).TakeLast(30).ToList();
            var sold = MarketSales.Load(BotEngine.MarketFolder, book.Map).SoldSince(now).Find(s => MarketBook.NameComparer.Equals(s.Key, key));
            return (null, MarketAnswers.Picture(key, days, source.Stats.GetValueOrDefault(key), sold, now));
        }, cancel);
    }
}
