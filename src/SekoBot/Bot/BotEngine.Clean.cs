using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Bag full: instead of stopping, throw away the items ticked "At" in the item list. The brain
/// first fights what attacks us and walks to a quiet spot (<see cref="Brain.WantsClean"/>); then,
/// while the brain waits, <see cref="BagCleaner"/> opens the inventory and throws the items. After
/// that the brain carries on and walks back to the saved area. Attacked meanwhile: the inventory is
/// closed, the attackers fought, and it starts again. When nothing can be thrown or sold the bot carries on killing.
/// </summary>
internal sealed partial class BotEngine
{
    private const int CleanTriesMax = 5;
    /// <summary>Throwing starts with this many free slots left (not only when the bag is full).</summary>
    internal const int CleanAtFreeSlots = 2;
    private readonly BagCleaner _cleaner;
    private BagLayout? _bagLayout;
    private int _cleanTries;
    /// <summary>Throwing failed again and again (its clicks didn't take: seen 2026-11-29, a VMware window holding the mouse;
    /// the bag's second page never opened): the items are taken to the market NPC instead (sold there).</summary>
    private bool _sellInstead;
    /// <summary>The "clicks don't take" warning went to Telegram (once until something works again).</summary>
    private bool _clicksWarned;
    /// <summary>Failed throws in a row before the bot goes to sell instead (and warns).</summary>
    internal const int ThrowFailsBeforeSelling = 2;

    /// <summary>Whether a full bag holds an item ticked "At" (so throwing can free a slot).</summary>
    private bool CanThrow(WorldSnapshot world, BotProfile profile) =>
        profile.ThrowWhenInventoryFull && (HasThrowables(world, profile) || CanSellNear(world, profile));

    /// <summary>For the brain's breaks: something to throw away now (the bag read last).</summary>
    /// <summary>What came into the bag and was thrown away during this run (window and tur-esyalari.txt).</summary>
    private readonly SessionItems _sessionItems = new();
    public SessionItems SessionItems => _sessionItems;
    /// <summary>What came in today, for the day's summary.</summary>
    internal DayItems DayItems { get; } = new(DayItems.FilePath);

    /// <summary>A break empties the bag only with this many items to throw (or a tight bag): not for one or two
    /// (seen: the bot stepping aside for 1 item, then again a minute later).</summary>
    internal const int ThrowInBreakFrom = 5;
    private int ThrowCount(WorldSnapshot world, BotProfile profile) =>
        profile.NavigateMode ? (world.Progress?.Inventory ?? []).Count(i => ShouldThrow(i, profile, BotPicked)) : 0;

    private bool JunkInBag() => World?.SellLoot != true /* sold instead, every yang counts */ && Profile.ThrowWhenInventoryFull && _world != null && World is { } world &&
                                ThrowCount(world, Profile) is var n && (n > 0 && BagTight(world) || n >= ThrowInBreakFrom);

    /// <summary>With the junk thrown this many slots are free: no trip to the market NPC (the user, 2026-12-19: "atılacaklar
    /// atılınca en az 10 yer kalıyor ise boşuna gitmesin satıcıya"). Fewer: off to sell, the junk sold there too.</summary>
    internal const int RoomWithoutTrip = 10;

    /// <summary>Throwing the junk is enough: room for <see cref="RoomWithoutTrip"/> and for a tall item afterwards.</summary>
    internal static bool ThrowingIsEnough(CharacterProgress progress, Func<InventoryItem, bool> junk)
    {
        var after = progress with { Inventory = [.. progress.Inventory.Where(i => !junk(i))] };
        return after.Inventory.Count < progress.Inventory.Count && after.FreeSlots() >= RoomWithoutTrip && after.TallSpace() != false;
    }

    private bool ThrowingIsEnough(WorldSnapshot world, BotProfile profile)
    {
        var picked = BotPicked;
        return !world.SellLoot && profile.ThrowWhenInventoryFull && profile.NavigateMode && world.Progress is { } progress &&
               ThrowingIsEnough(progress, i => ShouldThrow(i, profile, picked));
    }

    /// <summary>"Şimdi at" was pressed with something to sell: sold after throwing, also with room in the bag.</summary>
    private bool _sellAsked;

    /// <summary>Full, nearly full, or no room for a tall item (as when emptying starts).</summary>
    private static bool BagTight(WorldSnapshot world) =>
        world.Progress?.FreeSlots() is int free && (free <= CleanAtFreeSlots || world.Progress.TallSpace() == false);

    private bool HasThrowables(WorldSnapshot world, BotProfile profile) =>
        profile.NavigateMode && (world.Progress?.Inventory ?? []).Any(i => ShouldThrow(i, profile, BotPicked));

