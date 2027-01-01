using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>Playing from the picture alone (the setting "Görüntüden oyna"): memory isn't used for anything the bot does.</summary>
internal sealed partial class BotEngine
{
    private VisionBrain? _visionBrain;
    private VisionBrain Vision => _visionBrain ??= new VisionBrain(() => Profile) { PageLocked = page => _pagesLocked[page], SkillBook = VisionSkillBook.Load(), LookAtStart = true, LookMapAtStart = true, PeekExp = true };
    /// <summary>The inventory's pages found locked (not opened yet: not looked at again).</summary>
    private readonly bool[] _pagesLocked = new bool[ScreenInventory.Pages];

    /// <summary>The ground a second ago, and how far it slid since (the last measure; null: not known).</summary>
    private GroundThumb? _playThumb;
    private TimeSpan _playThumbAt = TimeSpan.FromDays(-1);
    private double? _playSlide;
    private int _censusKept;

    private static string? SaveCensus(Frame frame)
    {
        try
        {
            string folder = Path.Combine(Config.ProfileStore.Directory, "sayim");
            Directory.CreateDirectory(folder);
            string name = $"{DateTime.Now:yyyyMMdd-HHmmss}.png";
            Recording.RecordingFormat.SavePng(frame, Path.Combine(folder, name));
            return name;
        }
        catch (Exception)
        {
            return null;
        }
    }
    /// <summary>Where on the little map the character was at the last ground picture.</summary>
    private (int X, int Y)? _thumbPlace;

    /// <summary>The bag-full warning in the chat: last looked for, last seen (null: not seen lately).</summary>
    private TimeSpan _chatLookedAt = TimeSpan.FromDays(-1);
    private TimeSpan? _bagFullSeenAt;
    /// <summary>The chat's "bag full" not acted on till then: a look found room and nothing of the bot's to throw or sell
    /// (only a two-slot item doesn't fit; 2026-12-12 11:27 / 11:29: walked out twice for nothing, 8 slots free).</summary>
    private TimeSpan _bagFullIgnoreUntil = TimeSpan.FromDays(-1);
    private static readonly TimeSpan BagFullIgnoreFor = TimeSpan.FromMinutes(10);

    /// <summary>A trip to the seller for the bag only when it frees at least this many slots.</summary>
    internal const int MinTripSlots = 4;
    internal static bool WorthTrip(int slots) => slots >= MinTripSlots;

    /// <summary>The look found room and nothing to do: the chat's "bag full" is a tall item not fitting.</summary>
    internal static bool NothingToEmpty(int free, int cleanAt, int thrown, bool sellInstead, int toSell) =>
        free > cleanAt && thrown == 0 && !sellInstead && toSell == 0;

    /// <summary>The chat read as text (Windows' reader, on another thread): what it told this session.</summary>
    private readonly object _chatGate = new();
    private ChatTally _chat = new();

    static BotEngine()
    {
        ChatTally.CutShort = name =>
            SekoBot.Bot.VisionItems.Find(name) == null && SekoBot.Bot.VisionItems.Find(name + "+0") == null && SekoBot.Bot.VisionItems.StartOfLonger(name);
        ChatTally.Known = name => SekoBot.Bot.VisionItems.Find(name) != null;
    }
    private Task<List<string>>? _chatReading;
    private TimeSpan _chatReadAt = TimeSpan.FromDays(-1);
    /// <summary>The game's chat lines already written to the log (each once).</summary>
    private readonly HashSet<string> _chatOthersTold = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>The yang won and the items picked up this session, by the chat.</summary>
    public long VisionYang { get { lock (_chatGate) return _chat.Yang; } }
    public int VisionItems { get { lock (_chatGate) return _chat.ItemCount; } }
    /// <summary>The items picked up most this session (name, how many).</summary>
    public List<(string Name, int Count)> VisionTopItems(int most)
    {
        lock (_chatGate)
            return [.. _chat.Items.OrderByDescending(i => i.Value).Take(most).Select(i => (i.Key, i.Value))];
    }

    /// <summary>Items thrown from the bag this session (by the name read in its menu).</summary>
    private readonly Dictionary<string, int> _thrownNow = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>
    /// The items of this session as the memory mode lists them: each item (the name as the saved item data writes it,
    /// when found: the chat's reading may miss a letter), how many picked up, how many thrown.
    /// </summary>
    public List<(string Name, int Picked, int Thrown, int Sold)> VisionItemRows()
    {
        var rows = new Dictionary<string, (int Picked, int Thrown)>(StringComparer.CurrentCultureIgnoreCase);
        static string Clean(string read) => SekoBot.Bot.VisionItems.Find(read)?.Name ?? read;
        lock (_chatGate)
        {
            foreach (var (item, count) in _chat.Items)
            {
                string name = Clean(item);
                var r = rows.GetValueOrDefault(name);
                rows[name] = (r.Picked + count, r.Thrown);
            }
            foreach (var (item, count) in _thrownNow)
            {
                string name = Clean(item);
                var r = rows.GetValueOrDefault(name);
                rows[name] = (r.Picked, r.Thrown + count);
            }
        }
        return [.. rows.Select(r => (r.Key, r.Value.Picked, r.Value.Thrown, 0))
            .OrderByDescending(r => r.Item2).ThenByDescending(r => r.Item3).ThenBy(r => r.Key, StringComparer.CurrentCulture)];
    }

    /// <summary>
    /// The chat read now and then (once a second, the reading on another thread): the yang won and the items picked
    /// up ("… Kazandın."), counted; each item told.
    /// </summary>
    private void ReadChat(Frame frame, TimeSpan now)
    {
        if (_chatReading is { IsCompleted: true } done)
        {
            _chatReading = null;
            if (done.IsCompletedSuccessfully)
            {
                List<(string Item, int Count)> items;
                List<string> others;
                string? doubt;
                lock (_chatGate)
                {
                    items = _chat.Feed(done.Result);
                    others = [.. _chat.Others];
                    doubt = _chat.Doubt;
                }
                if (doubt != null)
                    _log($"🔍 Sohbet: {doubt}");
                // The bag looked at: the item menus' names lie over the chat (not the game's lines).
                if (_bag?.Active == true || _visionBrain?.Looking == true)
                    others.Clear();
                foreach (var line in others)
                {
                    if (ChatTally.BagFull(line))
                        BagFullSeen(now);
                    if (ChatTally.NotMine(line))
                        _visionBrain?.NotMine();
                    if (ChatTally.NoRoom(line))
                        NoRoomSeen(now);
                    // The game's other lines written once each (to learn their exact words).
                    if (_chatOthersTold.Count < 200 && _chatOthersTold.Add(line))
                        _log($"💬 Oyun mesajı: {line}");
                }
                foreach (var (item, count) in items)
                {
                    // Where the game put it: the free slots known without looking (a tall item takes two).
                    var info = SekoBot.Bot.VisionItems.Find(item);
                    LockBagPages();
                    // Judged now by its name (the saved item data: its NPC price, the market's; the mode's settings),
                    // the way the bag will be emptied: shown on the side panel.
                    var verdict = SekoBot.Bot.VisionItems.Judge(item, Profile, VisionMarket);
                    int took = _bagMap.Picked(item, info, verdict.Throw, count);
                    if (took > 0)
                        ShowPicked(_bagMap.LastSlot, info?.Name ?? item, took == 2);
                    // To be left in the bag: its slot is the user's from now on (never thrown or sold).
                    if (took > 0 && verdict.Stay)
                        _bagMap.Release(_bagMap.LastSlot, took == 2);
                    string room = took > 0 ? (verdict.Stay ? $" → tutulacak ({Reason(verdict)})" : verdict.Throw ? $" → atılacak ({Reason(verdict)})" : $" → satılacak ({Reason(verdict)})") : "";
                    if (_bagMap.Free is int left and >= 0 && took > 0)
                    {
                        _freeNow = left;
                        room = $"; çantada {left} boş yer kaldı ({took} yer tuttu)" + room;
                    }
                    else if (took == 0 && info != null && VisionBagMap.Stacks(info))
                        room = "; yığınına eklendi";
                    else if (took > 0)
                        room = ";" + room;
                    // The name as the item data writes it (the reading may miss a letter: "Uzun Kılç+0").
                    _log($"🎒 Toplandı: {info?.Name ?? item} (bu oturumda {_chat.Items.GetValueOrDefault(item, count)} tane){room}.");
                    // One to throw came in after all: why (the last pickup key and what lay near), to be fixed.
                    if (took > 0 && verdict.Throw && !verdict.Stay)
                        _log(_visionBrain?.LastPickup is { } last && DateTime.Now - last.At <= TimeSpan.FromSeconds(6)
                            ? $"🔍 Neden alındı: {last.Text}."
                            : "🔍 Neden alındı: son 6 saniyede Z'ye basılmadı (oyun kendisi vermiş ya da yazısı görülmemiş olabilir).");
                    _picked.Add(item); // remembered for good: only what the bot picked may be thrown
                }
            }
        }
        if (_chatReading != null || now - _chatReadAt < TimeSpan.FromSeconds(1) || !BotRunning || !ChatText.Available)
            return;
        _chatReadAt = now;
        if (ChatText.Cut(frame) is { } piece)
            _chatReading = Task.Run(() => ChatText.Read(piece));
    }

