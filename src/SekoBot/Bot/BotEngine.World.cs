using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// Everything the bot knows about the game comes from memory (see <see cref="GameWorldReader"/>):
/// HP/MP, position, camera, dead, the mobs around and the selected mob. Read once per analysed frame.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>The bot stops when memory can't be read for this long (loading screens are shorter).</summary>
    private static readonly TimeSpan MemoryLostStop = TimeSpan.FromSeconds(15);

    private readonly object _worldGate = new();
    private GameWorldReader? _world;
    private TimeSpan _worldRetryAt = TimeSpan.FromDays(-1);
    private WorldSnapshot? _snapshot;
    private volatile string _memoryStatus = "Bellek bekleniyor";
    private bool _searchLogged;
    private readonly List<(TimeSpan Time, Vec3 Position)> _trail = [];
    private readonly object _missGate = new();
    private readonly List<(Point Spot, TimeSpan Time)> _missed = [];

    /// <summary>What memory reading is doing, for the UI.</summary>
    public string MemoryStatus => _memoryStatus;

    /// <summary>The last look at the game world from memory (null when it can't be read).</summary>
    public WorldSnapshot? World => Volatile.Read(ref _snapshot);

    /// <summary>A map's roads and mountains as the bot knows them (null: not read yet).</summary>
    public RoadMap? RoadsOf(string map) => _terrain.RoadsOf(map);

    /// <summary>The way the bot is walking now (its corners), for the live map.</summary>
    public IReadOnlyList<Vec3>? WayNow
    {
        get
        {
            try { return _brain.WayNow; }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return null; }
        }
    }

    /// <summary>What the game holds about this computer (its MAC address, the server…); null without the game.</summary>
    public GameWorldReader.Machine? MachineSeen()
    {
        lock (_worldGate)
            return _world?.ReadMachine();
    }

    /// <summary>Playing from the picture: the game's memory closed and not read (nothing of it known).</summary>
    private WorldSnapshot? NoMemory()
    {
        lock (_worldGate)
        {
            if (_world != null)
            {
                _world.Dispose();
                _world = null;
                _log("👁 GÖRÜNTÜ modu: oyunun belleği kapatıldı; bu modda bellekten hiçbir şey okunmuyor.");
            }
            _memoryStatus = "GÖRÜNTÜ modu: bellek okunmuyor";
            Volatile.Write(ref _snapshot, null);
            _worldRetryAt = TimeSpan.FromDays(-1);
        }
        return null;
    }

    private WorldSnapshot? ReadWorld(TimeSpan now)
    {
        lock (_worldGate)
        {
            if (_world == null)
            {
                if (now < _worldRetryAt)
                    return null;
                _worldRetryAt = now + TimeSpan.FromSeconds(3);
                _world = GameWorldReader.Open(_window.ProcessId, out string error);
                if (_world == null)
                {
                    _memoryStatus = "Bellek okunamıyor: " + error;
                    Volatile.Write(ref _snapshot, null);
                    return null;
                }
            }
            var snapshot = _world.Read();
            _memoryStatus = _world.Status;
            if (snapshot != null && now - _classReadAt > TimeSpan.FromSeconds(30))
            {
                _classReadAt = now;
                if (_world.ReadCharacterClass() is { Length: > 0 } cls && cls != Loot.CharacterClass)
                {
                    Loot.CharacterClass = cls;
                    _log($"Karakter sınıfı: {ClassName(cls)}; sadece bu sınıfın kullanabileceği silah ve zırhlar toplanacak.");
                }
            }
            if (_world.Searched && !_searchLogged)
            {
                _searchLogged = true;
                _log("Oyun güncellenmiş: bellekteki başlangıç noktaları kendiliğinden yeniden bulundu ✓");
            }
            // Another game server than before: its own market lists (prices differ between servers).
            if (snapshot is { Server.Length: > 0 } && MarketServers.Set(snapshot.Server))
            {
                ReleaseMarket(evenScanning: true);
                _log($"🌐 Sunucu: {snapshot.Server}. Pazar bilgileri bu sunucunun klasöründen ({MarketFolder}).");
            }
            if (snapshot != null)
                lock (_thrownPiles)
                    snapshot = MarkThrown(snapshot, _thrownPiles, now);
            if (snapshot != null && SellLootNow(snapshot, now))
                snapshot = snapshot with { SellLoot = true };
            Volatile.Write(ref _snapshot, snapshot);
            return snapshot;
        }
    }

    private TimeSpan _classReadAt = TimeSpan.FromDays(-1);

    private static string ClassName(string cls) => cls switch
    {
        "warrior" => "savaşçı", "ninja" => "ninja", "sura" => "sura", "shaman" => "şaman", _ => cls,
    };

    /// <summary>Whether the character moved in the last ~0.4 s (to tell walking from being stuck).</summary>
    private bool? Walking(WorldSnapshot? world, TimeSpan now)
    {
        if (world == null)
        {
            _trail.Clear();
            return null;
        }
        _trail.Add((now, world.Player));
        _trail.RemoveAll(t => now - t.Time > TimeSpan.FromSeconds(1));
        var past = _trail.FirstOrDefault(t => now - t.Time <= TimeSpan.FromMilliseconds(500));
        if (now - past.Time < TimeSpan.FromMilliseconds(250))
            return null; // not enough history yet
        return world.Player.DistanceXY(past.Position) > 15;
    }

    /// <summary>Parts of the screen that come and go on their own (not windows to close).</summary>
    internal static readonly HashSet<string> NotWindows =
    [
        "targetDetail", "dmNotifyer", "w_view", "w_viewSmall", "ustData", "data", "UIhandler", "taskbar",
        "miniMap", "chatBox", "dmBox", "happyHourBox", "closeCinematic", "WBP_QuestingInfoPanel",
        "reSpawn", // the death window stays "visible" after reviving (seen in the game); death is read on its own
        "chatHistoryWindow_C", // the chat history: Esc doesn't close it (seen: Esc opened the game menu instead)
        "playerProfiler", // a player's little menu (trade, message…): Esc doesn't close it either (seen: the game menu opened
                          // again and again while fighting back a player); it goes by itself
        "group", // the party's member list, on the screen as long as we are in a party: Esc doesn't close it. At the
                 // shop the Esc pressed for it closed the shop (seen 2026-12-22: 10 items took 64 s, reopened 7 times)
    ];
    private bool SamePopupOpen(string expected)
    {
        lock (_worldGate)
        {
            var windows = _world?.ReadWindowsNow();
            return windows != null && !windows.Contains(GameWorldReader.MessageWindow)
                && PopupWatch.Target(windows) == expected;
        }
    }

    private readonly HotspotMap _hotspots = new();
    private string _hotspotMap = "";
    private Vec3? _botHome;

    /// <summary>Learns where the mobs are and says where to go when none is on screen.</summary>
    private Vec3? Hotspot(WorldSnapshot? world, BotProfile profile, TimeSpan now)
    {
        if (world == null)
            return null;
        if (world.MapName != _hotspotMap)
        {
            _hotspots.Clear(); // another map
            _hotspotMap = world.MapName;
        }
        // Mobs in a lake or on a cliff the character couldn't get to don't make a place "where the mobs are".
        var noGoNow = DateTime.Now;
        _hotspots.Observe(world.Player, world.Mobs.Where(m => Wanted(m, profile, world.Level, fit: !_fitRelaxed) &&
                                                            !_noGo.Blocked(world.MapName, m.Position, noGoNow)), now);
        return BotRunning ? _hotspots.Best(world.Player, now, _botHome, profile.LeashMeters * 100) : null;
    }

    private int _inventoryWarnedAt = int.MaxValue;
    private bool _fullNoted;
    private string? _gmSeen;

    /// <summary>
    /// Stops the bot when a game master shows up, or when the inventory is full (the loot would
    /// be lost). Warns a little before the inventory is full.
    /// </summary>
    private void CheckSafety(WorldSnapshot world, BotProfile profile)
    {
        var gm = world.Players?.FirstOrDefault(p => p.LooksLikeGm);
        if (gm == null)
            _gmSeen = null;
        else if (_gmSeen != gm.Name)
        {
            _gmSeen = gm.Name;
            double metres = gm.Position.DistanceXY(world.Player) / 100;
            _log($"⚠ GM görüldü: {gm.Name} ({metres:0} m uzakta).");
            Notify($"⚠ GM görüldü: {gm.Name} ({metres:0} m uzakta)" + (profile.StopNearGm ? "; bot durduruluyor." : "."));
            Alert();
            if (profile.StopNearGm)
                StopFor($"GM görüldü ({gm.Name})");
        }

        // Walking into the town to sell is meant (see BotEngine.Sell).
        if (world.InSafeZone && profile.StopInSafeZone && !_selling && !GoingToFarm(world, profile))
        {
            _log("⚠ Karakter güvenli bölgeye (şehre) girdi; bot durduruluyor.");
            Alert();
            StopFor("güvenli bölge");
            return;
        }

        if (world.Progress?.FreeSlots() is not int free)
            return;
        // Full, nearly full, or no room left for a tall item (armour, sword: two slots one under the
        // other): throw the unwanted items when there are any, or sell them (the bot carries on). A full bag
        // with nothing to throw or sell doesn't stop the bot either (the user: "envanter dolsa da devam edecek"):
        // it goes on killing, picking up only what still fits.
        bool tight = free <= CleanAtFreeSlots || world.Progress?.TallSpace() == false;
        if (tight && StartCleaning(world, profile))
            return;
        if (free <= 0 && !_fullNoted)
        {
            _fullNoted = true;
            _log("Çanta dolu ve atılacak eşya yok: bundan sonra yalnızca yang ve çantadaki yığınlara eklenecek eşyalar toplanacak.");
        }
        else if (free > 2)
            _fullNoted = false;
        if (free <= 5 && free < _inventoryWarnedAt)
        {
            _inventoryWarnedAt = free;
            _log($"Envanterde {free} boş yer kaldı.");
        }
        else if (free > 10)
            _inventoryWarnedAt = int.MaxValue;
    }

    private void StopFor(string reason)
    {
        StopBot(reason);
        BotStopped?.Invoke(reason);
        Notify("⏹ Bot durdu: " + reason + (_lastSummary is { } summary ? "\n" + summary : ""));
    }

    private readonly Dictionary<string, TimeSpan> _notified = [];
    private bool _telegramFailed;
    private bool _wasDead;
    private int _lastLevel;

    /// <summary>A message to the user's Telegram, when switched on. The same message is sent at
    /// most once a minute; failures are logged once.</summary>
    public void Notify(string text)
    {
        var p = Profile;
        if (!p.TelegramEnabled || string.IsNullOrWhiteSpace(p.TelegramToken) || string.IsNullOrWhiteSpace(p.TelegramChatId))
            return;
        var now = _clock.Elapsed;
        lock (_notified)
        {
            if (_notified.TryGetValue(text, out var sent) && now - sent < TimeSpan.FromMinutes(1))
                return;
            _notified[text] = now;
        }
        string message = $"PARDUS · {(CharacterName.Length > 0 ? CharacterName : _window.Title)}\n{text}";
        var buttons = UI.TelegramHub.Under(text, CharacterName, UI.TelegramHub.Read(p));
        Background.Run(async () =>
        {
            string? error = await Update.TelegramNotifier.SendSurelyAsync(p.TelegramToken, p.TelegramChatId, message, buttons,
                waiting: wrong => _log("Telegram bildirimi bekliyor, gönderilene kadar yeniden denenecek: " + wrong));
            if (error != null && !_telegramFailed)
            {
                _telegramFailed = true;
                _log(error);
            }
            else if (error == null)
                _telegramFailed = false;
        }, "Telegram bildirimi");
    }

    /// <summary>Death and level-up messages while the bot runs.</summary>
    private void NotifyEvents(WorldSnapshot world)
    {
        if (world.Dead && !_wasDead)
            _deathToTell = _clock.Elapsed;
        else if (_deathToTell is { } died && _clock.Elapsed - died > DeathStoryWithin)
            TellDeath(null); // nothing was written up (dead when the bot was started)
        _wasDead = world.Dead;
        if (_lastLevel > 0 && world.Level > _lastLevel && Profile.NotifyLevelUp)
            Notify($"⭐ Seviye atladın: Sv {world.Level}");
        if (world.Level > 0)
            _lastLevel = world.Level;
    }

    private static void Alert()
    {
        // No sound device (remote desktop, VM): the alert is still in the log and on Telegram.
        try { System.Media.SystemSounds.Exclamation.Play(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            Background.Quiet("Uyarı sesi çalınamadı", ex);
        }
    }

    /// <summary>The character's name, once read from memory (empty before).</summary>
    public string CharacterName => _world?.CharacterName ?? "";

    /// <summary>Free bag slots, when known.</summary>
    public int? FreeInventorySlots => World?.Progress?.FreeSlots();

    /// <summary>The potion last seen on each key: still counted after the game empties the slot.</summary>
    private readonly Dictionary<Keys, int> _potionSeen = [];
    private readonly HashSet<Keys> _potionKeyWarned = [];

    /// <summary>HP and MP potions in the bag (every stack of the potion on the key), when known.</summary>
    public (int? Hp, int? Mp) PotionsLeft()
    {
        if (World is not { } world)
            return (null, null);
        int? Left(Keys key, string kind) => Potion(world, key) is { } potion && world.Progress is { } progress
            ? Math.Max(potion.InBag, KindCount(progress, kind)) : null;
        return (Left(Profile.Keys.HpPotion, "HP"), Left(Profile.Keys.MpPotion, "MP"));
    }

    /// <summary>The potion on a number key (1–9, 0 = 10), remembering what was there.</summary>
    private PotionKey? Potion(WorldSnapshot world, Keys key)
    {
        int number = key switch
        {
            >= Keys.D1 and <= Keys.D9 => key - Keys.D0,
            Keys.D0 => 10,
            >= Keys.NumPad1 and <= Keys.NumPad9 => key - Keys.NumPad0,
            _ => 0,
        };
        if (number == 0 || world.Progress is not { } progress)
            return null;
        var p = Profile;
        string? kind = key == p.Keys.HpPotion ? "HP" : key == p.Keys.MpPotion ? "MP" : null;
        lock (_potionSeen)
        {
            // What was on the key: seen in this run, else kept with the character (a restart, a new PARDUS).
            int? known = _potionSeen.TryGetValue(key, out int seen) ? seen
                : kind != null && p.PotionVnums.TryGetValue(kind, out int kept) ? kept : null;
            var potion = progress.Potion(number, known);
            if (potion.OnKey && potion.Vnum is int vnum)
            {
                _potionSeen[key] = vnum;
                if (kind != null && p.PotionVnums.GetValueOrDefault(kind) != vnum)
                {
                    p.PotionVnums = new Dictionary<string, int>(p.PotionVnums) { [kind] = vnum }; // replaced, not changed: saved elsewhere
                    _brain.ProfileChanged = true;
                }
            }
            return potion;
        }
    }

    private int? PotionVnum(WorldSnapshot world, Keys key) => Potion(world, key)?.Vnum;

    private readonly Dictionary<Keys, DateTime> _potionKeyEmptySince = [];
    private readonly PotionPace _hpPace = new();

    /// <summary>The HP potions run out soon and the bot buys none: told while there is time (seen 2027-01-01: ~340 an hour).</summary>
    private void PotionPaceTick(WorldSnapshot world, BotProfile profile, TimeSpan now)
    {
        if (!BagRead(world) || _selling || PotionsLeft().Hp is not { } left)
            return;
        if (_hpPace.Update(now, left) is not { } lasts || profile.BuyPotions && CanPay(world, profile))
            return;
        string text = $"🧪 Can iksiri azalıyor: {left:N0} tane kaldı, bu hızla yaklaşık {Math.Max(1, lasts.TotalMinutes):0} dakika yeter. " +
                      (profile.BuyPotions ? "Almaya yang yetmiyor." : "\"Satıcıdan iksir al\" kapalı; açarsan bot kendisi alır.");
        _log(text);
        Notify(text);
    }

    /// <summary>The game moves a potion key on to the next stack by itself when one runs out. Only
    /// when the key stays empty for half a minute with potions still in the bag (put somewhere the
    /// game doesn't look, or a different potion) say so, once.</summary>
    private void CheckPotionKeys(WorldSnapshot world, BotProfile profile)
    {
        foreach (var (key, name) in new[] { (profile.Keys.HpPotion, "HP"), (profile.Keys.MpPotion, "MP") })
        {
            if (Potion(world, key) is not { } potion)
                continue;
            if (potion.OnKey || potion.InBag == 0)
            {
                _potionKeyWarned.Remove(key);
                _potionKeyEmptySince.Remove(key);
                continue;
            }
            if (!_potionKeyEmptySince.TryGetValue(key, out var since))
                _potionKeyEmptySince[key] = since = DateTime.UtcNow;
            if (DateTime.UtcNow - since < TimeSpan.FromSeconds(30) || !_potionKeyWarned.Add(key))
                continue;
            string label = key.ToString().TrimStart('D');
            _log($"⚠ {label} tuşu 30 sn'dir boş (çantada {potion.InBag} {name} iksiri var). Oyunda iksiri tekrar {label} tuşuna koy.");
            Notify($"⚠ {label} tuşundaki {name} iksiri boş (çantada {potion.InBag} var). Oyunda tekrar {label} tuşuna koy.");
            Alert();
        }
    }

    /// <summary>A click on this spot didn't select a mob a moment ago: don't try it again right away.</summary>
    private void MarkMiss(Point spot)
    {
        lock (_missGate)
            _missed.Add((spot, _clock.Elapsed));
    }

    private bool RecentlyMissed(Point spot, TimeSpan now)
    {
        lock (_missGate)
        {
            _missed.RemoveAll(m => now - m.Time > TimeSpan.FromSeconds(4));
            return _missed.Any(m => Math.Abs(m.Spot.X - spot.X) + Math.Abs(m.Spot.Y - spot.Y) < 40);
        }
    }
}