    /// <summary>The bag items the bot picked up itself (kept across restarts, per character).</summary>
    private readonly PickedItems _pickedItems = new();
    private TimeSpan _pickedSavedAt;
    private TimeSpan? _bagBonusesAt;
    /// <summary>The bonus items told about (slot, item), so each is told once.</summary>
    private readonly Dictionary<(int Slot, int Vnum), TimeSpan> _bonusTold = [];
    /// <summary>Items just picked up to see their bonuses, waiting for them to show (slot, item → since).</summary>
    private readonly Dictionary<(int Slot, int Vnum), TimeSpan> _bonusLooks = [];

    private IReadOnlySet<(int Slot, int Vnum)> BotPicked
    {
        get { lock (_pickedItems) return new HashSet<(int, int)>(_pickedItems.Picked); }
    }

    /// <summary>Everything in the bag the bot picked up itself, wanted or not (for selling).</summary>
    private readonly PickedItems _lootedItems = new("bot-topladi-");

    private IReadOnlySet<(int Slot, int Vnum)> BotLooted
    {
        get { lock (_pickedItems) return new HashSet<(int, int)>(_lootedItems.Picked); }
    }

    /// <summary>On the perception thread: notes what came into the bag, saves it now and then.</summary>
    private void TrackPicked(WorldSnapshot world, TimeSpan now)
    {
        if (world.Progress is not { Inventory.Count: > 0 } progress)
            return;
        lock (_pickedItems)
        {
            _pickedItems.UseCharacter(_world?.CharacterName ?? "");
            var profile = Profile;
            // Wanted when it came in (yang, potions, dear equipment or good bonuses, "Topla", an event's reward): never junk.
            _pickedItems.Update(progress.Inventory, BotRunning, item => KeepPicked(item, profile));
            // Told which press of the pickup key took it, to see where unwanted items still come from.
            foreach (var item in _pickedItems.CameIn)
                // A potion bought from the merchant (or taken along) stays in the bag: never thrown.
                if (!KeepPicked(item, profile) && !IdlePotion(new GroundItem(0, default, item.Vnum), profile))
                    _log(WantedLoot(new GroundItem(0, default, item.Vnum), profile)
                        ? $"🔍 Efsununa bakmak için alındı: {ItemBook.NameOf(item.Vnum)}; istenen efsun yoksa elden çıkarılacak."
                        : world.SellLoot && WorthSelling(item.Vnum, profile)
                        ? $"💰 Satmak için alındı: {ItemBook.NameOf(item.Vnum)} ({ItemBook.Get(item.Vnum)?.Sell:N0} yang)."
                        : $"🗑 İstenmeyen eşya alındı: {ItemBook.NameOf(item.Vnum)} (toplama tuşu: {_brain.LastPickupWhy}" +
                          (_brain.LastPickupScene.Length > 0 ? $"; Z anında {_brain.LastPickupScene}" : "") + "); sakin bir yerde atılacak.");
            _lootedItems.UseCharacter(_world?.CharacterName ?? "");
            _lootedItems.Update(progress.Inventory, BotRunning, (Func<InventoryItem, bool>?)null);
            foreach (var (vnum, count) in _pickedItems.Gained)
            {
                _sessionItems.Picked(vnum, count);
                DayItems.Note(_world?.CharacterName ?? "", vnum, count, DateTime.Now);
            }
            _sessionItems.Save();
            DayItems.Save(DateTime.Now);
            // What the character carries teaches the bonus book too (not only the shops).
            string me = _world?.CharacterName ?? "";
            if (me.Length > 0 && (_bagBonusesAt is not { } last || now - last > TimeSpan.FromSeconds(10)))
            {
                _bagBonusesAt = now;
                foreach (var item in progress.Inventory)
                    BonusBook.Shared.LearnBag(me, item);
            }
            // Told when its bonus is first seen on an item the bot picked up (the game fills the bonuses a
            // moment after the item comes in: not at once, seen).
            var looted = _lootedItems.Picked;
            // Gone from the bag a while (thrown, dropped, sold; not one bad read): picked up again it is told again.
            foreach (var i in progress.Inventory)
                if (_bonusTold.ContainsKey((i.Slot, i.Vnum)))
                    _bonusTold[(i.Slot, i.Vnum)] = now;
            foreach (var gone in _bonusTold.Where(kv => now - kv.Value > TimeSpan.FromSeconds(5)).Select(kv => kv.Key).ToList())
                _bonusTold.Remove(gone);
            foreach (var came in _lootedItems.CameIn)
            {
                _bonusTold.Remove((came.Slot, came.Vnum)); // just picked up (again): a new one to tell
                // Picked up for its bonuses (not for its price, not as wanted anyway): looked at once its bonuses are in.
                if (Loot.KindOf(came.Vnum) == LootKind.Equipment && !profile.LootEquipment && !AlwaysLoot(came.Vnum, profile)
                    && !(profile.LootEquipmentMinGold > 0 && ItemBook.Get(came.Vnum)?.Sell >= profile.LootEquipmentMinGold))
                    _bonusLooks[(came.Slot, came.Vnum)] = now;
            }
            foreach (var ((slot, vnum), since) in _bonusLooks.ToList())
            {
                var inBag = progress.Inventory.FirstOrDefault(i => i.Slot == slot && i.Vnum == vnum);
                if (inBag.Vnum == 0)
                {
                    _bonusLooks.Remove((slot, vnum)); // gone before it was looked at
                    continue;
                }
                // The game fills the bonuses a moment after the item comes in.
                if (now - since < TimeSpan.FromSeconds(3) && inBag.Bonuses == null)
                    continue;
                _bonusLooks.Remove((slot, vnum));
                // Only counted (what each item brings, for the user to see); nothing is left on the ground for it.
                Trials.Record(vnum, GoodBonus(inBag, profile));
            }
            foreach (var item in progress.Inventory.Where(i => looted.Contains((i.Slot, i.Vnum))).ToList())
                if (Loot.KindOf(item.Vnum) == LootKind.Equipment && GoodBonus(item, profile) && _bonusTold.TryAdd((item.Slot, item.Vnum), now))
                {
                    // The bonuses asked for are marked ✔ (the others are told too: they make its worth).
                    var wanted = profile.LootBonuses;
                    string bonuses = string.Join(", ", (item.Bonuses ?? []).Where(b => b.Type > 0).Select(b =>
                        ItemBonuses.Describe([b]) + (wanted.Any(w => ItemBonuses.Same(w.Type, b.Type) && b.Value >= w.Min && w.Applies(item.Vnum)) ? " ✔" : "")));
                    string text = $"⭐ Efsunlu eşya alındı: {ItemBook.NameOf(item.Vnum)} — {bonuses}";
                    _log(text);
                    if (profile.NotifyBonusItems)
                        Notify(text);
                }
            // A bonus asked for, once seen on an item (also after it came in: the game fills its bonuses a
            // moment later), keeps it for good: never thrown, never sold (seen: an EXP +6 necklace thrown).
            foreach (var item in progress.Inventory)
            {
                if (item.Slot < CharacterProgress.FirstBagSlot)
                    continue;
                if (GoodBonus(item, profile) || AlwaysLoot(item.Vnum, profile) || Array.IndexOf(Loot.AllEventItems, item.Vnum) >= 0)
                {
                    _pickedItems.Forget(item.Slot, item.Vnum);
                    _lootedItems.Forget(item.Slot, item.Vnum);
                }
                else if (KeepPicked(item, profile))
                    _pickedItems.Forget(item.Slot, item.Vnum); // wanted (its price…): not junk
            }
            if (_pickedItems.Changed && now - _pickedSavedAt > TimeSpan.FromSeconds(5))
            {
                _pickedSavedAt = now;
                _pickedItems.Save();
            }
            if (_lootedItems.Changed && now - _pickedSavedAt > TimeSpan.FromSeconds(5))
            {
                _pickedSavedAt = now;
                _lootedItems.Save();
            }
        }
    }