    /// <summary>Where the character is by the little map (read ~2.5 times a second), the last read.</summary>
    private readonly MinimapTracker _mapTracker = new();
    private TimeSpan _mapReadAt = TimeSpan.FromDays(-1);
    private MapFix? _mapFix;
    private bool _mapLostTold;

    /// <summary>The skill bar: each slot's lightest look (its picture when it can be used), that picture, whether its
    /// buff shows at the top left (looked now and then).</summary>
    private readonly double[] _slotMost = new double[ScreenSkills.Slots];
    private readonly float[]?[] _slotIcon = new float[ScreenSkills.Slots][];
    private readonly bool?[] _slotBuffed = new bool?[ScreenSkills.Slots];
    /// <summary>Each slot's light a while ago and since when it is the same; whether it was seen dark (used) since the start.
    /// Its lightest look isn't known at the start: one lighting up as a clock (waiting) was taken for ready each time it
    /// got lighter (2026-12-14: F1 pressed while it waited, "Henüz bu beceriyi kullanamam", and its picture kept dark).</summary>
    private readonly double[] _slotRef = new double[ScreenSkills.Slots];
    private readonly TimeSpan[] _slotSteadyFrom = new TimeSpan[ScreenSkills.Slots];
    private readonly bool[] _slotDropped = new bool[ScreenSkills.Slots];
    /// <summary>Before a slot was seen used: ready only when its light stays the same this long (a waiting one lightens
    /// ~0.7 a second at the slowest).</summary>
    internal static readonly TimeSpan SlotSteadyFor = TimeSpan.FromSeconds(4);
    private const double SlotSteadyBy = 1.0;
    private TimeSpan _buffsLookedAt = TimeSpan.FromDays(-1);
    /// <summary>The character window's first picture being read (a second one taken after it).</summary>
    private Task<bool>? _charFirstRead;
    /// <summary>A slot this much as light as its lightest: it can be used (seen: dark ~0.3, lighting up to ~0.75 as it waits).</summary>
    private const double SlotReady = 0.85;
    /// <summary>A slot's picture this alike to a place in the buff row: its buff is on (seen: 0.87 on, under 0.5 off).</summary>
    private const double BuffAlike = 0.75;

    /// <summary>The farm area kept in a file (null: none yet), whether the first look was matched with it, its middle,
    /// when it was last written.</summary>
    private VisionAreaFile? _savedArea;
    private bool _areaChecked;
    /// <summary>The kept area looked for since (not found at the first look: tried a few seconds more before a new one).</summary>
    private TimeSpan? _areaLookFrom;
    internal static readonly TimeSpan AreaLookFor = TimeSpan.FromSeconds(6);
    /// <summary>The kept area in use (by name: <see cref="VisionAreas"/>); not known here (looked for in vain): walked to.</summary>
    private string _areaName = VisionAreas.FirstName;
    private bool _areaMissing;
    private Point _areaHome;
    private TimeSpan _areaSavedAt;
    private Task? _areaSaving;
    /// <summary>The screen covered with leaves (looked at twice a second); a frame kept when first seen.</summary>
    private bool _leafy;
    private TimeSpan _leavesLookedAt = TimeSpan.FromDays(-1);
    private int _leafFramesKept;

    /// <summary>Starting: the little map's place and the skill slots read anew; the farm area kept read.</summary>
    private void ResetVisionReads()
    {
        _mapTracker.Reset();
        _mapFix = null;
        _mapLostTold = false;
        _bagMap.ForgetSeen();
        _areaName = VisionAreas.Selected;
        _savedArea = VisionAreaFile.Load(VisionAreas.BinPath(_areaName));
        _farmPlaceRead = false;
        _farmPlace = null;
        _areaMissing = false;
        _areaGoNext = TimeSpan.Zero;
        _areaGoFails = 0;
        _obstaclesFedMap = "";
        _areaChecked = false;
        _areaSure = false;
        _areaDoubted = false;
        _areaLookFrom = null;
        _areaHome = Point.Empty;
        _areaSavedAt = _clock.Elapsed;
        _leafy = false;
        _locating = false;
        _restUntil = TimeSpan.Zero;
        ResetVisionPotions();
        Array.Clear(_slotMost);
        Array.Clear(_slotIcon);
        Array.Clear(_slotBuffed);
        Array.Clear(_slotRef);
        Array.Clear(_slotSteadyFrom);
        Array.Clear(_slotDropped);
    }

    private void ReadMap(Frame frame, TimeSpan now)
    {
        if (now - _mapReadAt < TimeSpan.FromMilliseconds(400))
            return;
        _mapReadAt = now;
        _mapHeight = frame.Height;
        // Another area chosen meanwhile (the settings): this one kept, that one looked for (not on a trip).
        if (BotRunning && _sellTrip == SellTrip.None && !string.Equals(VisionAreas.Selected, _areaName, StringComparison.Ordinal))
            SwitchArea(now);
        // The inventory open lies over the little map's lower part: the part still under it was taken for ground not
        // sliding, the place stood still while the character walked on (2026-12-09, the farm area "moving along").
        if (ScreenMinimap.Read(frame) is not { } disk || ScreenInventory.Open(frame))
        {
            _mapFix = null;
            return;
        }
        _mapTracker.Keeps = _sellTrip == SellTrip.None;
        if (!_areaChecked && BotRunning)
        {
            // The first look: the farm area kept from before known again (its middle and bad spots kept), else a new one here
            // (not found at once: looked for a few seconds more; a window over the little map at the start lost it once).
            // Only by the marks round the area: the roads to the seller were kept twice ~150 m apart (the place gone wrong on a
            // trip), the area "found" from the town where it wasn't (2026-12-13 02:46/02:50: 90 m by the little map, 190 m by
            // the M map; back "at the area" on a mountain side). Not round here: found by the M map and the road.
            // Taken for the area wrongly before (the M map said far off): not again till the M map puts it near.
            bool found = !_areaDoubted && _savedArea is { Marks.Count: > 0 } kept
                         && _mapTracker.Recognize(disk, MinimapTracker.Round(kept.Marks, kept.Home, AreaMarksReach(frame.Height)));
            if (!found && _savedArea is { Marks.Count: > 0 })
            {
                // Not here: a kept area is never made anew somewhere else (the user: "o alan sürekli kayıtlı kalmalı");
                // walked to by the M map (GoToAreaIfDue), looked for on the way.
                if (now - (_areaLookFrom ??= now) >= AreaLookFor && !_areaMissing)
                {
                    _areaMissing = true;
                    _log($"🧭 Seçili farm alanı ({_areaName}) burada değil; M haritasından yolu bulunup oraya gidilecek.");
                }
                // Looking at the M map or walking there: the place followed from here meanwhile (the M map's place is tied
                // to it; without it the place was never found and the bot stood waiting: 2026-12-10 21:12, started far
                // from the area). The area's own place once it is known again on the way.
                if (_sellTrip != SellTrip.None || _locating)
                {
                    _mapTracker.Feed(disk);
                    _mapFix = _mapTracker.Known ? new MapFix(_mapTracker.X, _mapTracker.Y, now, _areaHome) : null;
                    return;
                }
                _mapTracker.Reset();
                _mapFix = null;
                return;
            }
            _areaChecked = true;
            _areaSure = !found;
            if (found && _savedArea is { } saved)
            {
                _areaMissing = false;
                _areaHome = saved.Home;
                // The bad spots kept before aren't used (most were mobs holding the character, not trees: every mob
                // in the area's middle was left for them); learned again.
                double metres = Math.Sqrt(Math.Pow(_mapTracker.X - saved.Home.X, 2) + Math.Pow(_mapTracker.Y - saved.Home.Y, 2))
                                / MinimapTracker.PixelsPerMetre(frame.Height);
                _log($"🧭 Kayıtlı farm alanı ({_areaName}) tanındı: merkezine {metres:0} m uzakta; eski takılma noktaları silindi.");
            }
            else
            {
                _mapTracker.Reset();
                _mapTracker.Feed(disk);
                _areaHome = new Point(_mapTracker.X, _mapTracker.Y);
                _savedArea = null;
                _log($"🧭 Farm alanı \"{_areaName}\" burası olarak kaydediliyor (merkezi: karakterin şu anki yeri). Sonraki açılışlarda küçük haritadan tanınacak.");
                SaveVisionArea(now);
            }
        }
        // Walking back to the area: the area's own marks looked for now and then; seen, the place put right (it went
        // wrong on a trip by ~150 m: back "at the area", walked up a mountain side for its middle, 2026-12-13 02:53).
        else if (BotRunning && _sellTrip == SellTrip.None && _visionBrain?.ReturningSince != null && now >= _areaLookAgainAt
                 && MinimapTracker.Round(_mapTracker.Marks, _areaHome, AreaMarksReach(frame.Height)) is { Count: > 0 } near)
        {
            _areaLookAgainAt = now + TimeSpan.FromSeconds(3);
            var (wasX, wasY) = (_mapTracker.X, _mapTracker.Y);
            if (_mapTracker.Recognize(disk, near))
            {
                double off = Math.Sqrt(Math.Pow(_mapTracker.X - wasX, 2) + Math.Pow(_mapTracker.Y - wasY, 2)) / MinimapTracker.PixelsPerMetre(frame.Height);
                if (off >= 15)
                    _log($"🧭 Küçük haritadaki yer düzeltildi: farm alanının izleri tanındı ({off:0} m kaymıştı).");
            }
            else
                _mapTracker.Feed(disk);
        }
        else
            _mapTracker.Feed(disk);
        if (BotRunning && now - _areaSavedAt >= TimeSpan.FromMinutes(1))
            SaveVisionArea(now);
        if (_mapTracker.Known)
        {
            _mapFix = new MapFix(_mapTracker.X, _mapTracker.Y, now, _areaHome);
            _mapLostTold = false;
        }
        else
        {
            _mapFix = null;
            if (!_mapLostTold && BotRunning)
            {
                _mapLostTold = true;
                _log("🧭 Küçük harita okunamıyor (önünde bir pencere ya da harita değişti); konum bulunana kadar alan sınırı beklemede.");
            }
        }
        HeatTick(now, frame.Height);
    }

