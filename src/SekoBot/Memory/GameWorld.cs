using System.Text;

namespace SekoBot.Memory;

/// <summary>
/// Reads everything the bot needs from the game's memory: the character (position, HP/MP, dead),
/// the camera, the mobs around and the selected mob. The game is made with Unreal Engine 4.27:
/// the game instance ("m2data_C") is found through one fixed pointer in the game's exe, everything
/// else through the game's own field names in Unreal's type information ("gm", "loader", "HP",
/// "dead", …). When a game update moves the fixed pointer or the name table, they are searched for
/// automatically. Only ever reads; never writes.
/// </summary>
internal sealed partial class GameWorldReader : IDisposable
{
    private readonly LookCache _memory;
    private readonly long _moduleBase, _moduleSize;
    private readonly IDisposable? _owned;
    private readonly Dictionary<int, string> _names = [];
    private readonly Dictionary<(long Class, string Field), int> _offsets = [];
    private readonly Dictionary<long, string> _classNames = [];
    private readonly Dictionary<(int Vnum, long Text), string> _mobNames = [];
    private readonly Dictionary<int, bool> _metins = [];
    /// <summary>Our character (the pawn), to tell which mobs are after us.</summary>
    private long _pawn;
    private readonly byte[] _buffer = new byte[64];
    /// <summary>Actors that are not NPCs (trees, lights, …): their class isn't read again for a while.</summary>
    private readonly HashSet<long> _otherActors = [];
    private DateTime _otherActorsSince = DateTime.UtcNow;
    /// <summary>Players without a name (what closed stalls leave behind: hundreds on the market): looked at again once a second,
    /// not at every look (2026-12-25: three quarters of all memory reads there).</summary>
    private readonly HashSet<long> _nameless = [];
    private DateTime _namelessSince = DateTime.UtcNow;
    private bool _wasNameless;
    private byte[] _npc = [];
    private long _namePool = NamePoolOffset, _gameInstance = GameInstanceOffset;
    private bool _located;
    private DateTime _locateAfter = DateTime.MinValue;

    /// <param name="moduleSize">Size of the game's exe in memory (to search it after a game update; 0 = don't search).</param>
    internal GameWorldReader(IMemorySource memory, long moduleBase, long moduleSize = 0, IDisposable? owned = null)
    {
        _memory = new LookCache(memory);
        _moduleBase = moduleBase;
        _moduleSize = moduleSize;
        _owned = owned;
    }

    public string Status { get; private set; } = "Dünya bilgisi bekleniyor";

    /// <summary>For tests: start from other fixed places (as after a game update).</summary>
    internal void UseOffsets(long namePool, long gameInstance)
    {
        _namePool = namePool;
        _gameInstance = gameInstance;
        _located = false;
    }

    /// <summary>The fixed places weren't right (game update) and were found by searching.</summary>
    public bool Searched { get; private set; }

    /// <returns>A reader, or null (with the reason) when the game can't be read.</returns>
    public static GameWorldReader? Open(uint processId, out string error)
    {
        var memory = ProcessMemory.Open(processId, out error);
        return memory == null ? null : new GameWorldReader(memory, memory.ModuleBase, memory.ModuleSize, memory);
    }

    /// <summary>Reads everything once; null when the game isn't in the world (loading, character select).</summary>
    public WorldSnapshot? Read()
    {
        try
        {
            _memory.Begin();
            return ReadCore();
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            Status = "Dünya okunamadı: " + ex.Message;
            return null;
        }
        finally { _memory.End(); }
    }

    private string _server = "";
    private DateTime _serverReadAt, _channelReadAt;
    private int _channel;