    /// <summary>
    /// Whether to throw this bag item away: ticked "At"; or something the bot picked up that the
    /// loot choices leave out (other things with "Diğer" off; never potions); or — when weapons and armour are only
    /// picked up from a price on (Silah / zırh off, "≥" set) — a weapon or armour worth less than
    /// that the bot picked up itself (<paramref name="botPicked"/>; the user's own things stay, also
    /// after a restart; not known: nothing is thrown this way). Ticked "Topla" or on the
    /// "always pick up" names: kept. Price unknown (or 0, often a special item): kept. Worn: kept.
    /// </summary>
    internal static bool ShouldThrow(InventoryItem item, BotProfile profile, IReadOnlySet<(int Slot, int Vnum)>? botPicked)
    {
        // An event's reward (any event seen, also over or coming, also ticked "At"): never thrown.
        if (item.Slot < CharacterProgress.FirstBagSlot || AlwaysLoot(item.Vnum, profile) || Array.IndexOf(Loot.AllEventItems, item.Vnum) >= 0)
            return false;
        if (profile.LootThrow.Contains(item.Vnum))
            return true;
        if (botPicked == null || !botPicked.Contains((item.Slot, item.Vnum)) || GivenItem(item.Vnum))
            return false;
        // The pickup key takes the closest item, so something unwanted can come along with a wanted
        // one: what the bot picked that the loot choices don't want goes again (not yang; a
        // weapon / armour of unknown price stays, it may be special).
        var kind = Loot.KindOf(item.Vnum);
        if (kind == LootKind.Equipment)
            return !profile.LootEquipment && !GoodBonus(item, profile) &&
                   (profile.LootEquipmentMinGold > 0 || profile.LootBonuses.Count > 0) &&
                   ItemBook.Get(item.Vnum) is { Gold: > 0 } info &&
                   (profile.LootEquipmentMinGold == 0 || info.Sell < profile.LootEquipmentMinGold);
        return kind switch
        {
            // Never a potion: bought ones join the stack that began with one picked up, the whole of it would go.
            LootKind.Potion => false,
            LootKind.Other => !profile.LootOther && ItemBook.Get(item.Vnum) != null,
            _ => false,
        };
    }