    /// <summary>Walking back to the area: its marks looked for again then.</summary>
    private TimeSpan _areaLookAgainAt;

    /// <summary>The game window's height at the last look at the little map.</summary>
    private int _mapHeight = 1000;

    /// <summary>The farm area's marks kept this far from its middle (its pixels on the little map): the area, the edge and
    /// the walk out to empty the bag.</summary>
    private double AreaMarksReach(int height) => Math.Max(40, Profile.LeashMeters + 25) * MinimapTracker.PixelsPerMetre(height);

    /// <summary>The farm area written to its file (on another thread).</summary>
    private void SaveVisionArea(TimeSpan now)
    {
        _areaSavedAt = now;
        if (!_areaChecked || _areaSaving is { IsCompleted: false })
            return;
        // Known by the little map alone, the M map not agreeing yet: not written (a wrong match wrote the town's ground
        // over the area, 2026-12-13 22:50).
        if (!_areaSure && FarmPlaceOnFile() != null)
            return;
        // The marks round the area only (the ones on the roads went wrong with the place on a trip).
        var area = new VisionAreaFile(_areaHome, MinimapTracker.Round(_mapTracker.Marks, _areaHome, AreaMarksReach(_mapHeight)),
            [.. _visionBrain?.BadSpots ?? []]);
        string path = VisionAreas.BinPath(_areaName);
        _areaSaving = Task.Run(() =>
        {
            try { area.Save(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        });
    }

    /// <summary>Pictures of the game's windows kept this run (a few: to learn their layout).</summary>
    private int _windowShotsKept, _rareShotsKept;

    /// <summary>The pictures taken again and again (the character window each minute, the inventory's pages): their own
    /// share of the kept ones, so a rare one (the seller not found, 2026-12-12 10:46) is still kept after them.</summary>
    internal static bool RoutineShot(string name) =>
        name.StartsWith("karakter-penceresi", StringComparison.Ordinal) || name.StartsWith("envanter", StringComparison.Ordinal);

    /// <summary>Which bag slots are taken (by the looks at the inventory and the items picked up since).</summary>
    private readonly VisionBagMap _bagMap = new();
    /// <summary>The bag's slots for the side panel (true: taken; the open pages), null when not all looked at.</summary>
    public SlotKind[]? VisionBagSlots
    {
        get
        {
            LockBagPages();
            return _bagMap.Slots();
        }
    }

    /// <summary>The market's prices (the saved price history; read once).</summary>
    private Func<string, double?>? _visionMarket;
    private double? VisionMarket(string name) => (_visionMarket ??= SekoBot.Bot.VisionItems.Market(Config.ProfileStore.Directory))(name);

    /// <summary>A verdict's why, without the item's name in front.</summary>
    private static string Reason(ItemVerdict v) => v.Why.IndexOf(": ", StringComparison.Ordinal) is int k and >= 0 ? v.Why[(k + 2)..] : v.Why;

    /// <summary>The slots the bot filled itself, kept per character (veri/gorunum-canta.json): known after PARDUS
    /// is opened again, so the user's own items are never taken for the bot's.</summary>
    private static string BagBotFile => Path.Combine(Config.ProfileStore.Directory, "gorunum-canta.json");
    private string? _bagOwner;
    private bool _bagSaveHooked;

    /// <summary>The character known (its window read): the bot's slots of it read from the file, kept from now on.</summary>
    private void BagOwnerKnown(string name)
    {
        if (_bagOwner == name)
            return;
        _bagOwner = name;
        var all = SharedFile.Update<Dictionary<string, int[]>>(BagBotFile, _ => { }) ?? [];
        if (all.TryGetValue(name, out var kept))
            _bagMap.BotSlots = [.. kept.Union(_bagMap.BotSlots)];
        var names = SharedFile.Update<Dictionary<string, Dictionary<int, string>>>(BagNamesFile, _ => { }) ?? [];
        if (names.TryGetValue(name, out var keptNames))
            _bagMap.BotNames = keptNames;
        // Judged again at once by the names kept (an item to keep or a potion kept as the bot's, as a version before
        // left it; 2026-12-11 a "Tut" armour still marked to throw after the update).
        _bagMap.Rejudge(n => SekoBot.Bot.VisionItems.BagVerdict(n, Profile, VisionMarket));
        SaveBagOwner();
        if (!_bagSaveHooked)
        {
            _bagSaveHooked = true;
            _bagMap.BotChanged += SaveBagOwner;
        }
    }

    private void SaveBagOwner()
    {
        if (_bagOwner is not { } name)
            return;
        var slots = _bagMap.BotSlots;
        SharedFile.Update<Dictionary<string, int[]>>(BagBotFile, d => d[name] = slots);
        SaveBagNames();
    }

    /// <summary>The names of the bot's items, kept per character (veri/gorunum-canta-adlari.json).</summary>
    private static string BagNamesFile => Path.Combine(Config.ProfileStore.Directory, "gorunum-canta-adlari.json");

    private void SaveBagNames()
    {
        if (_bagOwner is not { } name)
            return;
        var names = _bagMap.BotNames;
        SharedFile.Update<Dictionary<string, Dictionary<int, string>>>(BagNamesFile, d => d[name] = names);
    }

    /// <summary>Another inventory page than this one shown (its button lit).</summary>
    internal static bool OtherPageShown(Frame frame, int page) => ScreenInventory.ShownPage(frame) is int shown && shown != page;

    /// <summary>A page read doubted at the last look (believed if read alike again).</summary>
    private readonly bool[] _bagDoubted = new bool[ScreenInventory.Pages];

    /// <summary>More slots than this found taken at once since the last look: a misread (unless read so twice).</summary>
    internal const int BagJumpMost = 15;

    /// <summary>A page's free slots read now doubted: far fewer than at the last look (known), not doubted then.</summary>
    internal static bool BagReadDoubted(int free, int before, bool doubtedBefore) =>
        !doubtedBefore && before >= 0 && before - free > BagJumpMost;

    /// <summary>The pages found locked (not opened yet) don't count in the bag's map.</summary>
    private void LockBagPages()
    {
        for (int k = 0; k < ScreenInventory.Pages; k++)
            if (_pagesLocked[k])
                _bagMap.Lock(k);
    }

    /// <summary>The items the bot picked up itself (kept in a file).</summary>
    private readonly VisionPicked _picked = new();

    /// <summary>The bag emptied by looking at it (GÖRÜNTÜ mode); when it may next be looked at.</summary>
    private VisionBag? _bag;
    private VisionIconBook? _icons;

    /// <summary>An inventory page looked at (by any look): its potions counted, the slots whose potion ran out and
    /// hold something else now taken as the bot's (the user: "iksir olan yerlere iksir bitince başka eşyalar geliyor,
    /// bot hâlâ iksir sanıp senin diye gösteriyor").</summary>
    private void BagPageSeen(int page, Frame frame)
    {
        Potions.PageSeen(page, frame);
        KeepSlotPictures(page, frame);
        NameSlots(page, frame);
        SaveBagNames();
        if (ScreenInventory.Open(frame))
            _bagMap.PotionsSeen(page, (r, c) => ScreenInventory.Empty(frame, r, c), (r, c) => ScreenPotions.Inventory(frame, r, c).Kind != PotionKind.None);
    }
    private bool? _roadsKnown;
    private TimeSpan _roadsLookedAt = TimeSpan.FromDays(-1);
    /// <summary>The map's roads kept (the seller can be walked to); looked at once a minute.</summary>
    private bool SellRoadsKnown()
    {
        var now = _clock.Elapsed;
        if (_roadsKnown == null || now - _roadsLookedAt > TimeSpan.FromMinutes(1))
        {
            _roadsLookedAt = now;
            _roadsKnown = Directory.Exists(_terrain.Folder) && Directory.GetFiles(_terrain.Folder, "*.yollar.png").Length > 0;
        }
        return _roadsKnown.Value;
    }
    // A new file: the old one's pictures were taken with the rows a pixel or two off (58 px apart, not 58.2) and some with
    // another item's name (a green potion kept as an armour); it is left where it was.
    /// <summary>The item list or the bag settings changed: the bot's items in the bag judged again at once (the ones to be
    /// kept the user's from now on). Returns how many are kept now.</summary>
    public int VisionItemsChanged(BotProfile profile)
    {
        var market = SekoBot.Bot.VisionItems.Market(Config.ProfileStore.Directory);
        return _bagMap.Rejudge(name => SekoBot.Bot.VisionItems.BagVerdict(name, profile, market));
    }

    /// <summary>The spots it got caught at forgotten: the obstacle file (every map) and the farm area's.</summary>
    public void ForgetObstacles()
    {
        VisionObstacles.Clear();
        _visionBrain?.ForgetBadSpots();
    }

    internal const string IconBookFile = "gorunum-esya-resimleri-2.json";
    /// <summary>The items' pictures learnt (kept in a file: known at once next time).</summary>
    private VisionIconBook Icons => _icons ??= new VisionIconBook(Path.Combine(Config.ProfileStore.Directory, IconBookFile))
    {
        Kept = name => _log($"🖼 {name} resmi öğrenildi; yan panelde artık gerçek resmiyle görünecek."),
    };
    /// <summary>
    /// The bot paused while the user edits the map's obstacles (the user: "duraklat diye bişey olsa … çalışınca da mouse
    /// ile oynuyo bot"): nothing sent to the game, the screen still read so the map stays live.
    /// </summary>
    public bool Paused
    {
        get => _input?.Paused == true;
        set
        {
            if (_input == null || _input.Paused == value)
                return;
            _input.Paused = value;
            if (value)
                LetGoTurn();
            _log(value ? "⏸ Bot duraklatıldı: haritada engel düzenleniyor, fare ve klavye sende." : "▶ Bot devam ediyor.");
        }
    }

    /// <summary>The items' pictures learnt (the settings' list of them).</summary>
    internal VisionIconBook IconBook => Icons;
    /// <summary>The trip to the seller is for the bag (too little room even after throwing).</summary>
    private bool _sellForBag;

    /// <summary>The bag looked at: fewer than <see cref="SellBelowFree"/> free even after the throws, and the seller can be
    /// reached: nothing thrown, all sold instead.</summary>
    private bool BagSellInstead(int free, int throwRoom)
    {
        // "Satıcıya sat" off: the items thrown as before, no trip for them.
        if (!Profile.SellToNpc)
            return false;
        if (free + throwRoom >= SellBelowFree || _bagMap.BotCount == 0 || _clock.Elapsed < _sellNext)
            return false;
        if (!Directory.Exists(_terrain.Folder) || Directory.GetFiles(_terrain.Folder, "*.yollar.png").Length == 0)
            return false;
        _log($"💰 Atılacaklar atılsa bile {free + throwRoom} boş yer kalacak ({SellBelowFree}'dan az): hiçbir şey atılmıyor, satıcıya gidilecek.");
        return true;
    }
    /// <summary>After throwing: the bot stands still till then.</summary>
    private TimeSpan _restUntil;
    private static readonly TimeSpan RestAfterThrow = TimeSpan.FromSeconds(15);
    private TimeSpan _bagNext = TimeSpan.FromDays(-1), _bagLastRun = TimeSpan.FromDays(-1);
    /// <summary>The look at the bag cut short out of the farm area: looked at again there soon, not walked back in first.</summary>
    private bool _bagOutRetry;
    private static readonly TimeSpan BagOutRetry = TimeSpan.FromSeconds(5);

    /// <summary>Stays out of the farm area while the bag is looked at there, and a moment after a hit cut the look short
    /// (2026-12-12 03:23 / 03:39: out, hit, the look given up, walked back in by the area's limit, out again later).</summary>
    /// <summary>One quick look again out there after a hit; hit again: fought first, looked at a minute later (2026-12-12
    /// 04:43–04:45: hit at every look 5 s apart for two minutes, an Esc opening the game's menu).</summary>
    internal static bool RetryOutside(bool retriedAlready, bool outside) => !retriedAlready && outside;

    internal static bool KeepOutside(bool goOutside, bool outside, bool bagActive, bool retrySoon) =>
        goOutside && outside && (bagActive || retrySoon);
    private double? _bagHp;
    /// <summary>Free slots of the bag by the last look at the inventory (-1: not looked yet), and when.</summary>
    private int _freeNow = -1;
    private DateTime? _freeAt;
    /// <summary>Looked at again this long after a look (sooner when the chat says the bag is full).</summary>
    private static readonly TimeSpan BagEvery = TimeSpan.FromMinutes(10);

    /// <summary>In a calm moment with few free slots (or the chat saying the bag is full): the bag looked at.</summary>
    private void StartBagIfDue(TimeSpan now, BotProfile profile, double? hp)
    {
        // Something due (the trip, the bag): the brain gathers no more, so a still moment comes.
        if (_visionBrain is { } holder)
        {
            int freeNow = VisionBagFree;
            bool bagDue = profile.VisionCleanBag && now >= _bagNext && (freeNow >= 0 && freeNow <= profile.VisionCleanAtFree || _bagFullSeenAt != null || _noRoomLook);
            bool tripDue = now >= _sellNext && (_sellNow || PotionTripWhy(now) != null) && SellRoadsKnown();
            holder.HoldPull = _sellTrip == SellTrip.None && _bag?.Active != true && (bagDue || tripDue);
            holder.GoOutside = KeepOutside(holder.GoOutside, holder.Outside, _bag?.Active == true, _bagOutRetry && now < _bagNext)
                || holder.HoldPull && bagDue && !tripDue && profile.VisionThrowOutside;
            if (!holder.GoOutside)
                _bagOutRetry = false;
        }
        // Dead: nothing opened (the inventory over the death window hid it: twice the bot stopped "no death window").
        if (_sellTrip != SellTrip.None || _visionBrain is not { } brain || brain.Dead || !(brain.Calm || brain.Waiting) || brain.Looking)
            return;
        int free = VisionBagFree;
        bool few = free >= 0 && free <= profile.VisionCleanAtFree;
        // The way to the seller known: the bot's items to go sold there (else thrown, as before).
        if (StartSellTripIfDue(now, brain, few))
            return;
        if (!profile.VisionCleanBag || now < _bagNext)
            return;
        if (!few && _bagFullSeenAt == null)
            return;
        // Walking out of the farm area first: the bag emptied once out there.
        if (brain.GoOutside && !brain.Outside)
            return;
        _bag ??= new VisionBag(() => Profile, _log, SekoBot.Bot.VisionItems.Market(Config.ProfileStore.Directory), KeepWindowShot, _picked, _pagesLocked,
            name => { lock (_chatGate) _thrownNow[name] = _thrownNow.GetValueOrDefault(name) + 1; },
            (page, empty, locked) => { if (locked) _bagMap.Lock(page); else _bagMap.Seen(page, empty); },
            _bagMap.Emptied, _bagMap.IsBot, _bagMap.Judged, BagPageSeen, Icons, BagSellInstead, _bagMap.Release);
        _bagNext = now + BagEvery;
        _bagHp = hp;
        _bag.Start(now);
        _log(few ? $"🎒 Çantada {free} boş yer kaldı; envantere bakılıyor (botun topladığı eşyalar resminden tanınıyor)."
                 : "🎒 Çanta dolu; envantere bakılıyor (botun topladığı eşyalar resminden tanınıyor).");
        var release = new List<BotAction>();
        brain.Pause(release);
        lock (_botGate)
            if (_input != null)
                foreach (var action in release)
                    _input.Enqueue(action);
    }

    /// <summary>The character window last read (null: not yet).</summary>
    private CharacterSheet? _sheet;
    private readonly NameVote _nameVote = new();
    /// <summary>The EXP earned, by the character window read once a minute.</summary>
    private readonly VisionExpMeter _exp = new(KeptExp, KeepExp);

    private static string ExpFile => Path.Combine(Config.ProfileStore.Directory, "gorunum-exp.json");

    /// <summary>A character's EXP count as kept before a restart (null: none).</summary>
    private static VisionExpMeter.Kept? KeptExp(string name)
    {
        var all = SharedFile.Update<Dictionary<string, VisionExpMeter.Kept>>(ExpFile, _ => { });
        return all?.GetValueOrDefault(Config.CharacterSettings.Fold(name));
    }

    private static void KeepExp(VisionExpMeter.Kept kept) =>
        Background.Forget(Task.Run(() => SharedFile.Update<Dictionary<string, VisionExpMeter.Kept>>(ExpFile,
            all => all[Config.CharacterSettings.Fold(kept.Name)] = kept)), "EXP kaydı");
    public VisionExpMeter VisionExp => _exp;

    /// <summary>A character window read: the EXP since the last look counted and written.</summary>
    private void ExpSeen(CharacterSheet sheet)
    {
        if (!BotRunning || _exp.Add(sheet, DateTime.Now) is not { } step)
            return;
        if (step.LevelUp)
        {
            _log($"🎉 Seviye atlandı: {sheet.Level}. seviye! (kazanılan EXP doğru sayılmaya devam ediyor)");
            if (Profile.NotifyLevelUp)
                Notify($"🎉 Seviye atladın: Sv {sheet.Level}!" + (_exp.PerHour is double hourly && hourly > 0 && sheet.Needed > 0
                    ? $"\nSıradaki seviye için {sheet.Needed:N0} EXP; bu hızla ~{VisionExpMeter.Span(TimeSpan.FromHours(sheet.Needed / hourly))}." : ""));
        }
        string rate = _exp.PerHour is double perHour ? $" · ortalama saatte {perHour:N0} EXP" : "";
        string eta = _exp.ToLevel is { } left ? $" (bu hızla yaklaşık {VisionExpMeter.Span(left)})" : "";
        _log($"📈 EXP: son bakıştan beri +{step.Gained:N0} · bu oturumda {_exp.Gained:N0}{rate} · seviye atlamaya {sheet.Needed:N0} EXP{eta}.");
    }
    public CharacterSheet? VisionCharacter => Trusted(_sheet, _exp.Last);

    /// <summary>The window as last read, its EXP numbers the last ones the meter took (a misread look — its two numbers
    /// not adding up to the level's whole — is not counted, but it was shown: 2026-12-12 12:54 the panel's bar at
    /// %0,01 instead of %70).</summary>
    internal static CharacterSheet? Trusted(CharacterSheet? read, CharacterSheet? counted) =>
        read is { } r && counted is { } c && c.Level == r.Level
        && Config.CharacterSettings.Fold(c.Name) == Config.CharacterSettings.Fold(r.Name)
            ? r with { Exp = c.Exp, Needed = c.Needed }
            : read;
    /// <summary>Free slots of each inventory page last looked at (-1: not known).</summary>
    private readonly int[] _bagFree = [-1, -1, -1, -1];
    public int VisionBagFree => _freeNow;
    /// <summary>When the inventory was last looked at (its free slots counted).</summary>
    public DateTime? VisionBagSeenAt => _freeAt;

    /// <summary>The EXP looks missed in a row; told at this many.</summary>
    private int _expPeekMisses;
    private const int ExpPeekMissesTold = 3;

    private void KeepWindowShot(Frame frame, string name)
    {
        bool routine = RoutineShot(name);
        if (routine ? _windowShotsKept < 14 : _rareShotsKept < 30)
        {
            if (routine)
                _windowShotsKept++;
            else
                _rareShotsKept++;
            try
            {
                string folder = Path.Combine(Config.ProfileStore.Directory, "pencere-ornek");
                Directory.CreateDirectory(folder);
                Recording.RecordingFormat.SavePng(frame, Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss}_{name}.png"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        if (name.StartsWith("karakter-penceresi", StringComparison.Ordinal))
        {
            // "-1": a second picture follows (read only if this one can't be: a damage number over the window…).
            bool firstOfTwo = name.EndsWith("-1", StringComparison.Ordinal), second = name.EndsWith("-2", StringComparison.Ordinal);
            var pieces = ScreenCharacter.Cut(frame);
            var brain = _visionBrain;
            if (!second)
            {
                var hpPieces = ScreenCharacter.CutHp(frame);
                Background.Run(async () =>
                {
                    try
                    {
                        if (await ScreenCharacter.ReadHp(hpPieces) is int hpRead)
                            brain?.CharacterHp(hpRead);
                    }
                    // Looked at every minute: a read that fails changes nothing, the next one comes.
                    catch (Exception ex) { Background.Quiet("Karakter penceresinden can okuma", ex); }
                }, "Karakter penceresinden can okuma");
            }
            bool peek = name.EndsWith("-exp", StringComparison.Ordinal);
            var before = second ? _charFirstRead : null;
            var reading = Task.Run(async () =>
            {
                try
                {
                    if (before != null && await before)
                        return true;
                    if (await ScreenCharacter.Read(pieces) is not { } sheet)
                    {
                        // The minute's quick look for the EXP misses at times (a mob or a number over it): told only
                        // when it keeps missing (seen: ~90 lines a night, the EXP read fine the next minute).
                        int misses = peek ? Interlocked.Increment(ref _expPeekMisses) : 0;
                        if (!firstOfTwo && (!peek || misses == ExpPeekMissesTold))
                            _log("📋 Karakter penceresi okunamadı" + (second ? " (iki kez bakıldı)." : peek ? $" ({misses} kez üst üste; yeri farklı olabilir)." : " (yeri farklı olabilir)."));
                        return false;
                    }
                    Interlocked.Exchange(ref _expPeekMisses, 0);
                    // The i's read now small, now capital: the name the settings are kept under (or the last read).
                    // A letter or two read otherwise ("HZVİTİ" for "HaViTi"): the same character.
                    string name = _sheet is { } old && (NameVote.Alike(old.Name, sheet.Name) || NameVote.Piece(old.Name, sheet.Name))
                        ? old.Name : Config.CharacterSettings.Known(sheet.Name);
                    sheet = sheet with { Name = name };
                    // Another name than before: taken only when the next look reads it too (a misread is a look alone).
                    if (!_nameVote.Take(_sheet?.Name, name))
                    {
                        _log($"📋 Karakter adı bu kez \"{name}\" okundu ({_sheet?.Name} bekleniyordu); bir sonraki bakışta da öyle okunursa karakter değişmiş sayılacak.");
                        return !firstOfTwo; // the second picture of this look read too
                    }
                    BagOwnerKnown(name);
                    bool first = _sheet == null || _sheet.Name != sheet.Name || _sheet.Level != sheet.Level;
                    _sheet = sheet;
                    ExpSeen(sheet);
                    if (first)
                        _log($"📋 Karakter: {sheet.Name} · Seviye {sheet.Level} · EXP {sheet.Exp:N0}" + (sheet.Needed > 0 ? $" · seviye atlamaya {sheet.Needed:N0} EXP" : "") + " (C penceresinden).");
                    return true;
                }
                catch (Exception ex)
                {
                    if (!firstOfTwo)
                        _log("📋 Karakter penceresi okunamadı: " + ex.Message);
                    return false;
                }
            });
            _charFirstRead = firstOfTwo ? reading : null;
        }
        else if (name.StartsWith("envanter", StringComparison.Ordinal))
        {
            int page = name == "envanter" ? 0 : name[^1] - '1';
            if (page is < 0 or >= 4)
                return;
            // Another page's button lit: the click on this page's didn't take (2026-12-11 22:58: the game opened on page
            // II, the click on I missed, page II read as page I: no potions, a potion trip started). Not read now.
            // A page after a locked one is locked too (its button's click doesn't open it: the page before stays shown). Without
            // this the 4th page, never shown, was never marked locked; the free places in all never told again (2026-12-12).
            if (OtherPageShown(frame, page) && LockedAfter(_pagesLocked, page))
            {
                _pagesLocked[page] = true;
                _bagFree[page] = 0;
                _bagMap.Lock(page);
                _log($"🎒 Envanterin {page + 1}. sayfası açılmamış (kilitli); ona bir daha bakılmayacak.");
                TellFree(page);
                return;
            }
            if (OtherPageShown(frame, page))
            {
                _log($"🎒 Envanter sayfa {page + 1} açılmamıştı ({ScreenInventory.ShownPage(frame) + 1}. sayfa görünüyordu); okunmadı, sonraki bakışta yeniden bakılacak.");
                _bagFree[page] = -1;
                return;
            }
            var empty = ScreenInventory.Read(frame);
            // Many slots found taken at once since the last look: read wrong (2026-12-11 22:55: "0 boş yer (0 + 0)" after
            // 54, every empty slot taken for the bot's, the bag emptied for nothing). Believed only when seen so again.
            if (empty != null && BagReadDoubted(ScreenInventory.Free(empty), _bagFree[page], _bagDoubted[page]))
            {
                _bagDoubted[page] = true;
                KeepFrame(frame, "envanter-supheli");
                _log($"🎒 Envanter sayfa {page + 1} şüpheli okundu ({_bagFree[page]} boş yerden {ScreenInventory.Free(empty)}'a); sonraki bakışta yeniden okunacak.");
                return;
            }
            _bagDoubted[page] = false;
            BagPageSeen(page, frame);
            _bagFree[page] = empty == null ? -1 : ScreenInventory.Free(empty);
            if (empty != null)
                _bagMap.Seen(page, empty);
            if (empty != null && ScreenInventory.PageLocked(frame) && !_pagesLocked[page])
            {
                _pagesLocked[page] = true;
                _bagFree[page] = 0;
                _bagMap.Lock(page);
                _log($"🎒 Envanterin {page + 1}. sayfası açılmamış (kilitli); ona bir daha bakılmayacak.");
            }
            if (empty == null)
                _log($"🎒 Envanter sayfa {page + 1} okunamadı (pencere açık görünmüyor).");
            else
                TellFree(page);
        }
    }

    /// <summary>After the last page looked at (the locked ones after it aren't): how many free in all.</summary>
    private void TellFree(int page)
    {
        if (!Enumerable.Range(page + 1, ScreenInventory.Pages - page - 1).All(k => _pagesLocked[k]) || !_bagFree.All(f => f >= 0))
            return;
        for (int k = 0; k < ScreenInventory.Pages; k++)
            if (_pagesLocked[k])
                _bagMap.Lock(k);
        int free = _bagFree.Sum();
        (_freeNow, _freeAt) = (free, DateTime.Now);
        _log($"🎒 Envanter: {free} boş yer ({string.Join(" + ", _bagFree.Where((_, k) => !_pagesLocked[k]))}).");
    }

    /// <summary>Some page before this one locked (pages open in order: this one locked too).</summary>
    internal static bool LockedAfter(bool[] locked, int page) => locked.Take(page).Any(l => l);

    /// <summary>The screen covered with leaves (the character in a tree): looked at twice a second.</summary>
    private void ReadLeaves(Frame frame, TimeSpan now)
    {
        if (now - _leavesLookedAt < TimeSpan.FromMilliseconds(500))
            return;
        _leavesLookedAt = now;
        bool was = _leafy;
        _leafy = ScreenLeaves.Leafy(frame);
        // Kept a few times, to check the leaves are told right.
        if (_leafy && !was && BotRunning && _leafFramesKept < 8)
        {
            _framesKept--;
            if (KeepFrame(frame, "yaprak") != null)
                _leafFramesKept++;
            else
                _framesKept++;
        }
    }

    private List<ScreenSlot>? ReadSkills(Frame frame, TimeSpan now)
    {
        if (ScreenSkills.Read(frame) is not { } slots)
            return null;
        bool look = now - _buffsLookedAt >= TimeSpan.FromMilliseconds(1500);
        if (look)
            _buffsLookedAt = now;
        var read = new List<ScreenSlot>(slots.Length);
        for (int i = 0; i < slots.Length; i++)
        {
            var s = slots[i];
            if (!s.Filled)
            {
                _slotMost[i] = 0;
                _slotIcon[i] = null;
                _slotBuffed[i] = null;
                _slotDropped[i] = false;
                read.Add(new ScreenSlot(false, false, null));
                continue;
            }
            _slotMost[i] = Math.Max(_slotMost[i], s.Light);
            if (Math.Abs(s.Light - _slotRef[i]) > SlotSteadyBy)
                (_slotRef[i], _slotSteadyFrom[i]) = (s.Light, now);
            if (s.Light < _slotMost[i] * 0.6)
                _slotDropped[i] = true;
            bool ready = s.Light >= _slotMost[i] * SlotReady && (_slotDropped[i] || now - _slotSteadyFrom[i] >= SlotSteadyFor);
            if (ready)
                _slotIcon[i] = s.Icon;
            if (look && _slotIcon[i] is { } icon)
                _slotBuffed[i] = ScreenSkills.InBuffRow(frame, icon) >= BuffAlike;
            read.Add(new ScreenSlot(true, ready, _slotBuffed[i], _slotIcon[i]));
        }
        return read;
    }

    /// <summary>A window the game opened over the play: last looked for, its close button (null: none).</summary>
    private TimeSpan _popupLookedAt = TimeSpan.FromDays(-1);
    private Point? _popupClose;
    /// <summary>A death window seen at the shop without the red kept once (to see what it was).</summary>
    private bool _shopDeathKept;
    private int _popupFramesKept;

    /// <summary>Playing from the picture (the GÖRÜNTÜ mode): its numbers for the window and the side panel.</summary>
    public int VisionKills => _visionBrain?.Kills ?? 0;
    public int VisionDeaths => _visionBrain?.Deaths ?? 0;
    /// <summary>The chat said the bag is full lately.</summary>
    public bool VisionBagFull => _bagFullSeenAt != null;
    public string VisionPhaseText => _visionBrain?.Phase.ToTurkish() ?? "Durduruldu";

    /// <summary>
    /// What the bot does now, in words (the side panel's status line): the engine's own work first (the bag, the
    /// seller, the potion key, the M map, the windows at the start), else the brain's.
    /// </summary>
    public string VisionDoingText
    {
        get
        {
            if (_visionBrain is not { } brain)
                return "Durduruldu";
            if (Paused)
                return "⏸ Duraklatıldı: haritada engel düzenleniyor";
            if (_clearFrom != null)
                return "🧹 Başlamadan önce açık pencereler kapatılıyor";
            if (_bag?.Active == true)
                return "🎒 Envantere bakılıyor; atılacak eşyalar atılıyor";
            if (_clock.Elapsed < _restUntil)
                return "🎒 Eşyalar atıldı; biraz bekleniyor";
            if (_visionPotions?.Active == true)
                return "🧪 İksir hızlı tuşa konuyor";
            return _sellTrip switch
            {
                SellTrip.Going => _tripForPotions ? "🧪 İksir almak için satıcıya gidiliyor" : "💰 Eşyaları satmak için satıcıya gidiliyor",
                SellTrip.Selling => "💰 Satıcıda: eşyalar satılıyor, iksir alınıyor",
                SellTrip.Ready or SellTrip.Back => _homeTrip ? "🧭 Farm alanına yoldan dönülüyor" : "💰 Satıştan farm alanına dönülüyor",
                _ => _locating || _mapLook != MapLook.None ? "🗺 M haritasında yer bulunuyor" : brain.DoingText,
            };
        }
    }

    /// <summary>The blurred screen last told (written at most once a minute, only while the bot runs).</summary>
    private TimeSpan _blurToldAt = TimeSpan.FromDays(-1);

    /// <summary>The chat said the bag is full (its yellow line by shape, or its words read): no item gone for.</summary>
    private void BagFullSeen(TimeSpan now)
    {
        if (_bagFullSeenAt == null)
            _log("🎒 Çanta doldu (sohbetteki sarı uyarıdan); eşyalara gidilmiyor, sakin bir yerde botun topladığı atılacak eşyalar atılacak (atınca 10'dan az yer kalacaksa satıcıya gidilecek).");
        _bagFullSeenAt = now;
        // Looked at again soon (the user: "çanta doldu, atma ya da satıcıya gitme neden yapılmıyor"; seen: full 19 s
        // after a look, the next look 10 minutes on, the farm going on with a full bag), not straight after a look.
        var soon = Max(now, _bagLastRun + BagFullAgain);
        if (_bagNext > soon)
            _bagNext = soon;
    }

    /// <summary>The chat said the item tried doesn't fit (a two-slot one, single slots free): that item left, the bag
    /// looked at soon (its junk thrown, a sale if worth it) though more than the clean-at slots are free.</summary>
    private void NoRoomSeen(TimeSpan now)
    {
        _visionBrain?.NoRoom();
        if (now < _bagFullIgnoreUntil)
            return;
        _noRoomLook = true;
        var soon = Max(now, _bagLastRun + BagFullAgain);
        if (_bagNext > soon)
            _bagNext = soon;
    }

    /// <summary>An item didn't fit: the bag looked at (once) though more than the clean-at slots are free.</summary>
    private bool _noRoomLook;

    /// <summary>The chat saying the bag is full: looked at again no sooner than this after the last look.</summary>
    private static readonly TimeSpan BagFullAgain = TimeSpan.FromMinutes(1);
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;


    /// <summary>
    /// One look: the bars, mobs and items read off the screen; the state the input checks clicks with (the target
    /// bar) is the screen's; the vision brain decides.
    /// </summary>
    private TimeSpan _menuClosedAt = TimeSpan.FromDays(-1), _menuToldAt = TimeSpan.FromDays(-1);

    private TimeSpan _deathKeptAt = TimeSpan.FromDays(-1);
    private int _visionDeathKept, _pickFailKept;


    private void VisionTick(Frame frame, TimeSpan now, BotProfile profile)
    {
        var bars = ScreenBars.Read(frame);
        // A window of the game over the play blurs the screen (the throw question, a shop, the Esc menu): the bars read
        // then are wrong (an empty bar: taken for dead; a lower one: for being hit): not read till it's gone (the user:
        // "esc menüsü açılınca can mana kısmı bulanıklaşıyor o yüzden karıştırıyor").
        bool blurred = ScreenBars.Blurred(frame);
        if (blurred)
        {
            bars = bars with { Hp = null, Mp = null, HpNow = null, HpMost = null };
            if (BotRunning && now - _blurToldAt >= TimeSpan.FromMinutes(1))
            {
                _blurToldAt = now;
                _log("🌫 Ekran bulanık (oyunda bir pencere açık: soru, satış ya da Esc menüsü); can ve mana okunmuyor, kapanması bekleniyor.");
            }
        }
        // The potions first, whatever the engine does below (it takes the tick from the brain at times).
        if (BotRunning && _visionBrain is { } drinker && drinker.PotionGuard(now, bars.Hp, bars.Mp) is { Count: > 0 } drink)
            lock (_botGate)
                if (_input != null)
                    foreach (var action in drink)
                    {
                        if (action is KeyTapAction { Again: false } tap)
                            PotionKeyPressed(tap.Key, profile);
                        _input.Enqueue(action);
                    }
        // Before the farm: every window left open closed first.
        if (BotRunning && ClearTick(frame, now, profile, blurred))
            return;
        // The game's Esc menu open (a stray Esc): closed with Esc before anything else (behind it nothing is seen
        // right: the M map not found, the menu taken for the death window and its buttons clicked).
        if (blurred && BotRunning && ScreenGameMenu.Open(frame))
        {
            if (now - _menuClosedAt >= TimeSpan.FromMilliseconds(1500))
            {
                _menuClosedAt = now;
                if (now - _menuToldAt >= TimeSpan.FromMinutes(1))
                {
                    _menuToldAt = now;
                    _log("🪟 Oyunun Esc menüsü açık; Esc ile kapatılıyor.");
                }
                var release = new List<BotAction>();
                _visionBrain?.Pause(release);
                release.Add(new KeyTapAction(profile.Keys.CloseWindow));
                Enqueue(release);
            }
            return;
        }
        // A window left open (a missed key turned the closing press into an opening one): closed, whatever the bot does
        // (here, before any work of the engine's takes the tick).
        if (_visionBrain is { } watcher)
            WindowWatchTick(frame, now, profile, blurred, watcher);
        // Dead: looked at every tick, whatever the engine does (the user, 2026-12-14: "ölüm kontrolü sürekli yapılıyor mu,
        // her an biri öldürebilir"; the bag, the potion key, the M map's look and the seller took the tick before, the death
        // window not looked at till they ended). Seen a second: that work dropped, the brain (the revive) goes on.
        var death = ScreenDeath.Read(frame);
        // At the shop, its window open: the death window only with the death's red over the screen (2026-12-15 11:54:
        // a death seen while buying potions, none there; the buying broken off, the potions not topped up).
        if (death != DeathWindow.None && _sellTrip == SellTrip.Selling && ScreenShop.Open(frame) && !ScreenDeath.Tinted(frame))
        {
            if (!_shopDeathKept)
            {
                _shopDeathKept = true;
                _framesKept--;
                if (KeepFrame(frame, "olum-supheli-dukkan") == null)
                    _framesKept++;
            }
            death = DeathWindow.None;
        }
        bool deadNow = DeathTick(death, now, blurred);
        if (now - _playThumbAt >= TimeSpan.FromSeconds(1))
        {
            var thumb = ScreenMotion.Thumb(frame);
            bool fresh = now - _playThumbAt <= TimeSpan.FromSeconds(2);
            _playSlide = fresh && _playThumb != null && thumb != null ? ScreenMotion.Slide(_playThumb, thumb) : null;
            (_playThumb, _playThumbAt) = (thumb, now);
            // How far a mob on screen is on the little map: the ground's slide on screen against the little map's move
            // over the same second (to tell which mobs stand inside the farm area).
            (int X, int Y)? place = _mapFix is { } fix ? (fix.X, fix.Y) : null;
            if (_playSlide is double slid && slid >= 40 && slid <= 160 && _thumbPlace is { } was && place is { } is_)
            {
                double moved = Math.Sqrt(Math.Pow(is_.X - was.X, 2) + Math.Pow(is_.Y - was.Y, 2));
                if (moved >= 1.5 && _visionBrain?.ScreenScaleSample(moved / slid, frame.Height) is string learned)
                    _log(learned);
            }
            _thumbPlace = place;
        }
        if (now - _chatLookedAt >= TimeSpan.FromSeconds(2))
        {
            _chatLookedAt = now;
            if (ScreenChat.BagFull(frame) && now >= _bagFullIgnoreUntil)
            {
                if (_bagFullSeenAt == null)
                {
                    _framesKept--; // not counted with the wrong readings
                    if (KeepFrame(frame, "canta-dolu") == null)
                        _framesKept++;
                }
                BagFullSeen(now);
            }
            // Not seen for a good while (the bag emptied by hand): told again when it fills.
            else if (_bagFullSeenAt is TimeSpan seen && now - seen > TimeSpan.FromMinutes(5))
                _bagFullSeenAt = null;
        }
        ReadChat(frame, now);
        if (now - _popupLookedAt >= TimeSpan.FromSeconds(1))
        {
            _popupLookedAt = now;
            // The bot's own window (character, inventory) open: not an advert.
            var found = _visionBrain?.Looking == true || _bag?.Active == true || _sellTrip != SellTrip.None || _mapLook != MapLook.None ? null : ScreenPopup.Find(frame);
            // Only while the bot plays: stopped, the user's own windows (2026-12-11: the blacksmith's upgrade window
            // "to be closed with X" six times, the ten pictures spent) are theirs.
            if (BotRunning && found is var (close, score) && _popupClose == null && _popupFramesKept < 10)
            {
                // Kept to learn the windows the game opens (each new sighting, a few).
                _framesKept--;
                if (KeepFrame(frame, "acilir-pencere") is { } kept)
                {
                    _popupFramesKept++;
                    _log($"🪟 Ekranda oyunun açtığı bir pencere görüldü (benzerlik {score:0.00}); X ile kapatılacak. (ekran kaydedildi: {kept})");
                }
                else
                    _framesKept++;
            }
            _popupClose = found?.Close;
        }
        var state = new GameState(now, frame.Width, frame.Height, bars.Hp, bars.Mp, bars.Target, 0);
        Volatile.Write(ref _state, state);
        // The game kept in front while the bot plays (each tick: the setting may change).
        if (_input != null)
            _input.KeepFront = BotRunning && Profile.KeepGameInFront;
        ReadMap(frame, now);
        RouteRecordTick(frame, now);
        ReadLeaves(frame, now);
        // Emptying the bag: the brain waits (its keys let go when it began); hit meanwhile: stopped, fought, again later.
        if (_bag?.Active == true)
        {
            List<BotAction> bagActions;
            if (bars.Hp is double bagHp && _bagHp is double was && bagHp < was - 0.02)
            {
                bagActions = _bag.Abort("karakter vuruldu", blurred);
                _bagOutRetry = RetryOutside(_bagOutRetry, _visionBrain is { GoOutside: true, Outside: true });
                _bagNext = now + (_bagOutRetry ? BagOutRetry : TimeSpan.FromMinutes(1));
            }
            else
            {
                if (bars.Hp is double seenHp)
                    _bagHp = seenHp;
                bagActions = _bag.Tick(frame, now);
            }
            if (!_bag.Active)
            {
                _bagLastRun = now;
                _noRoomLook = false;
                // Room made: the items that didn't fit tried again.
                if (_bag.Thrown > 0)
                    _visionBrain?.RoomMade();
                // The slots as the pages were read, the thrown ones emptied since.
                LockBagPages();
                int after = _bagMap.Free >= 0 ? _bagMap.Free : _bag.Free;
                if (after >= 0)
                    (_freeNow, _freeAt) = (after, DateTime.Now);
                if (_bag.Free > Profile.VisionCleanAtFree || _bag.Thrown > 0)
                    _bagFullSeenAt = null;
                if (NothingToEmpty(_bag.Free, Profile.VisionCleanAtFree, _bag.Thrown, _bag.SellInstead, _bagMap.BotCount))
                    _bagFullIgnoreUntil = now + BagFullIgnoreFor;
                // Too little room even after throwing: nothing thrown, off to the seller.
                if (_bag.SellInstead && BotRunning && !WorthTrip(_bagMap.BotCount))
                {
                    // The user (2026-12-12): no walk to the seller for a few slots (11:19: 4.5 minutes for two items).
                    _log($"💰 Satış en çok {_bagMap.BotCount} yer açacak ({MinTripSlots}'ten az); satıcıya gidilmiyor, farma devam (iksir gezisinde satılır).");
                    _bagFullIgnoreUntil = now + BagFullIgnoreFor;
                    _bagFullSeenAt = null;
                }
                else if (_bag.SellInstead && BotRunning)
                {
                    _sellNow = _sellForBag = true;
                    _sellNext = TimeSpan.Zero;
                }
                // Thrown at a calm spot: waited there a while, then the farm (the user: "üstünü boşaltacak ve bi süre bekleyecek").
                if (_bag.Thrown > 0 && BotRunning)
                {
                    _restUntil = now + RestAfterThrow;
                    _log($"🎒 {_bag.Thrown} eşya atıldı; {RestAfterThrow.TotalSeconds:0} saniye bekleniyor, sonra farma devam edilecek.");
                }
            }
            lock (_botGate)
                if (_input != null)
                    foreach (var action in bagActions)
                        _input.Enqueue(action);
            return;
        }
        // Resting after throwing: standing still (hit meanwhile: fought at once).
        if (now < _restUntil)
        {
            if (bars.Hp is double restHp && _bagHp is double before && restHp < before - 0.02)
                _restUntil = TimeSpan.Zero;
            else
                return;
        }
        // At the seller: the selling uses the game (the brain waits); going and coming back the brain walks.
        MapAfterTrip(frame, now);
        if (LocateTick(frame, now, Vision))
            return;
        // A potion key's slot empty: filled from the bag (the brain waits a moment).
        if (BotRunning && !deadNow && PotionSlotTick(frame, now, Vision, blurred))
            return;
        if (SellTripTick(frame, now, blurred, bars.Hp) is { } sellActions)
        {
            lock (_botGate)
                if (_input != null)
                    foreach (var action in sellActions)
                        _input.Enqueue(action);
            return;
        }
        // The M map open on the way: what is read inside its window is no mob nor item.
        var mobs = ScreenMobs.Find(frame, bars.TargetArea);
        var items = ScreenItems.Find(frame, bars.TargetArea);
        if (_bigMapArea is { } bigMap)
        {
            mobs.RemoveAll(m => bigMap.IntersectsWith(m.Label));
            items.RemoveAll(i => bigMap.IntersectsWith(i.Label));
        }
        items = ReadGround(frame, items, now, profile);
        mobs = MarkMetins(frame, mobs, now, profile);
        // The death window's first picture of a while kept (one picture was once taken for it while farming).
        if (death != DeathWindow.None && now - _deathKeptAt > TimeSpan.FromMinutes(2) && _visionDeathKept < 5)
        {
            _deathKeptAt = now;
            _visionDeathKept++;
            _framesKept--; // not counted with the wrong readings
            if (KeepFrame(frame, "olum-penceresi") == null)
                _framesKept++;
        }
        var view = new VisionView(state, mobs, items, _playSlide,
            _bagFullSeenAt != null || _freeNow == 0, death, _popupClose, _mapFix, ReadSkills(frame, now), _leafy,
            ScreenInventory.Open(frame), bars.HpNow, bars.HpMost, _input?.HeldBackLately == true, ScreenBuffRow.Read(frame));
        int deaths = Vision.Deaths;
        string? stopReason = null;
        lock (_botGate)
        {
            if (_input == null)
                return;
            Vision.OnRoad = _sellTrip != SellTrip.None;
            foreach (var action in Vision.Tick(view))
            {
                if (action is StopAction stop)
                {
                    stopReason = stop.Reason;
                    break;
                }
                if (action is NoteAction note)
                {
                    if (_notes.ShouldWrite(note.Text, now))
                    {
                        // The mob count kept with its screen a few times (to look at what the bot saw).
                        // An item not taken: its screen kept a few times (what lay there, where the character stood).
                        if (note.Text.StartsWith("👁 Eşya", StringComparison.Ordinal) && note.Text.Contains("alınamadı") && _pickFailKept < 8)
                        {
                            _pickFailKept++;
                            _framesKept--; // not counted with the wrong readings
                            if (KeepFrame(frame, "esya-alinamadi") is { } failShot)
                                _log(note.Text + $" (ekran: {failShot})");
                            else
                            {
                                _framesKept++;
                                _log(note.Text);
                            }
                        }
                        else if (note.Text.StartsWith("🔎") && _censusKept < 15 && SaveCensus(frame) is string file)
                        {
                            _censusKept++;
                            _log(note.Text + $" (ekran: {file})");
                        }
                        else
                            _log(note.Text);
                    }
                    continue;
                }
                if (action is ShotAction shot)
                {
                    KeepWindowShot(frame, shot.Name);
                    continue;
                }
                if (action is KeyTapAction { Again: false } tap)
                    PotionKeyPressed(tap.Key, profile);
                _input.Enqueue(action);
            }
        }
        // Told before the counts of before an update are put back (KeepRunTick): those deaths aren't new (2026-12-09
        // 23:24: "öldü" sent on Telegram right after an update, the two deaths of before counted again).
        if (Vision.Deaths > deaths)
            Notify($"💀 Karakter öldü (bu oturumda {Vision.Deaths}. ölüm).\nBot dirilip can dolunca farma kendisi dönecek; bir şey yapmana gerek yok." + Hint("Ekranı görmek için: /ekran"));
        if (Vision.TakeBackInTown())
            BackUpInTown(now);
        StartBagIfDue(now, profile, bars.Hp);
        if (BotRunning)
        {
            KeepRunTick(now);
            FeedObstacles(now, Vision);
            StartHomeTripIfDue(now, Vision);
            GoToAreaIfDue(now, Vision);
            VisionStuckTick(now);
            VisionPotionsOutTick(now);
        }
        // A stop asked in a fight (Telegram, the goal, "all bots"): once the fight is over (a minute at most).
        bool userAsked = false;
        if (stopReason == null && _stopAfterFight is { } later
            && (Vision.Dead || !Vision.InFight || _clock.Elapsed - _stopAfterFightAt >= StopAfterFightMost))
        {
            stopReason = later;
            userAsked = true;
        }
        stopReason ??= _visionStop;
        if (stopReason != null)
        {
            _visionStop = null;
            StopBot(stopReason);
            BotStopped?.Invoke(stopReason);
            if (userAsked)
                _log("⏹ Dövüş bitti; bot durduruldu.");
            else
                Notify("⏹ Bot durdu: " + stopReason + (_lastSummary is { } summary ? "\n📊 " + summary : "") + Hint("Yeniden başlatmak için: /basla"));
        }
    }
}