    private WorldSnapshot? ReadCore()
    {
        if (!Locate())
            return null;
        long instance = Pointer(_moduleBase + _gameInstance);
        long instanceClass = Pointer(instance + ObjClass);
        if (ClassName(instanceClass) != "m2data_C")
        {
            _located = false;
            Status = "Oyun verisi bulunamadı (oyun yükleniyor olabilir)";
            return null;
        }
        long gm = Pointer(instance + Offset(instanceClass, "m2data_C", "gm"));
        long gmClass = Pointer(gm + ObjClass);
        if (!MemoryReads.IsPointer(gm) || ClassName(gmClass) != "gameManager")
        {
            Status = "Oyun dünyası bulunamadı (giriş ekranı ya da yükleme ekranı)";
            return null;
        }
        if (DateTime.UtcNow - _bonusNamesAt > TimeSpan.FromMinutes(1))
        {
            _bonusNamesAt = DateTime.UtcNow;
            ReadBonusNames(gm + Offset(gmClass, "gameManager", "efsunlar"));
        }
        if (!TryVec3(gm + Offset(gmClass, "gameManager", "playerPos"), out var player))
        {
            Status = "Karakter konumu okunamadı";
            return null;
        }
        string mapName = ReadFString(gm + Offset(gmClass, "gameManager", "mapname"), 64);
        // The game server ("Tuva", "Yakamoz"): read now and then (it changes only through the login screen).
        if (_server.Length == 0 || DateTime.UtcNow - _serverReadAt > TimeSpan.FromSeconds(30))
        {
            _serverReadAt = DateTime.UtcNow;
            _server = ReadFString(instance + Offset(instanceClass, "m2data_C", "serverName"), 32).Trim();
        }
        if (DateTime.UtcNow - _channelReadAt > TimeSpan.FromSeconds(5))
        {
            _channelReadAt = DateTime.UtcNow;
            _channel = Int32(instance + Offset(instanceClass, "m2data_C", "Channel")) is int ch and > 0 and < 100 ? ch : 0;
        }

        _pawn = Pointer(gm + Offset(gmClass, "gameManager", "Player"));
        long level = Pointer(gm + ObjOuter);
        if (!MemoryReads.IsPointer(level) || !TryActors(level, out long[] actors))
        {
            Status = "Haritadaki nesne listesi okunamadı";
            return null;
        }

        CameraView? camera = null;
        var mobs = new List<WorldMob>();
        var deadMobs = new List<DeadMob>();
        var players = new List<OtherPlayer>();
        var playerActors = new Dictionary<long, string>();
        var townNpcs = new List<TownNpc>();
        var drops = new List<GroundItem>();
        if (DateTime.UtcNow - _otherActorsSince > TimeSpan.FromSeconds(10))
        {
            // Memory of removed actors gets reused: look at everything again now and then.
            _otherActors.Clear();
            _otherActorsSince = DateTime.UtcNow;
        }
        if (DateTime.UtcNow - _namelessSince > TimeSpan.FromSeconds(1))
        {
            _nameless.Clear();
            _namelessSince = DateTime.UtcNow;
        }
        foreach (long actor in actors)
        {
            if (!MemoryReads.IsPointer(actor) || _otherActors.Contains(actor) || _nameless.Contains(actor))
                continue;
            long cls = Pointer(actor + ObjClass);
            if (!MemoryReads.IsPointer(cls))
                continue;
            string className = ClassName(cls);
            if (className == "NPC")
            {
                switch (ReadNpc(actor, cls))
                {
                    case WorldMob mob: mobs.Add(mob); break;
                    case DeadMob died: deadMobs.Add(died); break;
                    case OtherPlayer other: players.Add(other); playerActors[actor] = other.Name; break;
                    case TownNpc npc: townNpcs.Add(npc); break;
                    case null when _wasNameless: _nameless.Add(actor); break;
                }
            }
            else if (className == "PlayerCameraManager")
                camera ??= ReadCamera(actor + Offset(cls, className, "CameraCachePrivate") + CameraCachePov);
            else if (className == "droppedItem")
            {
                // Lying on the ground (a picked-up item is removed from the world).
                if (Pointer(actor + ActorRoot) is long itemRoot && TryVec3(itemRoot + ComponentWorldLocation, out var at))
                {
                    var (vnum, amount, takeable, owner, mine, locked, whose) = DropInfo(gm, gmClass, actor);
                    // Not in the game's own list of drops: picked up already, only its picture still lies there a while (or
                    // it is just falling). Taken for a wanted item, the bot stood over it pressing the key for seconds and
                    // took the junk round it (2026-12-20: "eşya #0 4,1 sn'de alındı", "yang … Z 7 kez; istenen 7 px").
                    if (vnum > 0 || !_dropListWorks)
                        drops.Add(new GroundItem(actor, at, vnum, amount, takeable, owner, mine, locked) { Order = _dropOrder.GetValueOrDefault(actor), Whose = whose });
                }
            }
            else
                _otherActors.Add(actor);
        }

        // Whose mob it is: only a player still here counts (what the game keeps of one gone means nothing).
        for (int i = 0; i < mobs.Count; i++)
            if (!mobs[i].AttacksMe && playerActors.TryGetValue(mobs[i].After, out string? hunter))
                mobs[i] = mobs[i] with { AfterPlayer = hunter };

        WorldMob? target = null;
        long selected = Pointer(instance + Offset(instanceClass, "m2data_C", "selectedActor"));
        if (MemoryReads.IsPointer(selected) && Pointer(selected + ObjClass) is long selectedClass && ClassName(selectedClass) == "NPC")
            target = ReadNpc(selected, selectedClass, selected: true) as WorldMob;

        long loader = Pointer(instance + Offset(instanceClass, "m2data_C", "loader"));
        var (stats, characterLevel) = ReadStats(loader);
        if (stats is { MaxHp: > 0 } own)
            for (int i = 0; i < mobs.Count; i++)
                if (mobs[i].DamageMax >= own.MaxHp * WorldMob.HeavyHit)
                    mobs[i] = mobs[i] with { HitsHard = true };
        // Another map may be another character come in (a change of accounts): the name read at once, and every second for a while.
        if (mapName != _nameMap)
            (_nameMap, _nameMapAt, _nameReadAt) = (mapName, DateTime.UtcNow, DateTime.MinValue);
        if (MemoryReads.IsPointer(loader) && DateTime.UtcNow - _nameReadAt > TimeSpan.FromSeconds(DateTime.UtcNow - _nameMapAt < TimeSpan.FromSeconds(30) ? 1 : 5))
        {
            _nameReadAt = DateTime.UtcNow;
            string name = ReadFString(loader + Offset(Pointer(loader + ObjClass), "loader", "charData.playerid"), 64);
            if (name.Length > 0)
                CharacterName = name;
        }
        var progress = ReadProgress(loader);
        // The mobs of this map: read when the map changes (and again a little later if still empty).
        // The game fills the list as it goes (seen 2027-01-01: read on arrival it had a third of the kinds): read again when it grew.
        if (mapName.Length > 0 && (mapName != _mobsMap || DateTime.UtcNow - _mobsTriedAt > TimeSpan.FromSeconds(30)
                && (MapMobs.Count == 0 || MobTableCount(loader) > _mobsCount * 1.2)))
        {
            _mobsMap = mapName;
            _mobsTriedAt = DateTime.UtcNow;
            _mobsCount = MobTableCount(loader);
            MapMobs = ReadMobTable(loader);
        }
        // The game's list of every item (names, types, prices): read once, then every item is known.
        if (!_itemTableRead && DateTime.UtcNow - _itemTableTriedAt > TimeSpan.FromMinutes(1))
        {
            _itemTableTriedAt = DateTime.UtcNow;
            _itemTableRead = ReadItemTable(instance) > 0;
        }
        // Counts from the inventory window: the list in charData keeps the amount an item had when
        // it arrived (seen: 200 while the stack on key 1 was down to 101); the window's slots are
        // kept up to date. Read once a second (192 slots).
        if (progress != null && DateTime.UtcNow - _bagReadAt >= TimeSpan.FromSeconds(1))
        {
            var window = ReadBagWindow(Pointer(instance + Offset(instanceClass, "m2data_C", "uiMain")));
            if (!window.SequenceEqual(_bag)) // the same list kept while nothing in it changed
                _bag = window;
            _bagReadAt = DateTime.UtcNow;
        }
        if (progress != null && _bag.Count > 0)
        {
            if (!ReferenceEquals(_joinedOf.Data, progress.Inventory) || !ReferenceEquals(_joinedOf.Window, _bag))
                (_joinedOf, _joined) = ((progress.Inventory, _bag), WithBonuses(progress.Inventory, _bag));
            progress = progress with { Inventory = _joined };
        }
        // Skills change only when one is learned or levelled: every few seconds is plenty.
        if (DateTime.UtcNow - _skillsReadAt >= TimeSpan.FromSeconds(3))
        {
            _skills = ReadSkills(loader);
            _skillsReadAt = DateTime.UtcNow;
        }
        bool dead = false, safe = false, stunned = false;
        double attackDistance = 0;
        int attackPower = MemoryReads.IsPointer(loader)
            ? Int32(loader + Offset(Pointer(loader + ObjClass), "loader", "charData.attack")) ?? 0
            : 0;
        long pawn = _pawn;
        if (MemoryReads.IsPointer(pawn))
        {
            long pawnClass = Pointer(pawn + ObjClass);
            attackDistance = Float(pawn + Offset(pawnClass, "playerMove", "attackDistance")) is double reach and > 0 and < 2000 ? reach : 0;
            dead = Byte(pawn + Offset(pawnClass, "playerMove", "dead")) is byte b && b != 0;
            safe = Byte(pawn + Offset(pawnClass, "playerMove", "isInSafe")) is byte s && s != 0;
            stunned = Byte(pawn + Offset(pawnClass, "playerMove", "stuned")) is byte st && st == 1;
        }

        Status = Searched ? $"Bellekten: {mobs.Count} mob (adresler yeniden bulundu)" : $"Bellekten: {mobs.Count} mob";
        // Windows don't open that often: look twice a second (it takes ~100 reads).
        if (DateTime.UtcNow - _windowsReadAt >= TimeSpan.FromMilliseconds(500))
        {
            long uiMain = Pointer(instance + Offset(instanceClass, "m2data_C", "uiMain"));
            _windows = ReadWindows(uiMain);
            _effects = ReadEffects(uiMain);
            _windowsReadAt = DateTime.UtcNow;
        }
        var windows = _windows;
        double? reviveIn = dead ? ReviveIn(Pointer(instance + Offset(instanceClass, "m2data_C", "uiMain"))) : null;
        var skillWaits = ReadSkillWaits(instance, instanceClass);
        return new WorldSnapshot(player, camera, mobs, players.Count, mapName, target, stats, dead, characterLevel, deadMobs, progress, players,
            drops, safe, windows, reviveIn, _skills, attackDistance, attackPower, stunned, skillWaits, townNpcs, _server, _channel, _effects) { Facing = ReadFacing(pawn), BotCheck = ReadBotCheck(instance, instanceClass) };
    }