    /// <summary>One line for the window: free slots, room for a tall item, how many items would be thrown.</summary>
    public string BagSummary()
    {
        var progress = World?.Progress;
        if (progress?.FreeSlots() is not int free)
            return "Çanta okunamadı (oyun bağlı değil ya da yükleniyor).";
        int toThrow = progress.Inventory.Count(i => ShouldThrow(i, Profile, BotPicked));
        return $"Çanta: {free} boş yer  ·  zırh / uzun silah {(progress.TallSpace() == false ? "SIĞMIYOR" : "sığar")}  ·  atılacak {toThrow} eşya" +
               (_cleaner.Active || _brain.WantsClean ? "  ·  şimdi atılıyor" : "");
    }

    /// <summary>"🗑 Şimdi at": throw the items ticked "At" now, without waiting for the bag to fill.</summary>
    public string CleanNow()
    {
        var world = World;
        if (!BotRunning)
            return "Önce botu başlat; atma bot çalışırken yapılır.";
        bool sell = world != null && CanSellNear(world, Profile);
        if (world == null || !sell && !HasThrowables(world, Profile))
            return "Çantada atılacak ya da satılacak eşya yok (atılacak: 'At' işaretli ya da botun istemeden aldığı; satılacak: sadece fiyatı için alınan efsunsuz silah / zırh)." +
                   (world != null && Profile.SellToNpc && NearShop(world) == null ? " (Yakında bilinen market NPC'si de yok.)" : "");
        lock (_botGate)
        {
            if (_cleaner.Active || _brain.WantsClean)
                return "Eşyalar zaten atılıyor.";
            _cleanTries = 0;
            _brain.WantsClean = true;
            _sellAsked = sell;
        }
        return HasThrowables(world, Profile)
            ? "Atılacak eşyalar atılacak" + (sell ? ", sonra fiyatı için alınanlar market NPC'sine satılacak" : "") + ": önce moblardan uzak, sakin bir yere geçiliyor."
            : "Fiyatı için alınan eşyalar market NPC'sine götürülüyor: önce moblardan uzak, sakin bir yere geçiliyor.";
    }

    /// <summary>
    /// Throwing failed again: told on Telegram once (the clicks may be going elsewhere), and the items are taken to the
    /// market NPC instead when one is known — the bag isn't left to fill up with the bot still walking to every drop.
    /// </summary>
    private void ThrowKeepsFailing()
    {
        if (_cleanTries < ThrowFailsBeforeSelling || World is not { } w)
            return;
        int? free = w.Progress?.FreeSlots();
        if (!_clicksWarned)
        {
            _clicksWarned = true;
            string text = $"⚠ {CharacterName}: eşya {_cleanTries} kez atılamadı ({_cleaner.Problem ?? "bilinmeyen neden"}); çantada {free?.ToString() ?? "?"} boş yer var. " +
                          "Oyuna fareyle tıklanamıyor olabilir: başka bir pencere (ör. VMware) fareyi tutuyor olabilir.";
            _log(text);
            Notify(text);
        }
        if (!_sellInstead && Profile.SellToNpc && NearShop(w) != null)
        {
            _sellInstead = true;
            lock (_botGate)
            {
                _brain.WantsClean = true;
                _sellAsked = true;
            }
            _log("💰 Eşyalar atılamıyor; market NPC'sine satılmaya götürülecek.");
        }
    }

    /// <summary>The bag is full: throw items away when possible. False when the bot should stop instead.</summary>
    private bool StartCleaning(WorldSnapshot world, BotProfile profile)
    {
        lock (_botGate)
        {
            if (_cleaner.Active || _brain.WantsClean)
                return true;
            if (_cleanTries >= CleanTriesMax || !CanThrow(world, profile))
                return false;
            _brain.WantsClean = true;
        }
        int count = (world.Progress?.Inventory ?? []).Count(i => ShouldThrow(i, profile, BotPicked));
        _log("Envanterde yer azaldı (zırh ya da uzun silah sığmıyor olabilir); " + (count > 0
            ? $"çantada atılacak {count} eşya var ('At' işaretli ya da botun yanlışlıkla aldığı istenmeyen eşya). Sakin bir yerde atılacak."
            : "atılacak eşya yok, satılacaklar için sakin bir yere geçiliyor."));
        return true;
    }

    private string _turnWaitTold = "";

    /// <summary>
    /// The turn to use the screen and mouse (see <see cref="FrontTurn"/>): taken, or another SekoBot has
    /// it — then this one waits (told once) where it is.
    /// </summary>
    private bool TakeTurn()
    {
        if (FrontTurn.Shared.TryTake(_world?.CharacterName is { Length: > 0 } me ? me : "başka bir PARDUS"))
        {
            _turnWaitTold = "";
            return true;
        }
        string who = FrontTurn.Shared.Holder();
        if (_turnWaitTold != who)
        {
            _turnWaitTold = who;
            _log($"⏳ {(who.Length > 0 ? who : "Başka bir bot")} şu an envanter / satış işlemi yapıyor; sıra bekleniyor (işlemler karışmasın).");
        }
        return false;
    }

    /// <summary>The turn is let go (the bag emptied, the trip over, the message sent).</summary>
    private void LetGoTurn()
    {
        if (!_cleaner.Active && !_refill.Active && !_points.Active && !_selling && !_whisper.Active)
            FrontTurn.Shared.LetGo();
    }