    /// <summary>The way an actor faces: the yaw of its root's rotation (a quaternion just before the place).</summary>
    private double? ReadFacing(long actor)
    {
        long root = MemoryReads.IsPointer(actor) ? Pointer(actor + ActorRoot) : 0;
        if (!MemoryReads.IsPointer(root))
            return null;
        const int rotation = ComponentWorldLocation - 0x10;
        if (Float(root + rotation) is not double x || Float(root + rotation + 4) is not double y
            || Float(root + rotation + 8) is not double z || Float(root + rotation + 12) is not double w
            || Math.Abs(x * x + y * y + z * z + w * w - 1) > 0.05)
            return null;
        return Math.Atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z)) * 180 / Math.PI;
    }

    private IReadOnlyList<GameEffect>? _effects;

    /// <summary>The effects at the top left of the screen: UI_C.ustData (ustData_C).usts, a TMap&lt;int, ustDataObj_C&gt;
    /// (element 0x20: key +0, the widget +0x10). Null when it can't be read.</summary>
    private List<GameEffect>? ReadEffects(long ui)
    {
        if (!MemoryReads.IsPointer(ui))
            return null;
        long uiClass = Pointer(ui + ObjClass);
        if (ClassName(uiClass) != "UI_C")
            return null;
        long box = Pointer(ui + Offset(uiClass, "UI_C", "ustData"));
        long boxClass = Pointer(box + ObjClass);
        if (!MemoryReads.IsPointer(box) || ClassName(boxClass) != "ustData_C")
            return null;
        long map = box + Offset(boxClass, "ustData_C", "usts");
        long data = Pointer(map);
        int count = Int32(map + 8) ?? 0;
        var effects = new List<GameEffect>();
        if (!MemoryReads.IsPointer(data) || count is <= 0 or > 64)
            return effects;
        for (int i = 0; i < count; i++)
        {
            long widget = Pointer(data + i * 0x20L + 0x10);
            long cls = Pointer(widget + ObjClass);
            if (!MemoryReads.IsPointer(widget) || ClassName(cls) != "ustDataObj_C"
                || Byte(widget + Offset(cls, "ustDataObj_C", "Remove")) is not 0)
                continue;
            int id = Int32(widget + Offset(cls, "ustDataObj_C", "ID")) ?? -1;
            string text = ReadFString(widget + Offset(cls, "ustDataObj_C", "Text"), 60);
            long ticks = Pointer(widget + Offset(cls, "ustDataObj_C", "EndTime"));
            // FDateTime: .NET ticks in the game's (local) time; none shown = year 1.
            TimeSpan? left = ticks > new DateTime(2000, 1, 1).Ticks && ticks < DateTime.MaxValue.Ticks ? new DateTime(ticks) - DateTime.Now : null;
            effects.Add(new GameEffect(id, text, left));
        }
        return effects;
    }

    private (CharacterStats? Stats, int Level) ReadStats(long loader)
    {
        if (!MemoryReads.IsPointer(loader))
            return (null, 0);
        long cls = Pointer(loader + ObjClass);
        int Int(string field) => Int32(loader + Offset(cls, "loader", field)) ?? -1;
        int hp = Int("charData.HP"), mp = Int("charData.SP"), maxHp = Int("charData.fullHP"), maxMp = Int("charData.fullSp");
        int level = Math.Max(0, Int("charData.Level"));
        if (maxHp is <= 0 or > 10_000_000 || maxMp is <= 0 or > 10_000_000 || hp < 0 || mp < 0 || hp > maxHp || mp > maxMp)
            return (null, level);
        return (new CharacterStats(hp, mp, maxHp, maxMp), level);
    }

    private readonly Dictionary<long, List<(string Name, int Offset)>> _widgetFields = [];
    private readonly Dictionary<long, bool> _isWidget = [];
    private List<string>? _windows;
    private List<SkillInfo> _skills = [];
    private DateTime _skillsReadAt = DateTime.MinValue;
    private DateTime _windowsReadAt = DateTime.MinValue;

    /// <summary>The message window's name in the open windows: someone may be typing in it.</summary>
    public const string MessageWindow = "dmBox";

    /// <summary>
    /// The game's own windows (the "_C" widgets held by the main UI, e.g. "EscMenu", "inventory",
    /// "settings") that are showing. Unreal's ESlateVisibility: 1 Collapsed and 2 Hidden are not showing.
    /// </summary>
    internal List<string>? ReadWindowsNow()
    {
        if (!_located) return null;
        long instance = Pointer(_moduleBase + _gameInstance);
        long cls = Pointer(instance + ObjClass);
        if (ClassName(cls) != "m2data_C") return null;
        long ui = Pointer(instance + Offset(cls, "m2data_C", "uiMain"));
        return MemoryReads.IsPointer(ui) ? ReadWindows(ui) : null;
    }

    private List<string>? ReadWindows(long ui)
    {
        var open = new List<string>();
        if (!MemoryReads.IsPointer(ui)) return null;
        long uiClass = Pointer(ui + ObjClass);
        if (ClassName(uiClass) != "UI_C") return null;
        if (!_widgetFields.TryGetValue(uiClass, out var fields))
            _widgetFields[uiClass] = fields = ObjectFields(uiClass);
        foreach (var (name, offset) in fields)
        {
            long widget = Pointer(ui + offset);
            if (!MemoryReads.IsPointer(widget))
                continue;
            long cls = Pointer(widget + ObjClass);
            if (!ClassName(cls).EndsWith("_C", StringComparison.Ordinal) || !IsWidget(cls))
                continue;
            // The message window's frame is always "visible" (seen: Visibility 4 while closed); whether it
            // is open is its IsOpen flag, read below.
            if (name == "bigMap" && ClassName(cls) == "bigMap_C")
                open.Add(name);
            // Taken off the screen, yet still "visible" (seen 2026-12-18: an NPC's craft window, npcCraft, and the store
            // advert, storeIlanWindow, left "visible" with no panel after closing; the bot pressed Esc for them and
            // stopped, "Açık pencere kapanmadı"). The real windows sit in the UI's canvas (their slot set).
            else if (!MemoryReads.IsPointer(Pointer(widget + Offset(cls, "Widget", "slot"))))
                continue;
            else if (name != MessageWindow && Byte(widget + Offset(cls, "Widget", "Visibility")) is byte visibility and not (1 or 2))
                open.Add(name);
        }
        // The message (DM) window: its own IsOpen flag (it isn't hidden like the others).
        long dmBox = Pointer(ui + Offset(uiClass, "UI_C", "dmBox"));
        long dmClass = Pointer(dmBox + ObjClass);
        if (MemoryReads.IsPointer(dmBox) && ClassName(dmClass) == "dmBox_C" &&
            Byte(dmBox + Offset(dmClass, "dmBox_C", "IsOpen")) is byte dmOpen && dmOpen != 0)
            open.Add(MessageWindow);
        // Windows put on the screen later (seen in the game: the advert after a level-up is a
        // "popup_C" in UI_C.canvasAdds); named by their class.
        long adds = ui + Offset(uiClass, "UI_C", "canvasAdds");
        long data = Pointer(adds);
        int count = Int32(adds + 8) ?? 0;
        if (MemoryReads.IsPointer(data) && count is > 0 and <= 64)
            for (int i = 0; i < count; i++)
            {
                long widget = Pointer(data + i * 8L);
                long cls = Pointer(widget + ObjClass);
                if (!MemoryReads.IsPointer(widget) || !IsWidget(cls))
                    continue;
                // The M map is put here each time it opens and stays here, "visible", after it is closed (seen:
                // three of them listed with the map shut): whether it shows is UI_C.bigMap (empty when closed).
                // Same for the channel window (seen: chChange_C left here "visible" after closing; open while m2data.chChange is set).
                if (ClassName(cls) is "bigMap_C" or "chChange_C")
                    continue;
                // Closed and taken off the screen, yet kept here "visible" (seen 2026-11-28: the Özüt advert "popup_C",
                // closed by the user, left in the list; the bot pressed Esc for it in a loop, opening the game's menu):
                // on the screen only while it sits in a panel (its Slot set).
                if (!MemoryReads.IsPointer(Pointer(widget + Offset(cls, "Widget", "slot"))))
                    continue;
                if (Byte(widget + Offset(cls, "Widget", "Visibility")) is byte visibility and not (1 or 2))
                    open.Add(ClassName(cls));
            }
        return open;
    }

    /// <summary>The kinds of mobs on the current map (read when the map changes).</summary>
    public IReadOnlyList<MobInfo> MapMobs { get; private set; } = [];
    private string _mobsMap = "";
    private DateTime _mobsTriedAt = DateTime.MinValue;

    private const int MobStride = 0x188;   // the game's "mob" struct (vnum … Height at 0x180)

    private int MobTableCount(long loader) =>
        MemoryReads.IsPointer(loader) ? Int32(loader + Offset(Pointer(loader + ObjClass), "loader", "tempData1") + 8) ?? 0 : 0;

    private int _mobsCount;

    /// <summary>
    /// The mobs placed on the map (loader.tempData1: one entry per placed mob, ~41 000 here, 77 kinds),
    /// grouped by kind. Each entry is checked (a number and a name), so a wrong place reads nothing.
    /// </summary>
    private List<MobInfo> ReadMobTable(long loader)
    {
        var mobs = new Dictionary<int, MobInfo>();
        long list = loader + Offset(Pointer(loader + ObjClass), "loader", "tempData1");
        long data = Pointer(list);
        int count = Int32(list + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count is <= 0 or > 500_000)
            return [];
        var chunk = new byte[512 * MobStride];
        for (int first = 0; first < count; first += 512)
        {
            int n = Math.Min(512, count - first);
            if (!_memory.Read(data + (long)first * MobStride, chunk, n * MobStride))
                continue;
            for (int i = 0; i < n; i++)
            {
                int at = i * MobStride;
                int vnum = BitConverter.ToInt32(chunk, at);
                if (vnum <= 0)
                    continue;
                if (mobs.TryGetValue(vnum, out var known))
                {
                    mobs[vnum] = known with { Spawns = known.Spawns + 1 };
                    continue;
                }
                if (ReadMobKind(data + (long)(first + i) * MobStride, chunk, at) is { } kind)
                    mobs[vnum] = kind;
            }
        }
        return [.. mobs.Values.OrderBy(m => m.Level).ThenBy(m => m.Name)];
    }

    private bool _itemTableRead;
    private DateTime _itemTableTriedAt = DateTime.MinValue;

    /// <summary>Where the game keeps its item list in m2data (a map of item number → iitem; found in
    /// the game: 10 387 items at +0x500, its name isn't in the class' field list).</summary>
    internal const int ItemTableOffset = 0x500;
    private const int ItemTableStride = 0x160;   // key (8) + iitem (0x150) + hash (8)

    /// <summary>
    /// Reads the game's item list into <see cref="ItemBook"/>: for every item its name, type,
    /// sub-type and price (seen: 39006 "Cesaret Pelerini", ITEM_USE / USE_SPECIAL). Each element is
    /// checked (its key is the item's own number), so a wrong place reads nothing.
    /// </summary>
    /// <returns>How many items were read.</returns>
    private int ReadItemTable(long instance)
    {
        long map = instance + ItemTableOffset;
        long data = Pointer(map);
        int count = Int32(map + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count is < 100 or > 200_000)
            return 0;
        var chunk = new byte[256 * ItemTableStride];
        int read = 0;
        for (int first = 0; first < count; first += 256)
        {
            int n = Math.Min(256, count - first);
            if (!_memory.Read(data + (long)first * ItemTableStride, chunk, n * ItemTableStride))
                continue;
            for (int i = 0; i < n; i++)
            {
                int at = i * ItemTableStride;
                int key = BitConverter.ToInt32(chunk, at), id = BitConverter.ToInt32(chunk, at + 8);
                if (key <= 1 || key != id)
                    continue;
                long item = data + (long)(first + i) * ItemTableStride + 8;
                string name = ReadFString(item + 0x8, 96);
                if (name.Length == 0)
                    continue;
                ItemBook.Learn(new ItemInfo(key, name, ReadFString(item + 0x18, 40), ReadFString(item + 0x28, 40),
                    BitConverter.ToInt32(chunk, at + 8 + 0x80),
                    // The limit's kind ("LEVEL") and value, and who can't wear it (seen 2026-12-17: Kaplan Plaka Zırh 18, Dolunay Kılıcı 30).
                    ReadFString(item + 0x98, 16) == "LEVEL" && BitConverter.ToInt32(chunk, at + 8 + 0xA8) is > 0 and <= 300 and var level ? level : 0,
                    ReadFString(item + 0x40, 256)));
                read++;
            }
        }
        // A handful only means this isn't the list (moved by a game update): try again later.
        return read >= 100 ? read : 0;
    }

    private List<InventoryItem> _bag = [];

    /// <summary>
    /// The bag as the inventory window shows it (its counts are up to date), each item with its bonuses
    /// from charData (the window's slots hold none): the same slot and item. Seen: the window's list
    /// alone left every bag item without bonuses, and an EXP +6 necklace asked for was thrown away.
    /// </summary>
    internal static List<InventoryItem> WithBonuses(IReadOnlyList<InventoryItem> data, IReadOnlyList<InventoryItem> window)
    {
        var bonuses = new Dictionary<(int, int), ItemBonus[]>();
        foreach (var item in data)
            if (item.Bonuses is { Length: > 0 } b)
                bonuses.TryAdd((item.Slot, item.Vnum), b);
        return [.. data.Where(i => i.Slot < CharacterProgress.FirstBagSlot),
                .. window.Select(i => i.Bonuses == null && bonuses.TryGetValue((i.Slot, i.Vnum), out var b) ? i with { Bonuses = b } : i)];
    }
    private DateTime _bagReadAt = DateTime.MinValue;
    /// <summary>The bag put together last, and what it was made of: the same list is given on until one of them changes.</summary>
    private (object? Data, object? Window) _joinedOf;
    private List<InventoryItem> _joined = [];
    private readonly byte[] _slotBytes = new byte[0x10];

    /// <summary>
    /// The items in the inventory window's four pages (UI_C.inventory → invitems1–4, each a
    /// WrapBox of slot_C widgets: slotid, then slotItem with the item number and the amount).
    /// Empty when the window can't be read.
    /// </summary>
    private List<InventoryItem> ReadBagWindow(long ui)
    {
        var items = new List<InventoryItem>();
        if (!MemoryReads.IsPointer(ui))
            return items;
        long inventory = Pointer(ui + Offset(Pointer(ui + ObjClass), "UI_C", "inventory"));
        if (!MemoryReads.IsPointer(inventory))
            return items;
        long inventoryClass = Pointer(inventory + ObjClass);
        if (ClassName(inventoryClass) != "inventory_C")
            return items;
        foreach (string page in new[] { "invitems1", "invitems2", "invitems3", "invitems4" })
        {
            long box = Pointer(inventory + Offset(inventoryClass, "inventory_C", page));
            if (!MemoryReads.IsPointer(box))
                continue;
            long slots = box + Offset(Pointer(box + ObjClass), "PanelWidget", "Slots");
            long data = Pointer(slots);
            int count = Int32(slots + 8) ?? 0;
            if (!MemoryReads.IsPointer(data) || count is <= 0 or > 256)
                continue;
            var pointers = new byte[count * 8];
            if (!_memory.Read(data, pointers, pointers.Length))
                continue;
            for (int i = 0; i < count; i++)
            {
                long panelSlot = BitConverter.ToInt64(pointers, i * 8);
                if (!MemoryReads.IsPointer(panelSlot))
                    continue;
                long widget = Pointer(panelSlot + Offset(Pointer(panelSlot + ObjClass), "PanelSlot", "Content"));
                long cls = Pointer(widget + ObjClass);
                if (!MemoryReads.IsPointer(widget) || ClassName(cls) != "slot_C")
                    continue;
                int idAt = Offset(cls, "slot_C", "slotid"), itemAt = Offset(cls, "slot_C", "slotItem");
                if (itemAt - idAt is < 4 or > 8 || !_memory.Read(widget + idAt, _slotBytes, _slotBytes.Length))
                    continue;
                int slot = BitConverter.ToInt32(_slotBytes, 0);
                int vnum = BitConverter.ToInt32(_slotBytes, itemAt - idAt);
                int amount = BitConverter.ToInt32(_slotBytes, itemAt - idAt + 4);
                if (slot >= CharacterProgress.FirstBagSlot && vnum > 0 && amount > 0)
                {
                    items.Add(new InventoryItem(slot, vnum, amount));
                    if (!ItemBook.Knows(vnum))
                        ItemBook.Learn(new ItemInfo(vnum,
                            ReadFString(widget + Offset(cls, "slot_C", "itemref.Name"), 64),
                            ReadFString(widget + Offset(cls, "slot_C", "itemref.Type"), 32),
                            ReadFString(widget + Offset(cls, "slot_C", "itemref.subType"), 32),
                            Int32(widget + Offset(cls, "slot_C", "itemref.gold")) ?? 0));
                }
            }
        }
        return items;
    }

    /// <summary>The object fields of a class (own and inherited, up to the engine's widget classes).</summary>
    private List<(string Name, int Offset)> ObjectFields(long cls)
    {
        var fields = new List<(string, int)>();
        for (int depth = 0; depth < 4 && MemoryReads.IsPointer(cls); depth++, cls = Pointer(cls + StructSuper))
        {
            if (ClassName(cls) is "UserWidget" or "Widget" or "Object")
                break;
            long property = Pointer(cls + StructProperties);
            for (int i = 0; i < 2000 && MemoryReads.IsPointer(property); i++, property = Pointer(property + FieldNext))
                if (Int32(Pointer(property + FieldClass)) is int type && Name(type) == "ObjectProperty" &&
                    Int32(property + FieldName) is int name && Int32(property + PropertyOffset) is int offset and >= 0)
                    fields.Add((Name(name), offset));
        }
        return fields;
    }

    private readonly Dictionary<long, (int Vnum, int Count, bool? Takeable, string Owner, bool Mine, bool Locked, DropOwnership Whose)> _dropInfo = [];
    /// <summary>The owner read last for each drop (its object and number): a name caught half written isn't "nobody's".</summary>
    private readonly Dictionary<(long Actor, long Item), string> _dropOwners = [];
    /// <summary>Our own name as it was found written over an item of ours: then the names can be told apart.</summary>
    private string _ownDropName = "";
    /// <summary>The game showed the "ours" byte lies (it refused such an item with another's name): names decide from now on.</summary>
    internal void TrustOwnerNames()
    {
        if (CharacterName.Length > 0)
            _ownDropName = CharacterName;
    }

    /// <summary>
    /// Whether an item is ours. The game's "ours" byte alone isn't enough (2026-12-20: every item the game refused with
    /// "toplayamazsın" had it set): the owner's name decides once ours was seen written the way we read it.
    /// </summary>
    internal static bool IsOurs(bool marked, string? owner, string me, bool ownNameSeen) =>
        owner is { Length: > 0 } && owner != "null" && me.Length > 0 && (ownNameSeen || owner == me) ? owner == me : marked;
    private readonly Dictionary<long, int> _dropOrder = [];
    private long _dropInfoGm;
    /// <summary>An item was found in the game's list of drops: the list is read right, what isn't in it isn't there.</summary>
    private bool _dropListWorks;
    private DateTime _dropInfoAt = DateTime.MinValue;

    /// <summary>
    /// What a ground item is. The game keeps its drops in gameManager.drops (TMap id → dropItem:
    /// the item actor at +0, then id, item number at +0xC and count at +0x10 — seen in the game:
    /// yang is item 1 with the amount as count). Read once per tick at most. After them (seen in the
    /// game, not in the reflection): the owner's name (FString at +0x20: the killer's name, "null"
    /// once the item is free for everyone) and at +0x30 a byte that is 1 when it is ours.
    /// </summary>
    private (int Vnum, int Count, bool? Takeable, string Owner, bool Mine, bool Locked, DropOwnership Whose) DropInfo(long gm, long gmClass, long actor)
    {
        if (gm != _dropInfoGm || DateTime.UtcNow - _dropInfoAt > TimeSpan.FromMilliseconds(200))
        {
            _dropInfo.Clear();
            _dropOrder.Clear();
            _dropInfoGm = gm;
            _dropInfoAt = DateTime.UtcNow;
            long map = gm + Offset(gmClass, "gameManager", "drops");
            long data = Pointer(map);
            int count = Int32(map + 8) ?? 0;
            const int stride = 8 + 0x38 + 8;
            if (MemoryReads.IsPointer(data) && count is > 0 and <= 5000)
            {
                int maxBits = Int32(map + 0x2C) ?? 0;
                var bits = new byte[(Math.Max(count, 128) + 7) / 8];
                long bitsAt = maxBits > 128 ? Pointer(map + 0x20) : map + 0x10;
                var elements = new byte[count * stride];
                if (MemoryReads.IsPointer(bitsAt) && _memory.Read(bitsAt, bits, (count + 7) / 8) && _memory.Read(data, elements, elements.Length))
                    for (int i = 0; i < count; i++)
                        if ((bits[i / 8] & (1 << (i % 8))) != 0)
                        {
                            int at = i * stride + 8;
                            bool mine = elements[at + DropMine] != 0;
                            // The owner's name stays while the item is still someone's, ours too (the "ours" byte
                            // stays after the game frees it).
                            string? name = DropOwner(data + at + DropOwnerName);
                            var key = (BitConverter.ToInt64(elements, at), BitConverter.ToInt64(elements, at + 8));
                            if (name != null)
                            {
                                if (_dropOwners.Count > 5000)
                                    _dropOwners.Clear();
                                _dropOwners[key] = name;
                            }
                            else
                                name = _dropOwners.GetValueOrDefault(key);
                            bool locked = name is { Length: > 0 } && name != "null";
                            if (locked && name == CharacterName)
                                _ownDropName = CharacterName;
                            mine = IsOurs(mine, name, CharacterName, _ownDropName == CharacterName);
                            string? owner = mine ? "" : name;
                            // Only what is surely ours or free is gone for (the user 2026-12-20: "bizim ya da serbest değilse
                            // neden almaya çalışıyor"): an owner that can't be read counts as someone's.
                            bool takeable = mine || owner is "" or "null";
                            var whose = mine ? locked ? DropOwnership.Ours : DropOwnership.OursFree
                                : owner switch { null => DropOwnership.NotRead, "" => DropOwnership.NoOwner, "null" => DropOwnership.Free, _ => DropOwnership.Others };
                            _dropOrder[BitConverter.ToInt64(elements, at)] = i;
                            _dropInfo[BitConverter.ToInt64(elements, at)] =
                                (BitConverter.ToInt32(elements, at + 0xC), BitConverter.ToInt32(elements, at + 0x10), takeable,
                                 locked && name != CharacterName ? name! : "", mine, locked, whose);
                        }
            }
        }
        if (!_dropInfo.TryGetValue(actor, out var info))
            return (0, 0, null, "", false, false, DropOwnership.NotRead);
        _dropListWorks |= info.Vnum > 0;
        return info;
    }

    private const int DropOwnerName = 0x20, DropMine = 0x30;

    /// <summary>The owner's name of a ground item; null when it can't be read (then nothing is assumed).</summary>
    private string? DropOwner(long address)
    {
        long text = Pointer(address);
        int length = Int32(address + 8) ?? -1;
        if (length == 0 && text == 0)
            return "";
        if (!MemoryReads.IsPointer(text) || length is <= 0 or > 40)
            return null;
        var bytes = new byte[length * 2];
        if (!_memory.Read(text, bytes, bytes.Length))
            return null;
        string name = System.Text.Encoding.Unicode.GetString(bytes, 0, (length - 1) * 2);
        return name.All(c => c >= ' ' && c < 0x2000) ? name : null;
    }

    private CharacterProgress? ReadProgress(long loader)
    {
        if (!MemoryReads.IsPointer(loader))
            return null;
        long cls = Pointer(loader + ObjClass);
        long Long(string field) => _memory.TryReadInt64(loader + Offset(cls, "loader", field), out long v) ? v : -1;
        long exp = Long("charData.Exp"), need = Long("charData.needexp");
        if (exp < 0 || need <= 0)
            return null;
        long.TryParse(ReadFString(loader + Offset(cls, "loader", "charData.yang"), 32), out long yang);
        var inventory = ReadInventory(loader + Offset(cls, "loader", "charData.invitems"));
        var quick = new List<int>();
        long slots = Pointer(loader + Offset(cls, "loader", "qSlots"));
        int count = Int32(loader + Offset(cls, "loader", "qSlots") + 8) ?? 0;
        if (MemoryReads.IsPointer(slots) && count is > 0 and <= 32)
        {
            var bytes = new byte[count * 4];
            if (_memory.Read(slots, bytes, bytes.Length))
                for (int i = 0; i < count; i++)
                    quick.Add(BitConverter.ToInt32(bytes, i * 4));
        }
        int end = Int32(loader + Offset(cls, "loader", "charData.invCount")) ?? 0;
        return new CharacterProgress(exp, need, yang, inventory, quick, end is > 0 and < 1000 ? end : 0);
    }

    // m2data.quickSlots element: the slot number (int, padded to 8), then the slot widget.
    private const int QuickSlotStride = 0x10, QuickSlotWidget = 0x8;

    /// <summary>
    /// Where each quick slot (key 1, 2, …) is drawn on the screen (client pixels; null: not drawn), from the quick slot
    /// bar itself (m2data.quickSlots → slot_C) — to drag a potion onto it. Null when not readable.
    /// </summary>
    internal List<Rectangle?>? ReadQuickSlotRects()
    {
        try
        {
            if (!_located) return null;
            long instance = Pointer(_moduleBase + _gameInstance);
            long cls = Pointer(instance + ObjClass);
            if (ClassName(cls) != "m2data_C") return null;
            long array = instance + Offset(cls, "m2data_C", "quickSlots");
            long data = Pointer(array);
            int count = Int32(array + 8) ?? 0;
            if (!MemoryReads.IsPointer(data) || count is <= 0 or > 32)
                return null;
            var rects = new List<Rectangle?>(count);
            for (int i = 0; i < count; i++)
            {
                long widget = Pointer(data + (long)i * QuickSlotStride + QuickSlotWidget);
                rects.Add(Showing(widget) && DrawnAt(widget) is { Width: > 4, Height: > 4 } r ? r : null);
            }
            return rects;
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException or InvalidOperationException) { }
        return null;
    }

    /// <summary>
    /// How long each quick slot's skill still has to wait (seconds; 0 = ready, null = unknown),
    /// from the quick slot bar itself (m2data.quickSlots → slot_C: skillUsed while it cools down,
    /// Time = seconds left). The game's own clock: no guessing, and it shows whether a press took.
    /// </summary>
    private List<double?>? ReadSkillWaits(long instance, long instanceClass)
    {
        long array = instance + Offset(instanceClass, "m2data_C", "quickSlots");
        long data = Pointer(array);
        int count = Int32(array + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count is <= 0 or > 32)
            return null;
        var slots = new byte[count * QuickSlotStride];
        if (!_memory.Read(data, slots, slots.Length))
            return null;
        var waits = new List<double?>(count);
        for (int i = 0; i < count; i++)
        {
            long widget = BitConverter.ToInt64(slots, i * QuickSlotStride + QuickSlotWidget);
            if (!MemoryReads.IsPointer(widget))
            {
                waits.Add(null);
                continue;
            }
            long cls = Pointer(widget + ObjClass);
            bool? used = Byte(widget + Offset(cls, "slot_C", "skillUsed")) is byte b ? b != 0 : null;
            double? left = Float(widget + Offset(cls, "slot_C", "Time"));
            waits.Add(used switch
            {
                null => null,
                false => 0,
                true => left is double t and >= 0 and < 3600 ? Math.Max(t, 0.05) : null,
            });
        }
        return waits;
    }

    // TMap<int, skill> element: key (int, padded to 8), the skill struct (0xA8), the hash links (8).
    private const int SkillStride = 0xB8, SkillValue = 0x8;

    /// <summary>The character's skills (loader.playerSkills): names per grade, type, level, mana,
    /// cooldown ("sure"), duration and the description that says what it does.</summary>
    private List<SkillInfo> ReadSkills(long loader)
    {
        var skills = new List<SkillInfo>();
        if (!MemoryReads.IsPointer(loader))
            return skills;
        long map = loader + Offset(Pointer(loader + ObjClass), "loader", "playerSkills");
        long data = Pointer(map);
        int count = Int32(map + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count <= 0 || count > 200)
            return skills;
        int maxBits = Int32(map + 0x2C) ?? 0;
        var bits = new byte[(Math.Max(count, 128) + 7) / 8];
        long bitsAt = maxBits > 128 ? Pointer(map + 0x20) : map + 0x10;
        if (!MemoryReads.IsPointer(bitsAt) || !_memory.Read(bitsAt, bits, (count + 7) / 8))
            return skills;
        var elements = new byte[count * SkillStride];
        if (!_memory.Read(data, elements, elements.Length))
            return skills;
        for (int i = 0; i < count; i++)
        {
            if ((bits[i / 8] & (1 << (i % 8))) == 0)
                continue;
            int at = i * SkillStride + SkillValue;
            long value = data + at;
            int id = BitConverter.ToInt32(elements, at);
            int level = BitConverter.ToInt32(elements, at + 0x68);
            if (id <= 0 || level <= 0)
                continue; // not learned
            // Names per grade: normal (1–19), master (20–29), grand master (30+).
            var names = new List<string>();
            long namesAt = BitConverter.ToInt64(elements, at + 0x8);
            int nameCount = BitConverter.ToInt32(elements, at + 0x10);
            for (int n = 0; n < Math.Min(nameCount, 4) && MemoryReads.IsPointer(namesAt); n++)
                names.Add(ReadFString(namesAt + n * 0x10, 64));
            string name = names.Count == 0 ? $"Beceri {id}" : names[Math.Min(names.Count - 1, level >= 30 ? 2 : level >= 20 ? 1 : 0)];
            string type = ReadFString(value + 0x58, 32);
            string properties = ReadFString(value + 0x28, 400);
            string description = ReadFString(value + 0x18, 400);
            string formula = ReadFString(value + 0x48, 200);
            int duration = BitConverter.ToInt32(elements, at + 0x78);
            var (kind, traits) = SkillInfo.Describe(type, description, properties, formula);
            skills.Add(new SkillInfo(id, name, level, kind, BitConverter.ToInt32(elements, at + 0x70),
                BitConverter.ToInt32(elements, at + 0x74), duration, BitConverter.ToInt32(elements, at + 0x6C), traits));
        }
        return skills;
    }

    /// <summary>The inventory map (TMap: a sparse array of slot → item, with a bit per used element).</summary>
    private DateTime _bonusNamesAt = DateTime.MinValue;

    /// <summary>gameManager.efsunlar: the names of the bonus kinds (an array of strings, index = kind).</summary>
    private void ReadBonusNames(long array)
    {
        long data = Pointer(array);
        int count = Int32(array + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count is < 2 or > 500)
            return;
        var names = new string[count];
        for (int i = 0; i < count; i++)
            names[i] = ReadFString(data + i * 16L, 64);
        ItemBonuses.Learn(names);
    }

    /// <summary>The bonuses of an item (invItem: kind / value pairs at +4…+0x28 and the sixth at +0x7C).</summary>
    private static ItemBonus[]? Bonuses(byte[] elements, int value)
    {
        List<ItemBonus>? found = null;
        foreach (int at in (ReadOnlySpan<int>)[4, 0xC, 0x14, 0x1C, 0x24, 0x7C])
        {
            int type = BitConverter.ToInt32(elements, value + at), amount = BitConverter.ToInt32(elements, value + at + 4);
            if (type is > 0 and < 500)
                (found ??= []).Add(new ItemBonus(type, amount));
        }
        return found?.ToArray();
    }

    private byte[] _bagBytes = [], _bagBytesWere = [], _bagBitsWere = [];
    private List<InventoryItem> _bagItems = [];

    private List<InventoryItem> ReadInventory(long map)
    {
        var items = new List<InventoryItem>();
        long data = Pointer(map);
        int count = Int32(map + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count <= 0 || count > 2000)
            return items;
        // Allocation bits: 128 inline bits, or a separate block when there are more.
        int maxBits = Int32(map + 0x2C) ?? 0;
        var bits = new byte[(Math.Max(count, 128) + 7) / 8];
        long bitsAt = maxBits > 128 ? Pointer(map + 0x20) : map + 0x10;
        if (!MemoryReads.IsPointer(bitsAt) || !_memory.Read(bitsAt, bits, (count + 7) / 8))
            return items;
        int size = count * InventoryStride;
        if (_bagBytes.Length != size)
            _bagBytes = new byte[size];
        var elements = _bagBytes;
        if (!_memory.Read(data, elements, size))
            return items;
        // Nothing changed since the last look (nearly always): the list made then.
        if (elements.AsSpan().SequenceEqual(_bagBytesWere) && bits.AsSpan().SequenceEqual(_bagBitsWere))
            return _bagItems;
        for (int i = 0; i < count; i++)
        {
            if ((bits[i / 8] & (1 << (i % 8))) == 0)
                continue;
            int at = i * InventoryStride;
            int slot = BitConverter.ToInt32(elements, at);
            int vnum = BitConverter.ToInt32(elements, at + InventoryValue + ItemVnum);
            int amount = BitConverter.ToInt32(elements, at + InventoryValue + ItemCount);
            if (vnum > 0 && amount > 0 && slot >= 0)
                items.Add(new InventoryItem(slot, vnum, amount, Bonuses(elements, at + InventoryValue)));
        }
        (_bagBytes, _bagBytesWere, _bagBitsWere, _bagItems) = (_bagBytesWere, elements, bits, items);
        return items;
    }

    /// <returns>A <see cref="WorldMob"/>, a <see cref="DeadMob"/>, an <see cref="OtherPlayer"/>, a <see cref="TownNpc"/>, or null for anything else.</returns>
    /// <param name="selected">The selected mob: also when it just died (HP 0), so the bot sees it die.</param>
    /// <summary>How much of an NPC holds all its fields, by class (worked out once, not for each mob at each look).</summary>
    private readonly Dictionary<long, int> _npcSpans = [];

    private readonly Dictionary<int, bool> _bosses = [];

    private object? ReadNpc(long actor, long cls, bool selected = false)
    {
        // All fields in one read (much faster than one read per field).
        if (!_npcSpans.TryGetValue(cls, out int span))
        {
            foreach (var f in Fields)
                if (f.Class == "NPC")
                    span = Math.Max(span, Offset(cls, "NPC", f.Field));
            _npcSpans[cls] = span = Math.Max(span + 0x10, ActorRoot + 8);
        }
        _wasNameless = false;
        if (_npc.Length != span)
            _npc = new byte[span];
        if (!_memory.Read(actor, _npc, span))
            return null;
        var data = _npc;
        bool Flag(string field) => data[Offset(cls, "NPC", field)] != 0;
        int Int(string field) => BitConverter.ToInt32(data, Offset(cls, "NPC", field));

        if (Flag("isplayer"))
        {
            long playerRoot = BitConverter.ToInt64(data, ActorRoot);
            TryVec3(playerRoot + ComponentWorldLocation, out var at);
            string playerName = ReadFString(actor + Offset(cls, "NPC", "playername"), 64);
            // A player gone (left, or a stall closed) stays behind empty: not a player (2026-12-18 in the market: "389
            // oyuncu", every one of them nameless and dead).
            if (playerName.Length == 0)
            {
                _wasNameless = true;
                return null;
            }
            long target = BitConverter.ToInt64(data, Offset(cls, "NPC", "targetActorMe"));
            long anim = BitConverter.ToInt64(data, Offset(cls, "NPC", "anim"));
            string animClass = MemoryReads.IsPointer(anim) ? ClassName(Pointer(anim + ObjClass)) : "";
            return new OtherPlayer(playerName, Flag("isGM"), at,
                Int("playerLevel"), Int("playerEmpire"), Int("pvpMode"), _pawn != 0 && target == _pawn,
                ReadFString(actor + Offset(cls, "NPC", "playerGuildName"), 64).Trim(), animClass.Length > 0 ? Loot.ClassOf(animClass) : "",
                Offset(cls, "NPC", "doAttack") is > 0 and var hits && data[hits] != 0,
                _pawn != 0 && Offset(cls, "NPC", "skillTargetActor") is > 0 and var aimed && BitConverter.ToInt64(data, aimed) == _pawn);
        }
        if (!Flag("attackable") && !Flag("isOwnedMob") && Int("thismob.vnum") is int npcVnum and >= 9000 and < 9100)
        {
            // A townsfolk NPC (a market: silah 9001, zırh 9002, genel 9003…): where it stands.
            long npcRoot = BitConverter.ToInt64(data, ActorRoot);
            return MemoryReads.IsPointer(npcRoot) && TryVec3(npcRoot + ComponentWorldLocation, out var npcAt) ? new TownNpc(npcVnum, npcAt) : null;
        }
        if (!Flag("attackable") || Flag("isOwnedMob"))
            return null;
        long root = BitConverter.ToInt64(data, ActorRoot);
        if (!MemoryReads.IsPointer(root) || !TryVec3(root + ComponentWorldLocation, out var position))
            return null;
        if (!selected && (Flag("dead") || Flag("Remove")))
            return new DeadMob(Int("ID"), position);
        if (!selected && !Flag("spawned"))
            return null;
        int hp = Int("HP"), maxHp = Int("maxHP");
        if (selected && (Flag("dead") || Flag("Remove")))
            hp = 0;
        // A mob's HP can be a little above its max (seen on a Metin stone: 34083 / 34050):
        // count it as full. Only nonsense (no max, negative, far above) is dropped.
        if (maxHp <= 0 || hp < 0 || hp > maxHp * 2L)
            return null;
        hp = Math.Min(hp, maxHp);
        if (!selected && hp == 0)
            return new DeadMob(Int("ID"), position);
        int vnum = Int("thismob.vnum");
        int nameAt = Offset(cls, "NPC", "thismob.Name");
        long text = BitConverter.ToInt64(data, nameAt);
        if (!_mobNames.TryGetValue((vnum, text), out string? name))
            _mobNames[(vnum, text)] = name = ReadFString(actor + nameAt, 64);
        if (!_metins.TryGetValue(vnum, out bool metin))
            _metins[vnum] = metin = vnum is >= 8000 and < 9000 || ReadFString(actor + Offset(cls, "NPC", "thismob.Type"), 8) == "2";
        if (!_bosses.TryGetValue(vnum, out bool boss))
            _bosses[vnum] = boss = IsBossRank(ReadFString(actor + Offset(cls, "NPC", "thismob.rank"), 32));
        long after = BitConverter.ToInt64(data, Offset(cls, "NPC", "targetActorMe"));
        bool attacksMe = _pawn != 0 && after == _pawn;
        double radius = Float(root + Offset(Pointer(root + ObjClass), "CapsuleComponent", "CapsuleRadius")) is double r and > 0 and < 2000 ? r : 40;
        return new WorldMob(Int("ID"), vnum, name, Int("thismob.Level"), hp, maxHp, position, attacksMe, metin,
            Int("thismob.Exp"), Int("thismob.damge_max"), radius, Int("thismob.ATTACK_RANGE")) { After = after, Boss = boss };
    }

    private CameraView? ReadCamera(long pov)
    {
        if (!TryVec3(pov, out var location) || Float(pov + 0xC) is not double pitch ||
            Float(pov + 0x10) is not double yaw || Float(pov + 0x14) is not double roll ||
            Float(pov + 0x18) is not double fov || fov is < 5 or > 170)
            return null;
        return new CameraView(location, pitch, yaw, roll, fov);
    }

    private bool TryActors(long level, out long[] actors)
    {
        actors = [];
        long data = Pointer(level + LevelActors);
        int count = Int32(level + LevelActors + 8) ?? -1;
        if (count == 0)
            return true;
        if (!MemoryReads.IsPointer(data) || count < 0 || count > MaxActors)
            return false;
        var bytes = new byte[count * 8];
        if (!_memory.Read(data, bytes, bytes.Length))
            return false;
        actors = new long[count];
        Buffer.BlockCopy(bytes, 0, actors, 0, bytes.Length);
        return true;
    }

    public void Dispose() => _owned?.Dispose();
}