    /// <summary>While waiting for the turn: still fight what attacks (the brain), else stand.</summary>
    private static IReadOnlyList<BotAction>? WaitingForTurn(GameState state) =>
        state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe) ? null : [];

    // ── The game's trade warning ("Tamam"), over the bag while throwing (2026-12-19; see ScreenNotice) ──
    private Task<Point?>? _noticeReading;
    private DateTime _noticeLookAt, _noticeLookUntil, _noticeReadFrom;
    private int _noticeClicks;
    internal static readonly TimeSpan NoticeEvery = TimeSpan.FromSeconds(2), NoticeAfter = TimeSpan.FromSeconds(20), NoticeFresh = TimeSpan.FromSeconds(3);

    /// <summary>On the looking thread: while items are thrown (and a while after, cut short) the middle of the screen is read now and then.</summary>
    private void LookForNotice(Frame frame)
    {
        var now = DateTime.Now;
        if (_cleaner.Active)
            _noticeLookUntil = now + NoticeAfter;
        if (!frame.HasPixels || now > _noticeLookUntil || now < _noticeLookAt || _noticeReading != null || ScreenNotice.Cut(frame) is not { } piece)
            return;
        _noticeLookAt = now + NoticeEvery;
        _noticeReadFrom = now;
        _noticeReading = Task.Run(() => ScreenNotice.Read(piece));
    }

    /// <summary>The warning was read on the screen: its "Tamam" clicked, the throwing begun again after it. Null: not there.</summary>
    private IReadOnlyList<BotAction>? NoticeTick(GameState state)
    {
        if (_noticeReading is not { IsCompleted: true } read)
            return null;
        _noticeReading = null;
        if (!read.IsCompletedSuccessfully || read.Result is not Point ok)
        {
            _ = read.Exception; // seen: the reader busy; looked at again in a moment
            _noticeClicks = 0;
            return null;
        }
        if (DateTime.Now - _noticeReadFrom > NoticeFresh)
            return null; // an old picture: looked at again
        _noticeLookUntil = DateTime.Now + NoticeAfter;
        if (_noticeClicks++ == 0)
            _log("⚠ Oyunun ticaret uyarısı açıldı; \"Tamam\" ile kapatılıyor.");
        else if (_noticeClicks == 5)
        {
            string text = $"⚠ {CharacterName}: oyunun ticaret uyarısı \"Tamam\" ile kapanmıyor; bakman gerekebilir.";
            _log(text);
            Notify(text);
        }
        _cleaner.Again(state.Time + TimeSpan.FromSeconds(1.5));
        return [new ClickAction(ok, Slow: true)];
    }

    /// <summary>The inventory as drawn, read only while throwing (on the perception thread).</summary>
    private void ReadBagForCleaning()
    {
        _bagLayout = _cleaner.Active || _refill.Active || _brain.ReadyToClean || _tidying || DateTime.Now < _leftoverCheckUntil ? _world?.ReadBagLayout() : null;
        _quickRects = _refill.Active ? _world?.ReadQuickSlotRects() : null;
        LookAtPoints();
    }

    // ── The screen left clean before the turn goes to another bot ──
    // (seen: the last item's "throw it away?" left open when the next bot took over, the bot fighting on under it)
    private bool _tidying;
    private DateTime _tidyUntil, _tidyClearSince, _tidyActedAt;
    private int _tidyClosed;
    /// <summary>At most this long looking for windows left open; the screen clean this long: done.</summary>
    internal static readonly TimeSpan TidyFor = TimeSpan.FromSeconds(8), TidyClearFor = TimeSpan.FromSeconds(1);

    /// <summary>The work with the mouse is over: before the turn is let go, nothing of it may stay on the screen.</summary>
    private void StartTidy()
    {
        _tidying = true;
        _tidyUntil = DateTime.Now + TidyFor;
        _tidyClearSince = DateTime.MinValue;
        _tidyActedAt = DateTime.MinValue;
        _tidyClosed = 0;
    }

    /// <summary>What is still open of a bag emptying / a sale: a question, the bag (with an item's menu), a shop.</summary>
    internal static bool LeftOpen(BagLayout bag) => bag.Confirm != null || bag.OtherConfirm != null || bag.Open || bag.NpcShop > 0;

    /// <summary>The key that closes the next thing left open (a question or a shop first, then the bag).</summary>
    /// <summary>
    /// What closes the next thing left open. The "throw it away?" question (and, at a shop, "sell it?") is answered
    /// "Evet": Esc doesn't close it since the game's update (seen 2026-11-20: tried 4 times, open for 20 s), and it
    /// was asked for an item the bot meant to throw / sell anyway. Any other question and a shop: Esc; the bag: its key.
    /// </summary>
    internal static BotAction TidyAction(BagLayout bag, BotProfile p, bool selling = false, Func<BagLayout?>? readBagNow = null)
    {
        if (bag.Confirm is Point yes)
            return BagCleaner.DropConfirmation(yes, bag.ConfirmBounds, readBagNow);
        // After a sale the question can be left with the shop gone too: "Evet" as well (Esc doesn't close it).
        if (selling && bag.OtherConfirm is Point sellYes)
            return BagCleaner.SaleConfirmation(sellYes, bag, readBagNow, shopOpen: false);
        bool escape = bag.OtherConfirm != null || bag.NpcShop > 0;
        return new KeyTapAction(escape ? p.Keys.CloseWindow : p.Keys.Inventory)
        {
            StillWanted = readBagNow == null ? null : () => readBagNow() is { Confirm: null } live
                && live.OtherConfirm == bag.OtherConfirm && live.NpcShop == bag.NpcShop && (escape || live.Open)
        };
    }

    /// <summary>One look while tidying: a key that closes what is left, nothing (waiting), or null when done.</summary>
    private IReadOnlyList<BotAction>? TidyTick(GameState state, BotProfile p)
    {
        var now = DateTime.Now;
        var bag = _bagLayout;
        if (now > _tidyUntil)
        {
            EndTidy(clean: false);
            return null;
        }
        if (bag == null || !LeftOpen(bag))
        {
            if (_tidyClearSince == DateTime.MinValue)
                _tidyClearSince = now;
            if (now - _tidyClearSince >= TidyClearFor)
            {
                EndTidy(clean: true);
                return null;
            }
            return state.Attackers.Count > 0 ? null : [];
        }
        _tidyClearSince = DateTime.MinValue;
        if (now - _tidyActedAt < TimeSpan.FromMilliseconds(1200))
            return [];
        _tidyActedAt = now;
        _tidyClosed++;
        return [TidyAction(bag, p, readBagNow: ReadBagNow)];
    }

    private void EndTidy(bool clean)
    {
        _tidying = false;
        ShrinkAfterWork();
        if (_tidyClosed > 0)
            _log(clean ? "Ekranda açık kalan pencere kapatıldı; ekran temiz, sıra diğer botlara bırakıldı."
                       : "Ekranda açık kalan pencere kapatılamadı; sıra yine de bırakıldı.");
        LetGoTurn();
    }

    /// <summary>After throwing was cut short (a mob attacked): a while of looking for a question or the bag left open.</summary>
    private DateTime _leftoverCheckUntil = DateTime.MinValue;
    private DateTime _leftoverClosedAt = DateTime.MinValue;

    /// <summary>
    /// Inside <see cref="_botGate"/>: the actions for this tick while items are thrown away, or null
    /// when the brain should tick as usual.
    /// </summary>
    private IReadOnlyList<BotAction>? CleanTick(GameState state, BotProfile p)
    {
        if (!_cleaner.Active && _tidying && TidyTick(state, p) is { } tidy)
            return tidy;
        if (!_cleaner.Active)
        {
            // Cut short a moment ago: the throw question (or the bag) may still be showing — closed, then fight on.
            if (DateTime.Now < _leftoverCheckUntil && _bagLayout is { } left && DateTime.Now - _leftoverClosedAt > TimeSpan.FromSeconds(1.2))
            {
                if (left.Confirm != null || left.OtherConfirm != null)
                {
                    _leftoverClosedAt = DateTime.Now;
                    _log(left.Confirm != null ? "Atma sorusu açık kalmış; 'Evet' ile kapatılıyor (eşya zaten atılacaktı)." : "Açık kalan soru kapatılıyor.");
                    return [TidyAction(left, p, readBagNow: ReadBagNow)];
                }
                if (left.Open)
                {
                    _leftoverClosedAt = DateTime.Now;
                    return [TidyAction(left, p, readBagNow: ReadBagNow)];
                }
            }
            if (!_brain.WantsClean || !_brain.ReadyToClean)
            {
                // Potions running low: a trip to the market for them (one bot at a time with the screen).
                if (PotionTripDue(state, p) && TakeTurn() && TryStartSellTrip(p) is { } potionTrip)
                    return potionTrip;
                return null;
            }
            // Nothing left to throw and room in the bag again (seen: the junk thrown, cut short by an attack, then off
            // to sell 5 items 215 m away with 33 slots free): no trip — only a (nearly) full bag or "Şimdi at" sends one.
            if (World is { } roomy && !HasThrowables(roomy, p) && !BagTight(roomy) && !_sellAsked)
            {
                _brain.WantsClean = false;
                _log($"Çantada yer var ({roomy.Progress?.FreeSlots()} boş); satmaya gidilmiyor, avlanmaya devam.");
                StartTidy();
                return null;
            }
            // One bot at a time: another one emptying its bag or selling is waited for.
            if (!TakeTurn())
                return WaitingForTurn(state);
            // A full bag that throwing won't make room in: off to the market NPC, the junk sold there too (no stop to throw
            // first). Throwing is enough, or no sale (no NPC near, nothing to sell, a trip just failed): thrown here.
            if ((_sellInstead || World is not { } w || !HasThrowables(w, p) || BagTight(w) && !ThrowingIsEnough(w, p) || _sellAsked) && TryStartSellTrip(p) is { } letGo)
                return letGo;
            // A small game cuts the bag off: made big for the work first (a moment for its screens to settle).
            if (GrowForWork())
                return [];
            _cleaner.Start(state.Time);
            _log("Sakin bir yerdeyiz; envanter açılıp 'At' işaretli eşyalar atılıyor.");
        }
        var picked = BotPicked;
        // The bag as read (with the bonuses), for each slot shown in the window.
        var full = (World?.Progress?.Inventory ?? []).Where(i => i.Slot >= CharacterProgress.FirstBagSlot)
            .GroupBy(i => (i.Slot, i.Vnum)).ToDictionary(g => g.Key, g => g.First());
        IReadOnlyList<BotAction> actions = state.Dead || state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe)
            ? AbortCleaning(p)
            : _cleaner.Tick(state.Time, _bagLayout, i => ShouldThrow(full.GetValueOrDefault((i.Slot, i.Vnum), new InventoryItem(i.Slot, i.Vnum, i.Count)), p, picked), p, new Size(state.Width, state.Height));
        foreach (var (vnum, count) in _cleaner.ThrownItems)
        {
            _sessionItems.Thrown(vnum, count);
            DayItems.Note(_world?.CharacterName ?? "", vnum, -count, DateTime.Now);
        }
        _cleaner.ThrownItems.Clear();
        _sessionItems.Save();
        if (!_cleaner.Active)
            CleaningDone();
        return actions;
    }

    private IReadOnlyList<BotAction> AbortCleaning(BotProfile p)
    {
        _leftoverCheckUntil = DateTime.Now + TimeSpan.FromSeconds(12);
        _leftoverClosedAt = DateTime.Now;
        return _cleaner.Abort(_bagLayout, p, "saldırı geldi");
    }

    /// <summary>Where items were last thrown away, and until when that spot is kept away from.</summary>
    private Vec3? _dumpAt;
    private TimeSpan _dumpUntil;
    internal static readonly TimeSpan DumpAvoidFor = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Items thrown away, each known by its ground id (2026-12-20: Aslan Plaka Zırh picked for its bonuses, thrown,
    /// and picked again 65–85 s later, once the pile was no longer kept away from — 9 times in 10 minutes). The ids are taken
    /// in the first seconds after the throw (those of the thrown kinds lying here); a new drop of the same kind isn't one.
    /// </summary>
    internal sealed class ThrownPile(Vec3 at, IEnumerable<int> vnums, TimeSpan thrownAt)
    {
        public Vec3 At { get; } = at;
        public HashSet<int> Vnums { get; } = [.. vnums];
        public TimeSpan ThrownAt { get; } = thrownAt;
        public HashSet<long> Ids { get; } = [];
    }
    private readonly List<ThrownPile> _thrownPiles = [];
    /// <summary>Thrown items are known this long (they are gone from the ground before that).</summary>
    internal static readonly TimeSpan ThrownKnownFor = TimeSpan.FromMinutes(10);
    /// <summary>The ids of the thrown items are taken this long after the throw, within <see cref="ThrownPileRange"/>.</summary>
    internal static readonly TimeSpan ThrownIdsWithin = TimeSpan.FromSeconds(6);
    internal const double ThrownPileRange = 500;

    /// <summary>The drops thrown away by us marked (<see cref="GroundItem.Thrown"/>); the piles' ids learned meanwhile.</summary>
    internal static WorldSnapshot MarkThrown(WorldSnapshot world, List<ThrownPile> piles, TimeSpan now)
    {
        piles.RemoveAll(p => now - p.ThrownAt > ThrownKnownFor);
        if (piles.Count == 0 || world.Drops is not { Count: > 0 } drops)
            return world;
        foreach (var pile in piles.Where(p => now - p.ThrownAt <= ThrownIdsWithin))
            foreach (var d in drops.Where(d => pile.Vnums.Contains(d.Vnum) && d.Position.DistanceXY(pile.At) <= ThrownPileRange))
                pile.Ids.Add(d.Id);
        // The number alone isn't enough: the game gives it to a new item later.
        bool Ours(GroundItem d) => piles.Any(p => p.Ids.Contains(d.Id) && p.Vnums.Contains(d.Vnum) && d.Position.DistanceXY(p.At) <= ThrownPileRange);
        if (!drops.Any(Ours))
            return world;
        return world with { Drops = [.. drops.Select(d => Ours(d) ? d with { Thrown = true } : d)] };
    }

    private Vec3? DumpSpot(TimeSpan now) => _dumpAt is Vec3 at && now < _dumpUntil ? at : null;

    private void CleaningDone()
    {
        if (_cleaner.Problem == "saldırı geldi" && ++_cleanTries < CleanTriesMax)
        {
            _log("Eşya atarken saldırı geldi; envanter kapatıldı, önce savaşılıyor.");
            _brain.CleanInterrupted();
            // The turn stays until nothing is left open (a question of ours open under another bot's game: seen).
            StartTidy();
            return;
        }
        _brain.WantsClean = false;
        if (_cleaner.Thrown > 0)
        {
            _cleanTries = 0;
            _sellInstead = _clicksWarned = false;
            // The thrown items lie here: neither they nor the mobs around are gone for for a minute
            // (seen: the bot went straight back and picked junk from the pile).
            if (World?.Player is Vec3 here)
            {
                _dumpAt = here;
                _dumpUntil = _clock.Elapsed + DumpAvoidFor;
                if (!_cleaner.Selling && _cleaner.ThrownItems.Count > 0)
                    lock (_thrownPiles)
                        _thrownPiles.Add(new ThrownPile(here, _cleaner.ThrownItems.Select(t => t.Vnum), _clock.Elapsed));
            }
            _log($"🗑 {_cleaner.Thrown} eşya atıldı" + (_cleaner.Problem is { } p ? $" ({p})" : "") +
                 "; avlanmaya devam. Atılan yığının 10 m çevresine 1 dakika yaklaşılmıyor.");
            // Then off to sell what was picked for its price: only when the bag is still (nearly) full or
            // "Şimdi at" was pressed — not after throwing junk in a break.
            if (World is { } w && !HasThrowables(w, Profile) && (_sellAsked || BagTight(w)) && CanSellNear(w, Profile))
                _brain.WantsClean = true;
        }
        else
        {
            _cleanTries++;
            _log("Eşya atılamadı: " + (_cleaner.Problem ?? "bilinmeyen neden") + ".");
            ThrowKeepsFailing();
        }
        if (!_brain.WantsClean)
            StartTidy(); // the turn goes once nothing is left open on the screen
    }
}
