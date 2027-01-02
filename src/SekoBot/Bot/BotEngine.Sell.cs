using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// Bag full: sell instead of throwing away. The game shows "Sat" in an item's menu only next to a
/// market NPC, so the bot walks to one known on this map (<see cref="NpcBook"/>, learned by passing
/// it), clicks it (its shop opens), sells what it picked up itself and nobody asked for (item menu →
/// "Sat", "Evet" when asked), closes the windows and walks back to its place. Never sold: items ticked
/// "Topla" or on the "always pick up" names, items with a bonus of the bonus list, event, quest and
/// other special items, potions, yang and whatever the user put in the bag. When no NPC is known
/// here or the shop doesn't open, the items are thrown away as before.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>
    /// A market NPC further than this (world units, 1 km: the whole map) isn't walked to. The way there is found
    /// across the map (around mountains, slopes, rocks), so any known one on the map will do; the nearest first.
    /// </summary>
    internal const double SellTripRange = 100000;

    /// <summary>HP below this with mobs on us during a trip: the trip is given up to fight.</summary>
    internal const double SellAbortHp = 0.35;

    /// <summary>The trip given up (dead, or about to be): its task stops, the brain takes over at once.</summary>
    private void AbortSellTrip(string why)
    {
        if (_sellCts is not { IsCancellationRequested: false } cts)
            return;
        _log($"💰 Satış gezisi bırakıldı ({why}); bot kendisi dövüşüyor / diriliyor, satış biraz sonra yeniden denenecek.");
        cts.Cancel();
        _selling = false;
        _sellStage = "";
        _sellFailedAt = _clock.Elapsed;
        _sellFailsInRow++;
        LetGoTurn();
    }

    /// <summary>How long walking to <paramref name="to"/> may take: 3 minutes, and a minute more for every 100 m.</summary>
    internal static TimeSpan WalkLimit(Vec3 from, Vec3 to) => TimeSpan.FromMinutes(3 + from.DistanceXY(to) / 10000);
    /// <summary>After a trip that sold nothing (shop didn't open…): no new one this long.</summary>
    internal static readonly TimeSpan SellRetryAfter = TimeSpan.FromMinutes(10);

    private volatile bool _selling;
    private CancellationTokenSource? _sellCts;
    private TimeSpan? _sellFailedAt;
    private int _sellFailsInRow;

    /// <summary>After a failed trip: 10 minutes, doubled with every failure in a row (at most an hour).</summary>
    internal static TimeSpan SellWaitAfter(int failsInRow) =>
        TimeSpan.FromMinutes(Math.Min(60, SellRetryAfter.TotalMinutes * Math.Pow(2, Math.Max(0, failsInRow - 1))));
    private bool SellWaiting => _sellFailedAt is { } failed && _clock.Elapsed - failed < SellWaitAfter(_sellFailsInRow);
    private string _noNpcToldMap = "";

    /// <summary>The item types never sold (quest items, skill books, boxes, stones…).</summary>
    private static readonly HashSet<string> KeptTypes = ["ITEM_QUEST", "ITEM_SKILLBOOK", "ITEM_GIFTBOX", "ITEM_UNIQUE", "ITEM_METIN", "ITEM_POLYMORPH", "ITEM_TREASURE_BOX", "ITEM_TREASURE_KEY"];

    /// <summary>
    /// Whether to sell this bag item at a market NPC: a weapon or armour the bot picked up only for its
    /// price (weapons / armour not all picked up, "≥" set, worth that much in a shop) without a bonus of
    /// the bonus list. Never what was asked for (ticked "Topla", the "always pick up" names), event, quest
    /// and other special items, the user's own things. What is to be thrown (ticked "At", cheaper junk) is
    /// still thrown away, not sold.
    /// </summary>
    internal static bool ShouldSell(InventoryItem item, BotProfile profile, IReadOnlySet<(int Slot, int Vnum)>? botPicked)
    {
        if (item.Slot < CharacterProgress.FirstBagSlot || item.Vnum <= 1 || profile.LootEquipment || profile.LootEquipmentMinGold <= 0)
            return false;
        if (botPicked == null || !botPicked.Contains((item.Slot, item.Vnum)) || profile.LootThrow.Contains(item.Vnum))
            return false;
        if (AlwaysLoot(item.Vnum, profile) || Array.IndexOf(Loot.AllEventItems, item.Vnum) >= 0 || GoodBonus(item, profile))
            return false;
        if (Loot.KindOf(item.Vnum) != LootKind.Equipment || ItemBook.Get(item.Vnum) is not { Gold: > 0 } info || KeptTypes.Contains(info.Type))
            return false;
        return info.Sell >= profile.LootEquipmentMinGold;
    }

    /// <summary>Whether the bot sells such an item (without a bonus it looks for) at the NPC once it picked it up.</summary>
    internal static bool MaySellToNpc(int vnum, BotProfile profile) =>
        !profile.LootEquipment && profile.LootEquipmentMinGold > 0 && !profile.LootThrow.Contains(vnum) && !AlwaysLoot(vnum, profile) && Array.IndexOf(Loot.AllEventItems, vnum) < 0
        && Loot.KindOf(vnum) == LootKind.Equipment && ItemBook.Get(vnum) is { Gold: > 0 } info && !KeptTypes.Contains(info.Type) && info.Sell >= profile.LootEquipmentMinGold;

    /// <summary>The market NPC to sell at, within reach: one a walked way leads to first (no slope in
    /// between, see <see cref="WalkedPaths"/>), else the nearest.</summary>
    private NpcBook.Place? NearShop(WorldSnapshot world)
    {
        var near = NpcBook.Shared.On(world.MapName, world.Player).Where(n => new Vec3(n.X, n.Y, n.Z).DistanceXY(world.Player) <= SellTripRange).ToList();
        return near.FirstOrDefault(n => _walked.Way(world.MapName, world.Player, new Vec3(n.X, n.Y, n.Z)) is { } way &&
                                        way.Count >= 2 && way[^2].DistanceXY(new Vec3(n.X, n.Y, n.Z)) <= 500)
               ?? near.FirstOrDefault();
    }

    /// <summary>Something to sell and a market NPC near to sell it at (not right after a failed trip).</summary>
    private bool CanSellNear(WorldSnapshot world, BotProfile p)
    {
        if (!p.SellToNpc || SellWaiting || NearShop(world) == null)
            return false;
        var picked = BotLooted;
        return (world.Progress?.Inventory ?? []).Any(i => ShouldSell(i, p, picked));
    }

    /// <summary>
    /// Inside <see cref="_botGate"/>, when the bag is to be emptied: off to a market NPC instead of throwing,
    /// when one is known near on this map and there is something to sell. The keys to let go, or null.
    /// </summary>
    /// <param name="townVisit">Up in the town anyway: potions short of the target are a reason too.</param>
    private IReadOnlyList<BotAction>? TryStartSellTrip(BotProfile p, bool townVisit = false)
    {
        if (!p.SellToNpc && !p.BuyPotions || _selling || World is not { } world || SellWaiting)
            return null;
        var picked = BotLooted;
        int toSell = p.SellToNpc ? (world.Progress?.Inventory ?? []).Count(i => ShouldSell(i, p, picked)) : 0;
        // Potions running low: to the shop selling them (selling there too).
        bool potions = PotionsWorthTrip(world, p) && PotionShop(world) != null;
        // Going to sell anyway: to the shop with potions when any is short of the target (filled up there).
        bool topUp = p.BuyPotions && PotionNeeds(world, p, topUp: true).Count > 0 && CanPay(world, p);
        if (toSell == 0 && !potions && !(townVisit && topUp && PotionShop(world) != null))
            return null;
        var npc = (potions || topUp) && PotionShop(world) is { } potionShop ? potionShop : NearShop(world);
        if (npc == null)
        {
            if (_noNpcToldMap != world.MapName)
            {
                _noNpcToldMap = world.MapName;
                _log($"💰 {world.MapName} haritasında yakında bilinen market NPC'si yok; eşyalar atılıyor. (Karakter bir market NPC'sinin yanından bir kez geçerse yeri öğrenilir.)");
            }
            return null;
        }
        _selling = true;
        _taughtTold = null;
        _tripDropsTried.Clear();
        _sellAsked = false;
        _sellCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var token = _sellCts.Token;
        Background.Run(async () =>
        {
            string message;
            try { message = await SellTripAsync(npc, toSell, token); }
            catch (OperationCanceledException) { message = "💰 Satış durduruldu."; }
            catch (Exception ex) { message = "💰 Satış yapılamadı: " + ex.Message; }
            finally
            {
                _selling = false;
                _sellStage = "";
                LetGoTurn();
            }
            _log(message);
        }, "Satış yolculuğu");
        // Nothing held while walking there with the other keys.
        var actions = new List<BotAction> { new KeyUpAction(p.Keys.Attack) };
        foreach (var key in new[] { p.Keys.MoveForward, p.Keys.MoveBack, p.Keys.MoveLeft, p.Keys.MoveRight })
            actions.Add(new KeyUpAction(key));
        return actions;
    }

    private BagLayout? ReadBagNow()
    {
        lock (_worldGate)
            return _world?.ReadBagLayout();
    }

    private async Task<string> SellTripAsync(NpcBook.Place npc, int toSell, CancellationToken token)
    {
        var profile = Profile;
        var start = World!;
        var home = _botHome ?? start.Player;
        var at = new Vec3(npc.X, npc.Y, npc.Z);
        string name = NpcBook.Shops.GetValueOrDefault(npc.Vnum, "Market");
        _log(toSell > 0
            ? $"💰 Çantada satılacak {toSell} eşya var: {at.DistanceXY(start.Player) / 100:0} m ötedeki {name} NPC'sine gidiliyor."
            : $"🧪 İksir azaldı: {at.DistanceXY(start.Player) / 100:0} m ötedeki {name} NPC'sinden iksir almaya gidiliyor.");
        _sellStage = $"💰 Satmaya gidiliyor: {name} ({at.DistanceXY(start.Player) / 100:0} m)";
        // Walking takes no mouse: the turn is let go meanwhile, so the other bots can empty their bags
        // (seen: two bots waiting 3–4 minutes while one walked to the NPC). Taken again at the shop.
        ShrinkAfterWork(); // grown for emptying the bag just before: back in its place for the walk
        FrontTurn.Shared.LetGo();
        using var input = new InputExecutor(_window, false, _log, () => null, () => null, _ => { }, _ => { }, background: true);
        using var cancelInput = token.Register(input.SuspendInput);
        int stuck = await WalkRouteAsync(input, at, WalkLimit(start.Player, at), token, near: 250);
        if (_stuckStop != null)
            return Failed("karakter sıkıştı");
        if (World is { } w && w.Player.DistanceXY(at) > 600)
            _log($"💰 {name} NPC'sine varılamadı: {w.Player.DistanceXY(at) / 100:0} m kaldı, yolda {stuck} kez takıldı.");
        // Not sold: walked back to the farm area all the same (seen: left at a wrong shop place 50 m off, below a
        // slope, the bot couldn't find its way back by itself).
        async Task<string> FailedAway(string why)
        {
            string message = Failed(why);
            if (World is { } away && away.MapName == start.MapName && away.Player.DistanceXY(home) > 600)
            {
                _log($"💰 Satış olmadı; alana dönülüyor ({away.Player.DistanceXY(home) / 100:0} m).");
                _sellStage = "💰 Satış olmadı; alana dönülüyor";
                await WalkRouteAsync(input, home, WalkLimit(away.Player, home), token, near: 300, home: true);
            }
            return message;
        }
        if (World is not { } there || there.MapName != start.MapName || there.Player.DistanceXY(at) > 600)
            return await FailedAway("NPC'ye varılamadı");

        // Where the NPC really stands: its saved place can be a few metres off (the user, 2026-12-01: "ilk tıklamada
        // satıcıya çok uzakta iken tıklıyor, sonra yaklaşıp tekrar tıklıyor").
        Vec3 NpcNow() => (World?.TownNpcs ?? []).Where(n => n.Vnum == npc.Vnum).Select(n => (Vec3?)n.Position)
            .OrderBy(p => p!.Value.DistanceXY(at)).FirstOrDefault() ?? at;
        double NpcDistance() => World is { } me ? me.Player.DistanceXY(NpcNow()) : double.MaxValue;
        Task<int> WalkUpTo(Vec3 to, double near) => WalkRouteAsync(input, to, NpcWalkLimit, token, near: near);

        // The game's windows that belong to the sale (the bag, an item's menu, and what came up with the shop):
        // never closed while selling. Any other window over the game is (an advert, the game menu, the map…).
        var saleWindows = new HashSet<string>(SaleWindows, StringComparer.Ordinal);
        List<string> WindowsNow()
        {
            lock (_worldGate)
                return _world?.ReadWindowsNow() ?? [];
        }
        DateTime foreignClosedAt = DateTime.MinValue;
        var foreignSince = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        // A window known to come over the game (the game menu, the map, an advert) is closed at once; one not known
        // (it could be the game's own, e.g. an item's tooltip while selling) only when it stays and the sale is stuck.
        string? CloseForeignWindow(bool stuck = true)
        {
            var windows = WindowsNow().Where(w => !saleWindows.Contains(w) && !w.Contains("shop", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var gone in foreignSince.Keys.Except(windows).ToList())
                foreignSince.Remove(gone);
            if (PopupWatch.Target(windows) is not string window || DateTime.Now - foreignClosedAt < TimeSpan.FromSeconds(2.5))
                return null;
            var since = foreignSince.TryGetValue(window, out var seen) ? seen : foreignSince[window] = DateTime.Now;
            bool known = KnownOverWindows.Contains(window) || window.StartsWith("popup", StringComparison.OrdinalIgnoreCase);
            if (!known && !(stuck && DateTime.Now - since >= UnknownWindowAfter))
                return null;
            foreignClosedAt = DateTime.Now;
            var key = PopupWatch.CloseKey(window, profile.Keys);
            input.Enqueue(new KeyTapAction(key) { StillWanted = () => WindowsNow().Contains(window) });
            _log($"💰 Ekranda satışa ait olmayan bir pencere var ({window}); kapatılıyor ({key}). Son basılanlar: {LastInputs.Tell(TimeSpan.FromSeconds(5))}.");
            return window;
        }

        // One click on the NPC; what kept it from being clicked, if anything.
        async Task<string> ClickNpcAsync(int tries)
        {
            if (World is not { Camera: { } camera } || State is not { } state)
                return "oyun okunamadı";
            var npcAt = NpcNow();
            // A little above its feet, a bit higher each try (round again after four); beside whoever stands on it.
            double lift = 80 + tries % 4 * 40;
            var (aside, along) = FreeSideOfNpc(npcAt, (World.Players ?? []).Select(p => p.Position), tries);
            Vec3 Aimed(Vec3 feet) => new(feet.X + aside, feet.Y + along, feet.Z + lift);
            if (camera.ToScreen(Aimed(npcAt), state.Width, state.Height) is not PointF p)
                return "satıcı ekranda görünmüyor";
            if (WorldClickPoint(Point.Round(p), state.Width, state.Height, ScreenCoverNow()) is not Point target)
                return "satıcının üstü bir pencereyle kapalı";
            bool StillClosed()
            {
                if (ReadBagNow() is not { NpcShop: 0 } || State is not { } current || World is not { Camera: { } view } live)
                    return false;
                var entity = live.TownNpcs?.Where(n => n.Vnum == npc.Vnum).OrderBy(n => n.Position.DistanceXY(at)).FirstOrDefault();
                return entity is { } found && view.ToScreen(Aimed(found.Position), current.Width, current.Height) is PointF pos
                    && Math.Abs(pos.X - target.X) <= 6 && Math.Abs(pos.Y - target.Y) <= 6 && ScreenCoverNow()?.Covers(target) != true;
            }
            await input.ClickAndWaitAsync(new ClickAction(target, Slow: true, StillWanted: StillClosed), token);
            return "";
        }

        // The shop opened by clicking the NPC, patiently (the user: "satıcıyı açamadan gidiyor hemen; gelsin biraz uğraşsın
        // açmaya"): close enough first, the screen clean before each click, a few steps round it when something is in
        // the way, every try told when it fails.
        async Task<bool> OpenShopAsync(bool reopen = false)
        {
            for (int tries = 0; tries < ShopOpenTries; tries++)
            {
                token.ThrowIfCancellationRequested();
                if (ReadBagNow() is { NpcShop: > 0 })
                    return true;
                // The screen first: a window over the game closed; after a sale began, its question left over answered.
                if (CloseForeignWindow() != null)
                    await Task.Delay(700, token);
                if (reopen)
                    await AnswerLeftSaleQuestion(input, token);
                double far = NpcDistance();
                if (far > ClickNpcFrom)
                {
                    _log($"💰 {name} {far / 100:0.0} m uzakta; tıklamadan önce yanına gidiliyor.");
                    await WalkUpTo(NpcNow(), NpcNear);
                }
                else if (StepsRound(tries, far))
                {
                    // Not opening from here (a mob, a player or the game's bar in the way): a few steps round it.
                    if (World is { } here)
                        await WalkRouteAsync(input, StepPoint(NpcNow(), here.Player, tries), StepLimit, token, near: 80);
                }
                // The character standing still first (a click while it still walks up went to the ground: seen
                // 2026-12-01, the first click at 2,1 m didn't open the shop, the second did).
                for (int still = 0; still < 8 && State is { Walking: true }; still++)
                    await Task.Delay(200, token);
                var before = WindowsNow();
                string why = await ClickNpcAsync(tries);
                // Up to 4 s for the shop, 6 s while the character still walks up to it.
                for (int wait = 0; wait < 24; wait++)
                {
                    await Task.Delay(250, token);
                    if (ReadBagNow() is { NpcShop: > 0 })
                    {
                        // What came up with the shop is part of it: never closed as "a window over the game".
                        foreach (var w in WindowsNow().Except(before))
                            saleWindows.Add(w);
                        if (tries > 0)
                            _log($"💰 {name} dükkanı {tries + 1}. denemede açıldı (satıcı {NpcDistance() / 100:0.0} m).");
                        return true;
                    }
                    if (wait >= 15 && State is not { Walking: true })
                        break;
                }
                var shown = PopupWatch.Target(WindowsNow());
                _log($"💰 {name} dükkanı açılmadı ({tries + 1}/{ShopOpenTries}): satıcı {NpcDistance() / 100:0.0} m" +
                     (why.Length > 0 ? $", {why}" : "") + (World?.Players?.Count(p => p.Position.DistanceXY(NpcNow()) <= OnNpc) is > 0 and var on ? $", üstünde {on} oyuncu duruyor" : "") + (shown != null ? $", ekranda: {shown}" : "") +
                     (ReadBagNow() is { OtherConfirm: not null } ? ", soru açık" : "") + ".");
            }
            return ReadBagNow() is { NpcShop: > 0 };
        }
        // Close to the NPC itself before anything is clicked (its saved place can be a few metres off).
        if (NpcDistance() > ClickNpcFrom)
            await WalkUpTo(NpcNow(), NpcNear);
        if (!await WaitForTurnAsync(token))
            return Failed("sıra gelmedi (başka bir bot uzun süre fareyi kullandı)");
        // A small game cuts the bag and the shop off: made big for the sale, a moment for its screens to settle.
        while (GrowForWork())
            await Task.Delay(200, token);
        if (!await OpenShopAsync())
        {
            ShrinkAfterWork();
            FrontTurn.Shared.LetGo();
            // Nobody of that kind standing there (a wrong place, e.g. read off the M map wrongly): forgotten for every bot.
            if (World is { } here && !(here.TownNpcs ?? []).Any(n => n.Vnum == npc.Vnum && n.Position.DistanceXY(at) < 1500))
            {
                NpcBook.Shared.Forget(here.MapName, npc.Vnum, npc.X, npc.Y);
                NpcBook.Shared.Save();
                _log($"💰 Orada {name} yok; bu yer satıcı listesinden silindi.");
            }
            return await FailedAway($"{name} dükkanı açılamadı");
        }
        int reopened = 0, soldBefore = 0;
        _log($"💰 {name} dükkanı açıldı; eşyalar sağ tık + Enter ile satılıyor.");
        _sellStage = $"💰 {name} dükkanında eşyalar satılıyor";

        // At the shop the bag is emptied too: what would be thrown is sold instead (yang rather than the ground).
        bool Sellable(InventoryItem item) => ShouldSell(item, profile, BotLooted) || ShouldThrow(item, profile, BotPicked);
        List<InventoryItem> LeftToSell() => [.. (World?.Progress?.Inventory ?? [])
            .Where(i => i.Slot >= CharacterProgress.FirstBagSlot && i.Count > 0 && Sellable(i))];

        // Sold first, then the potions bought with that yang too (the user: "önce satılması ya da atılması gereken
        // şeyleri satacak ondan sonra pot alacak"). With nothing to sell, bought at once.
        string bought = "";
        if (PotionShops.Contains(npc.Vnum) && LeftToSell().Count == 0 && ReadBagNow() is { NpcShop: > 0 })
        {
            _sellStage = $"🧪 {name} dükkanından iksir alınıyor";
            // Held on into the sale (the cursor not back to the user in between); let go here only when it fails.
            input.HoldFront = true;
            try { bought = await BuyPotionsAsync(input, profile, token); }
            catch { input.HoldFront = false; throw; }
            if (bought.Length > 0)
                _log($"🧪 İksir alındı: {bought}.");
            _sellStage = $"💰 {name} dükkanında eşyalar satılıyor";
        }

        var sellBegan = _clock.Elapsed;
        string? interrupted = null;
        // Counted over every start of the cleaner (the shop reopened: before, only the last start was told —
        // "sağ tık ile 0 … satılamadı" with the whole bag sold, 2026-11-30).
        int byRightClick = 0, byMenu = 0, rechecks = 0;
        // Sell, item by item, with the game in front the whole time (not back and forth).
        var cleaner = new BagCleaner(ReadBagNow) { Selling = true };
        cleaner.Start(_clock.Elapsed);
        input.HoldFront = true;
        try
        {
          while (true)
          {
            var lastProgress = _clock.Elapsed;
            int lastSold = 0;
            while (cleaner.Active)
            {
                token.ThrowIfCancellationRequested();
                if (soldBefore + cleaner.Thrown > lastSold)
                {
                    lastSold = soldBefore + cleaner.Thrown;
                    lastProgress = _clock.Elapsed;
                }
                if (_clock.Elapsed - lastProgress >= TimeSpan.FromMinutes(4))
                {
                    interrupted = "dört dakikadır yeni satış doğrulanamadı";
                    break;
                }
                // The shop window closed by itself (seen): the inventory question is let go, the NPC clicked again.
                if (ReadBagNow() is { NpcShop: 0 } closedNow && reopened < ShopReopens)
                {
                    // Nothing left to sell (all sold before the window closed): done, not a problem — the shop
                    // isn't opened again for nothing (counted once below, at the end).
                    if (LeftToSell().Count == 0)
                        break;
                    reopened++;
                    // What was on the screen as it closed (why it closes is to be learned).
                    _log($"💰 {name} penceresi kapandı; yeniden açılıyor ({reopened}. kez). Kapanınca ekranda: " +
                         (closedNow.OtherConfirm != null ? "satış sorusu açık" : "soru yok") + ", envanter " + (closedNow.Open ? "açık" : "kapalı") +
                         (State is { Attackers.Count: > 0 } attacked ? $", {attacked.Attackers.Count} saldıran" : "") + $". Son basılanlar: {LastInputs.Tell(TimeSpan.FromSeconds(5))}.");
                    input.HoldFront = false;
                    // The sale question left over the closed shop: "Evet" (Esc doesn't close it, and while it shows
                    // the NPC can't be clicked — "dükkan tekrar açılamadı" with the question still up).
                    await AnswerLeftSaleQuestion(input, token);
                    if (ReadBagNow() is { Open: true, Confirm: null, OtherConfirm: null } openBag)
                    {
                        input.Enqueue(TidyAction(openBag, profile, readBagNow: ReadBagNow));
                        await Task.Delay(500, token);
                    }
                    if (!await OpenShopAsync(reopen: true))
                    {
                        interrupted = "dükkan tekrar açılamadı";
                        break;
                    }
                    input.HoldFront = true;
                    soldBefore += cleaner.Thrown;
                    byRightClick += cleaner.ByRightClick;
                    byMenu += cleaner.ByMenu;
                    cleaner.Start(_clock.Elapsed);
                    continue;
                }
                // The screen looked at all through the sale: a window over the game (not the shop's, the bag's or an
                // item's menu) is closed before the next item (the user: "satış sırasında da sürekli ekran kontrolü").
                if (CloseForeignWindow(stuck: _clock.Elapsed - lastProgress >= UnknownWindowAfter) != null)
                {
                    await Task.Delay(700, token);
                    continue;
                }
                var full = (World?.Progress?.Inventory ?? []).Where(i => i.Slot >= CharacterProgress.FirstBagSlot)
                    .GroupBy(i => (i.Slot, i.Vnum)).ToDictionary(g => g.Key, g => g.First());
                var state = State;
                foreach (var action in cleaner.Tick(_clock.Elapsed, ReadBagNow(),
                             i => full.GetValueOrDefault((i.Slot, i.Vnum), new InventoryItem(i.Slot, i.Vnum, i.Count)) is var item
                                  && Sellable(item),
                             profile, new Size(state?.Width ?? 1920, state?.Height ?? 1080)))
                    input.Enqueue(action);
                foreach (var (vnum, count) in cleaner.ThrownItems)
                    _sessionItems.Sold(vnum, count);
                cleaner.ThrownItems.Clear();
                await Task.Delay(80, token);
            }
            if (cleaner.Active || interrupted != null)
                break;
            // The whole bag gone through: checked once more for anything skipped (the user: "baştan sona hepsini sattı,
            // sonra tekrar bir kontrol etsin satmadığı, atladığı var mı diye"). Sold too while the shop is still open.
            await Task.Delay(700, token);
            var skipped = LeftToSell();
            if (skipped.Count == 0)
            {
                _log("💰 Kontrol: çantada satılmadan kalan eşya yok ✓");
                break;
            }
            if (rechecks >= SellRechecks)
            {
                _log($"💰 Kontrol: {skipped.Count} eşya satılamadan kaldı ({Names(skipped)}).");
                break;
            }
            // Items left and the shop gone: opened again for them, not left with them (the user: "bazen satmadan gidiyor").
            if (ReadBagNow() is not { NpcShop: > 0 })
            {
                input.HoldFront = false;
                if (!await OpenShopAsync(reopen: true))
                {
                    _log($"💰 Kontrol: {skipped.Count} eşya satılamadan kaldı ({Names(skipped)}); dükkan yeniden açılamadı.");
                    break;
                }
                input.HoldFront = true;
                reopened++;
            }
            rechecks++;
            _log($"💰 Kontrol: {skipped.Count} eşya atlanmış ({Names(skipped)}); bunlar da satılıyor.");
            soldBefore += cleaner.Thrown;
            byRightClick += cleaner.ByRightClick;
            byMenu += cleaner.ByMenu;
            cleaner.Start(_clock.Elapsed);
          }
        }
        finally { input.HoldFront = false; }
        if (interrupted != null) cleaner.Abort(null, profile, interrupted);
        // Whatever the cleaner says at the end, the bag decides: nothing sellable left is a sale done.
        bool allSold = LeftToSell().Count == 0;
        if (cleaner.Problem is { } problem && !allSold)
            interrupted ??= problem;
        _sessionItems.Save();
        int sold = soldBefore + cleaner.Thrown;
        byRightClick += cleaner.ByRightClick;
        byMenu += cleaner.ByMenu;
        int? freeNow = World?.Progress?.FreeSlots();
        LastShopVisit = DateTime.Now;
        // How the sale went (seen: 12 items took 5 minutes; is the right click enough for every kind of item?).
        _log($"💰 Satış: {sold} eşya, {(_clock.Elapsed - sellBegan).TotalSeconds:0} sn; sağ tık + Enter ile {byRightClick}, " +
             $"menüden \"Sat\" ile {byMenu} (sağ tıkta soru gelmeyen), dükkan {reopened} kez yeniden açıldı" +
             (freeNow is int free ? $"; çantada {free} boş yer" : "") +
             (interrupted is { } trouble ? $"; sorun: {trouble}" : "") + ".");
        // The potions after the sale (or still short): the shop opened again when it closed meanwhile.
        if (PotionShops.Contains(npc.Vnum) && World is { } after && PotionNeeds(after, profile, topUp: true).Count > 0 &&
            (ReadBagNow() is { NpcShop: > 0 } || await OpenShopAsync(reopen: true)))
        {
            _sellStage = $"🧪 {name} dükkanından iksir alınıyor";
            string more = await BuyPotionsAsync(input, profile, token);
            if (more.Length > 0)
            {
                _log($"🧪 İksir alındı: {more}.");
                bought = bought.Length > 0 ? bought + ", " + more : more;
            }
        }

        // Close the shop (the inventory was closed by the cleaner), then back to the place.
        for (int i = 0; i < 3 && ReadBagNow() is { NpcShop: > 0 }; i++)
        {
            input.Enqueue(new KeyTapAction(profile.Keys.CloseWindow));
            await Task.Delay(800, token);
        }
        // Nothing of the sale left on the screen (a question, the bag, an item's menu), then the turn to the
        // others while walking back.
        await TidyAsync(input, profile, token);
        ShrinkAfterWork();
        FrontTurn.Shared.LetGo();
        _sellStage = "💰 Satış bitti; alana dönülüyor";
        await WalkRouteAsync(input, home, WalkLimit(World?.Player ?? at, home), token, near: 300, home: true);
        _brain.BackFromTrip();
        if (interrupted != null)
            return Failed($"satış tamamlanamadı ({interrupted}); {sold} eşya satıldı, çanta yeniden kontrol edilmeli");
        if (sold == 0 && bought.Length > 0)
        {
            _sellFailsInRow = 0;
            return "🧪 İksir alındı; alana dönüldü, avlanmaya devam.";
        }
        if (sold == 0)
            return Failed("satılacak eşya satılamadı" + (cleaner.Problem is { } why ? $" ({why})" : ""));
        lock (_botGate)
            _brain.WantsClean = false;
        _cleanTries = 0;
        _sellInstead = _clicksWarned = false;
        _sellFailsInRow = 0;
        string done = $"💰 {sold} eşya {name} NPC'sine satıldı; alana dönüldü, avlanmaya devam.";
        if (profile.NotifySells)
            Notify(done);
        return done;
    }

    /// <summary>Clicks on the NPC before its shop is given up (each up to 4–6 s, with steps round it: about 40 s).</summary>
    internal const int ShopOpenTries = 8;

    /// <summary>The NPC is clicked only from this close (game units, 100 a metre); farther, walked up to first.</summary>
    internal const double ClickNpcFrom = 300;

    /// <summary>Walking up to the NPC: this close.</summary>
    internal const double NpcNear = 180;

    /// <summary>A short walk at the NPC (up to it).</summary>
    internal static readonly TimeSpan NpcWalkLimit = TimeSpan.FromSeconds(20);

    /// <summary>The game's windows of a sale itself: the bag, the equipment and an item's menu ("Sat").</summary>
    internal static readonly string[] SaleWindows = ["inventory", "equipment", "pop_weaponArmor"];

    /// <summary>Windows known to come over the game (the game menu, the M map, the channel window): closed at once at a sale.</summary>
    internal static readonly HashSet<string> KnownOverWindows = ["EscMenu", "bigMap", "settings", "chChange"];

    /// <summary>A window not known at a sale: closed only after it stayed this long with the sale not going on.</summary>
    internal static readonly TimeSpan UnknownWindowAfter = TimeSpan.FromSeconds(4);

    /// <summary>The shop window closed during a sale: opened again this many times at most.</summary>
    internal const int ShopReopens = 5;

    /// <summary>A sale question left showing (the shop closed under it): answered "Evet" until it goes, three times at most.</summary>
    private async Task AnswerLeftSaleQuestion(InputExecutor input, CancellationToken token)
    {
        for (int i = 0; i < 3 && ReadBagNow() is { OtherConfirm: Point yes } bag; i++)
        {
            input.Enqueue(BagCleaner.SaleConfirmation(yes, bag, ReadBagNow, shopOpen: false));
            await Task.Delay(900, token);
        }
    }

    /// <summary>After the whole bag was gone through, it is checked and sold again at most this many times.</summary>
    internal const int SellRechecks = 2;

    /// <summary>Item names for the log (the first few).</summary>
    private static string Names(IReadOnlyList<InventoryItem> items) =>
        string.Join(", ", items.Take(5).Select(i => ItemBook.NameOf(i.Vnum))) + (items.Count > 5 ? $" ve {items.Count - 5} eşya daha" : "");

    /// <summary>Closes what a sale left open (see <see cref="LeftOpen"/>) until the screen stays clean a second, 8 s at most.</summary>
    private async Task TidyAsync(InputExecutor input, BotProfile profile, CancellationToken token)
    {
        var until = DateTime.Now + TidyFor;
        DateTime clearSince = DateTime.MinValue, actedAt = DateTime.MinValue;
        int closed = 0;
        while (DateTime.Now < until)
        {
            if (ReadBagNow() is not { } bag || !LeftOpen(bag))
            {
                if (clearSince == DateTime.MinValue)
                    clearSince = DateTime.Now;
                if (DateTime.Now - clearSince >= TidyClearFor)
                    break;
            }
            else
            {
                clearSince = DateTime.MinValue;
                if (DateTime.Now - actedAt >= TimeSpan.FromMilliseconds(1200))
                {
                    actedAt = DateTime.Now;
                    closed++;
                    input.Enqueue(TidyAction(bag, profile, selling: true, readBagNow: ReadBagNow));
                }
            }
            await Task.Delay(200, token);
        }
        if (closed > 0)
            _log("💰 Satıştan sonra ekranda açık kalan pencere kapatıldı.");
    }

    /// <summary>At the NPC: the turn to use the mouse, waited for (another bot emptying its bag takes a minute or so).</summary>
    private async Task<bool> WaitForTurnAsync(CancellationToken token)
    {
        var since = _clock.Elapsed;
        while (!TakeTurn())
        {
            if (_clock.Elapsed - since > FrontTurn.MaxHold)
                return false;
            await Task.Delay(1000, token);
        }
        return true;
    }

    private bool _toldWalkedWay;

    /// <summary>The shop didn't open from here: a few steps round the seller first. Standing right on it the click seldom
    /// gets through (2026-12-25: 7 of 10 failures at 0,7 m, ~6 s each), so there after the first one already.</summary>
    internal static bool StepsRound(int tries, double far) => tries is 3 or 6 || tries is 1 or 2 && far < 100;

    /// <summary>
    /// Where a step round the seller goes: 2,2 m from it, first on the side the character stands on (it came from there, so the
    /// ground is free), then to one side of that and to the other. Before, the places were fixed: where a wall stood on the
    /// first one, the walk ran against it until its time was up (2027-01-01 and 02: 3 of 3 steps took 40 s).
    /// </summary>
    internal static Vec3 StepPoint(Vec3 seller, Vec3 me, int tries)
    {
        double angle = Math.Atan2(me.Y - seller.Y, me.X - seller.X) + tries switch { 1 => 0, 2 => 1, 3 => -1, _ => 2 };
        return seller with { X = seller.X + Math.Cos(angle) * 220, Y = seller.Y + Math.Sin(angle) * 220 };
    }

    /// <summary>The time for such a step; a walk may take twice its time.</summary>
    internal static readonly TimeSpan StepLimit = TimeSpan.FromSeconds(3);

    /// <summary>The game's menu open this long while walking to or from the shop: closed.</summary>
    internal static readonly TimeSpan MenuOnWay = TimeSpan.FromSeconds(1.5);

    /// <summary>Mobs on the way are passed this far off (world units, 5,5 m; seen at 3 m: walked through a group on the
    /// road, all of them after us).</summary>
    internal const double PassMobsBy = 550;
    /// <summary>Back home: this close (world units, 60 m) with no <see cref="HomeProgress"/> got for <see cref="HomeStall"/>,
    /// the walk ends and the farm goes on from there.</summary>
    internal const double HomeNear = 6000, HomeProgress = 300;
    internal static readonly TimeSpan HomeStall = TimeSpan.FromSeconds(20);
    internal static bool HomeCloseEnough(double left, TimeSpan stalled) => left <= HomeNear && stalled >= HomeStall;
    /// <summary>Back home, 40 m or less to go and this many on us: fought there. Seen 2026-12-24/25 (7 of 32 ways back): walked
    /// on to the very spot through the farm's own mobs, not hitting back, 5 to 15 on it and HP at 42-49 % on arriving; one death.
    /// 05:06 the third one was counted with HP at 49 % already: with HP going down, one on us is enough, from 60 m.</summary>
    internal static bool HomeFoughtFor(double left, int attackers, double? hp) =>
        left <= 4000 && attackers >= 3 || left <= HomeNear && attackers >= 1 && hp < 0.75;
    /// <summary>How often a walk tells how it goes.</summary>
    internal static readonly TimeSpan TripToldEvery = TimeSpan.FromSeconds(30);
    /// <summary>A mob this near the way ahead: the way is found again often (mobs move; seen: a way found 20 s before
    /// led straight into a group that had come onto the road meanwhile).</summary>
    internal static readonly TimeSpan MobWayRefresh = TimeSpan.FromSeconds(1.5);
    /// <summary>
    /// A mob closer than this to the way ahead (world units, 4 m) came into it: the way is found again. The mobs the way already
    /// goes round (5,5 m off) don't count (2026-12-21: with 36–72 mobs within 20 m the way was found anew every 1,5 s, 82 times
    /// in 141 s, and the walk made 23–62 m in 30 s instead of ~100).
    /// </summary>
    internal const double MobIntoWay = 400;

    internal static bool MobIntoTheWay(IEnumerable<WorldMob> mobs, Vec3 me, IReadOnlyList<Vec3> way) =>
        mobs.Any(m => m.Hp > 0 && m.Position.DistanceXY(me) < MapTerrain.MobsAhead && MapTerrain.NearWayAhead(me, way, m.Position, MobIntoWay));
    /// <summary>A mob's body (world units, 1,5 m): a mob right by the character is kept at least this far off.</summary>
    internal const double MobBody = 150;
    /// <summary>A town NPC is passed this far off (world units): not walked into.</summary>
    internal const double PassNpcsBy = 120;
    /// <summary>On a trip, this much further from the goal within half a minute (world units): filmed.</summary>
    private const double TripBackwards = 2000;

    /// <summary>
    /// A long walk (to a market NPC and back) on a planned route: around the map's walls, houses, rocks
    /// and trees at the character's height (slopes too high, a drop: see <see cref="MapTerrain"/>), the
    /// places the bots got stuck at before (<see cref="ObstacleMap"/>), the places they couldn't reach
    /// (cliffs, water: <see cref="NoGoMap"/>) and the living mobs near the way. The route is drawn again
    /// every second (mobs move). Stuck: the spot is noted as an obstacle (for every bot), the character
    /// steps back and the route is drawn around it. Returns how many times it got stuck.
    /// </summary>
    private async Task<int> WalkRouteAsync(InputExecutor input, Vec3 target, TimeSpan limit, CancellationToken token, double near, bool home = false)
    {
        // Back home, close and no nearer for a while: the farm takes it from here (2026-12-21: 30 m from the area
        // for 3,5 minutes among ~27 mobs, the way drawn round them again and again, the character going round in place).
        double homeBest = double.MaxValue;
        var homeBestAt = _clock.Elapsed;
        var keys = Profile.Keys;
        var held = new HashSet<Keys>();
        var started = _clock.Elapsed;
        var lastMove = started;
        var stuckHere = new List<MapTerrain.Circle>();
        _onTaught = false;
        _tripCrowd = World is { } setOut ? await Task.Run(() => TripCrowd(setOut, target), token) : null;
        _tripWalking = true;
        Vec3? last = null;
        List<Vec3>? way = null, walked = null;
        // The way we were on when something held us up (see KeepsWay).
        List<Vec3>? heldWay = null;
        var wayAt = TimeSpan.FromDays(-1);
        int stuck = 0, groundStucks = 0, narrowStucks = 0;
        bool narrow = false; // the walked way leads through a gap the learned spots would close (WalkedPaths.WayPast)
        TimeSpan? menuSince = null;
        var menuEscAt = TimeSpan.FromDays(-1);
        // Every 30 s a line in the log (2026-12-21: the way back from the shop took 1 to 6 minutes, nothing said why).
        var toldAt = started;
        double toldLeft = double.NaN, startLeft = double.NaN;
        int redrawn = 0, keptWays = 0, wayStucks = 0;
        string HpNow() => State?.Hp is double hp ? $" (can %{hp * 100:0})" : "";
        void Progress(WorldSnapshot w, bool end)
        {
            var now = _clock.Elapsed;
            // What is left along the way (the straight line said "-26 m" where the taught route first goes sideways).
            if (way is not { Count: > 0 } && !end)
                return;
            double left = way is { Count: > 0 } along
                ? MapTerrain.Length(w.Player, along.Skip(MapTerrain.NextCorner(along, w.Player)).ToList())
                : w.Player.DistanceXY(target);
            if (double.IsNaN(startLeft))
                startLeft = toldLeft = left;
            if (!end && now - toldAt < TripToldEvery)
                return;
            int chasing = w.Mobs.Count(m => m.Hp > 0 && m.AttacksMe);
            int near = w.Mobs.Count(m => m.Hp > 0 && m.Position.DistanceXY(w.Player) < MapTerrain.MobsAhead / 2);
            _log(end
                ? $"🚶 Yürüyüş bitti: {(now - started).TotalSeconds:0} sn, {startLeft / 100:0} m → {left / 100:0} m kaldı{HpNow()}; yol {redrawn} kez çizildi{(keptWays > 0 ? $" ({keptWays} kez ters yöne dönülmedi)" : "")}, {stuck} kez takılındı."
                : $"🚶 Yol: kalan {left / 100:0} m, son {(now - toldAt).TotalSeconds:0} sn'de {(toldLeft - left) / 100:0} m yaklaşıldı; peşte {chasing} mob{HpNow()}, 20 m içinde {near}; " +
                  $"yol {redrawn} kez çizildi{(_onTaught ? " (öğretilen rota)" : walked != null ? " (yürünmüş yol)" : "")}, {stuck} kez takılındı.");
            // Further from the goal than half a minute ago: turning round between two ways (2026-12-25).
            if (!end && left - toldLeft > TripBackwards)
                _stuckVideos?.Ask($"yolda {(left - toldLeft) / 100:0} m geri gidildi");
            toldAt = now;
            toldLeft = left;
        }
        // Held up again and again in one place (not 3 m away since): the camera moved first — in some places it
        // catches on a building and the character can't walk until it is moved (the user, 2026-12-03: "kamera ile
        // oynayınca düzeliyor"); then longer steps back and aside.
        Vec3? spot = null;
        int atSpot = 0, cameraTries = 0;
        bool cameraMoved = false;
        // Steps back in a row that moved nothing (see HeldFast), and where the camera was last moved for it.
        int fast = 0;
        Vec3? cameraSpot = null;
        // Where the character stands and since when it hasn't moved 1 m from there (the camera's last resort).
        Vec3? stillAt = null;
        var stillSince = started;
        // The camera set back to look straight down from far once the character walks again.
        void CameraBack()
        {
            if (!cameraMoved)
                return;
            cameraMoved = false;
            input.Enqueue(new KeyHoldAction(keys.CameraTop, Profile.CameraSetupHoldMs));
            input.Enqueue(new KeyHoldAction(keys.ZoomOut, Profile.CameraSetupHoldMs));
        }
        // Time up but still getting closer: walked on (seen: given up 83 m before the shop after a detour, then
        // 106 m walked back to the farm — the bag full for 10 more minutes). At most twice the time.
        double closest = double.MaxValue, closestThen = double.MaxValue;
        var closestCheck = started;
        bool TimeLeft()
        {
            var now = _clock.Elapsed;
            if (now - started < limit)
                return true;
            if (now - started >= limit * 2)
                return false;
            if (now - closestCheck < TimeSpan.FromSeconds(60))
                return true;
            bool nearer = closest < closestThen - 1000;
            closestThen = closest;
            closestCheck = now;
            return nearer;
        }
        void Let(HashSet<Keys> want)
        {
            foreach (var k in held.Where(k => !want.Contains(k)).ToList())
            {
                input.Enqueue(new KeyUpAction(k));
                held.Remove(k);
            }
            foreach (var k in want.Where(held.Add))
                input.Enqueue(new KeyDownAction(k));
        }
        try
        {
            while (TimeLeft())
            {
                token.ThrowIfCancellationRequested();
                if (World is not { Camera: { } camera } world)
                {
                    await Task.Delay(250, token);
                    continue;
                }
                var me = world.Player;
                Progress(world, end: false);
                // The game's menu left open by an Esc too many at the shop: it stayed up the whole way back (2026-12-24, twice).
                if (world.OpenWindows?.Contains("EscMenu") != true)
                    menuSince = null;
                else if (_clock.Elapsed - (menuSince ??= _clock.Elapsed) >= MenuOnWay && _clock.Elapsed - menuEscAt >= TimeSpan.FromSeconds(3))
                {
                    menuEscAt = _clock.Elapsed;
                    input.Enqueue(new KeyTapAction(keys.CloseWindow) { StillWanted = () => SamePopupOpen("EscMenu") });
                    _log("Yolda oyunun menüsü açık kalmış; Esc ile kapatılıyor.");
                }
                if (me.DistanceXY(target) < near)
                    break;
                if (TripDrop(world, home) is { } precious)
                {
                    // An important item by the way: picked up first; the walk's time stands still meanwhile.
                    Let([]);
                    var leftAt = _clock.Elapsed;
                    bool onTaught = _onTaught;
                    await TakeOnTripAsync(input, precious, token);
                    _onTaught = onTaught;
                    _tripWalking = true;
                    started += _clock.Elapsed - leftAt;
                    way = walked = null;
                    last = stillAt = null;
                    lastMove = _clock.Elapsed;
                    continue;
                }
                closest = Math.Min(closest, me.DistanceXY(target));
                if (home)
                {
                    double left = me.DistanceXY(target);
                    if (world.Mobs.Count(m => m.Hp > 0 && m.AttacksMe) is var onUs && HomeFoughtFor(left, onUs, State?.Hp))
                    {
                        _log($"🚶 Alana {left / 100:0} m kaldı ama {onUs} mob saldırıyor{HpNow()}; yürüyüş bırakıldı, önce onlar kesiliyor.");
                        break;
                    }
                    if (left < homeBest - HomeProgress)
                    {
                        homeBest = left;
                        homeBestAt = _clock.Elapsed;
                    }
                    else if (HomeCloseEnough(left, _clock.Elapsed - homeBestAt))
                    {
                        _log($"🚶 Alana {left / 100:0} m kaldı, {(_clock.Elapsed - homeBestAt).TotalSeconds:0} sn'dir yaklaşılamıyor (yolda moblar); yürüyüş bırakıldı, alana avlanarak girilecek.");
                        break;
                    }
                }
                if (stillAt is not Vec3 still || me.DistanceXY(still) > FrozenMoves)
                {
                    stillAt = me;
                    stillSince = _clock.Elapsed;
                    fast = 0;
                }
                if (cameraSpot is Vec3 c && me.DistanceXY(c) > CameraClearOf)
                {
                    // Out from under it: the camera as it was. Set back 3 m on, it would catch on the same roof again.
                    cameraSpot = null;
                    cameraTries = 0;
                    CameraBack();
                }
                if (spot is Vec3 s && me.DistanceXY(s) > PinnedSamePlace)
                {
                    spot = null;
                    atSpot = 0;
                }
                if (last is Vec3 l && me.DistanceXY(l) > 30)
                    lastMove = _clock.Elapsed;
                else if (_clock.Elapsed - lastMove > TimeSpan.FromSeconds(1.5))
                {
                    // Held up: noted where (just ahead), a step back, and a route around it.
                    stuck++;
                    spot ??= me;
                    atSpot++;
                    if (atSpot >= 2)
                        _stuckVideos?.Ask("yolda aynı yerde takıldı: " + StuckVideos.InFront(me, null, BodiesAround(world), []));
                    var pinned = NotePinned(me, _clock.Elapsed);
                    if (pinned >= PinnedStopAfter)
                    {
                        _stuckStop ??= PinnedStop(world.MapName, me, pinned);
                        break;
                    }
                    if (pinned >= TimeSpan.FromSeconds(60))
                    {
                        _log($"🧱 Karakter 1 dakikadır aynı yerden çıkamıyor ({atSpot} deneme); bu yürüyüş bırakıldı.");
                        break;
                    }
                    bool walkedWas = walked != null;
                    var ahead = way is { Count: > 0 } ? _terrain.Of(world.MapName)?.Aim(way, me) ?? target : target;
                    double d = Math.Max(1, me.DistanceXY(ahead));
                    double sx = me.X + (ahead.X - me.X) / d * ObstacleMap.Ahead, sy = me.Y + (ahead.Y - me.Y) / d * ObstacleMap.Ahead;
                    // The mob that holds us up, if one stands by us or right where we walk.
                    Vec3? blocker = world.Mobs.Where(m => m.Hp > 0 && (m.Position.DistanceXY(me) < Brain.MobFreeAround
                            || m.Position.DistanceXY(new Vec3(sx, sy, me.Z)) < Brain.MobFreeAround))
                        .OrderBy(m => m.Position.DistanceXY(me)).Select(m => (Vec3?)m.Position).FirstOrDefault();
                    // A player or a town NPC standing there holds us up too (they move or are gone round) — not the ground.
                    var aheadSpot = new Vec3(sx, sy, me.Z);
                    bool someone = (world.Players ?? []).Any(p => p.Position.DistanceXY(me) < Brain.MobFreeAround || p.Position.DistanceXY(aheadSpot) < Brain.MobFreeAround)
                                   || (world.TownNpcs ?? []).Any(n => n.Position.DistanceXY(me) < PassNpcsBy || n.Position.DistanceXY(aheadSpot) < PassNpcsBy);
                    if (blocker == null && !someone)
                    {
                        _log(StuckAt(me, ahead, held, walkedWas ? narrow ? "yürünmüş yol, dar" : "yürünmüş yol" : _onTaught ? "öğretilen rota" : _bareRoute ? "çıplak harita" : "çizilen yol"));
                    }
                    if (blocker == null && !someone && CameraDue(_clock.Elapsed - stillSince, fast, cameraTries))
                    {
                        // Not even steps back possible, or 20 s without moving a metre, no mob by us — the camera caught on something
                        // (seen in c2's town: the character stood still until the camera was moved). Tilted down (T) and
                        // turned (E) by turns — only these get it free (the user); the walking keys follow the camera.
                        cameraTries++;
                        var (key, ms, what) = cameraTries % 2 == 1
                            ? (keys.CameraDown, 500, "yere doğru indirildi")
                            : (keys.RotateCamera, cameraTries % 4 == 0 ? 1200 : 600, "çevrildi");
                        Let([]);
                        input.Enqueue(new KeyHoldAction(key, ms));
                        cameraMoved = true;
                        cameraSpot = me;
                        fast = 0;
                        _log($"📷 Karakter {(_clock.Elapsed - stillSince).TotalSeconds:0} sn'dir hiç kıpırdamıyor; kamera {what} ({cameraTries}. deneme).");
                        await Task.Delay(ms + 300, token);
                        way = walked = null;
                        lastMove = _clock.Elapsed;
                        last = null;
                        continue;
                    }
                    if (blocker is Vec3 mob)
                    {
                        // A mob in the way: a step to the side away from it (not back into the others); held up here
                        // again, back off first — the new way goes round the group.
                        var (mobRight, _) = camera.ToScreenDirection(mob.X - me.X, mob.Y - me.Y);
                        if (atSpot >= 3)
                        {
                            Let([keys.MoveBack]);
                            await Task.Delay(900, token);
                        }
                        Let([mobRight > 0 ? keys.MoveLeft : keys.MoveRight]);
                        await Task.Delay(800, token);
                    }
                    else if (atSpot >= 3)
                    {
                        // The same place again: a long step back, then aside (one side, the other the next time).
                        Let([keys.MoveBack]);
                        await Task.Delay(1000, token);
                        Let([atSpot % 2 == 0 ? keys.MoveLeft : keys.MoveRight]);
                        await Task.Delay(1200, token);
                    }
                    else
                    {
                        Let([keys.MoveBack]);
                        await Task.Delay(450, token);
                    }
                    Let([]);
                    bool heldFast = blocker == null && !someone && World is { } after && HeldFast(me, after.Player);
                    fast = heldFast ? fast + 1 : 0;
                    // Held by the camera, not by the ground: nothing to learn here, and no other way to look for.
                    if (!heldFast || cameraTries >= CameraTriesMost)
                    {
                        if (blocker == null && !someone)
                        {
                            groundStucks++;
                            if (narrow)
                                narrowStucks++;
                        }
                        // Nothing there and held up long (or again here): the ground itself — learned at once, for every trip
                        // after (the user: "madem orda takılıyor bidakine takılmadan geçtiği yeri denesin").
                        bool longHold = _clock.Elapsed - stillSince >= TimeSpan.FromSeconds(8);
                        if (blocker == null && !someone && (longHold || stuckHere.Count(c => Math.Abs(c.X - sx) < 150 && Math.Abs(c.Y - sy) < 150) >= 1)
                            && _obstacles.Stuck(world.MapName, sx, sy, DateTime.Now, sure: true))
                            _log("🧱 Burada bir engel var (yakında mob, oyuncu ya da NPC yok); bundan sonra bu noktanın etrafından dolaşılacak.");
                        // A mob next to us or the spot: it was the mob, not the ground (it moves on) — walked round this
                        // time, not kept for good (the user: "moblar hareketli, takılma olarak görmemeli").
                        // On a road: a mob too (the user: "yolda engel varsa çok büyük ihtimalle mobtur").
                        // Held up at the same spot of a road again and again: no mob (mobs move on) — kept after all.
                        bool again = stuckHere.Count(c => Math.Abs(c.X - sx) < 150 && Math.Abs(c.Y - sy) < 150) >= Brain.SameSpotStucks;
                        if ((again || _terrain.Of(world.MapName)?.Roads?.OnRoad(sx, sy) != true) && blocker == null && !someone)
                            _obstacles.Stuck(world.MapName, sx, sy, DateTime.Now);
                        // Each hold-up at the same place a bigger circle round it (up to 6,6 m: a house, not a stone).
                        stuckHere.Add(new MapTerrain.Circle(sx, sy, 60 + 100 * Math.Min(6, stuckHere.Count(c => Math.Abs(c.X - sx) < 150 && Math.Abs(c.Y - sy) < 150))));
                    }
                    heldWay = walked == null && !_onTaught && KeepsWay(atSpot, blocker != null || someone) ? way : null;
                    way = walked = null;
                    lastMove = _clock.Elapsed;
                    last = null;
                    continue;
                }
                last = me;
                // Far off the way is found less often (across the map it takes a moment: worked out aside, the walking goes on).
                // The way kept while we follow it (found anew each time it may lead another way round — seen: back and
                // forth between two); found again when off it, stuck (way set to null), or now and then.
                bool offWay = way is { Count: > 0 } current && OffTheWay(current, me);
                bool mobAhead = way is { Count: > 0 } wayNow && MobIntoTheWay(world.Mobs, me, wayNow);
                var refresh = mobAhead ? MobWayRefresh : TimeSpan.FromSeconds(me.DistanceXY(target) > 6000 ? 20 : 2);
                if (way == null || offWay || _clock.Elapsed - wayAt > refresh)
                {
                    // A way walked before (over the slopes up to the town…) first; else drawn around what is known.
                    // The map's roads known: along them (the M map's roads); else a way walked before.
                    // The walked ways leave out the spots learned to hold us up too (not only this trip's): the way
                    // round them, once walked, is taken instead.
                    var shun = _obstacles.Sized(world.MapName, me, me.DistanceXY(target) + 3000)
                        .Select(o => new MapTerrain.Circle(o.X, o.Y, o.Radius)).ToList();
                    var avoid = stuckHere.ToList();
                    // A route the user taught before everything else.
                    var taught = await Task.Run(() => Taught(world, target, avoid), token);
                    _onTaught = taught != null;
                    (walked, narrow) = taught != null || !TakesWalkedWay(_terrain.Of(world.MapName)?.Roads != null, groundStucks)
                        ? (null, false) : _walked.WayPast(world.MapName, me, target, shun, avoid, narrowStucks);
                    var before = way ?? heldWay;
                    bool steady = heldWay != null || avoid.Count == wayStucks;
                    heldWay = null;
                    way = taught ?? walked ?? await Task.Run(() => Route(world, target, avoid), token);
                    // Nothing held us up, yet the new way is much longer: the one we are on is walked on.
                    if (taught == null && walked == null && before is { Count: > 0 } && steady && _terrain.Of(world.MapName) is { } ground
                        && ground.KeptWay(me, before, way, [.. InTheWay(world, me.DistanceXY(target) + 3000), .. avoid], avoid) is { } kept)
                    {
                        way = kept;
                        keptWays++;
                    }
                    wayStucks = avoid.Count;
                    wayAt = _clock.Elapsed;
                    redrawn++;
                    if (walked != null && !_toldWalkedWay)
                    {
                        _toldWalkedWay = true;
                        _log("💰 Daha önce yürünmüş yol biliniyor; onun üzerinden gidiliyor (yokuş, tepe…).");
                    }
                }
                Vec3 aim;
                if (walked is { Count: > 0 })
                {
                    // Along the walked cells: the one after the nearest.
                    int k = Enumerable.Range(0, walked.Count).MinBy(i => walked[i].DistanceXY(me));
                    aim = walked[Math.Min(k + 1, walked.Count - 1)];
                }
                else if (_onTaught && way is { Count: > 0 })
                    aim = AimAlong(way, me);
                else
                    aim = way is { Count: > 0 } && _terrain.Of(world.MapName) is { } map ? map.Aim(way, me) : target;
                var (right, up) = camera.ToScreenDirection(aim.X - me.X, aim.Y - me.Y);
                double length = Math.Max(1e-6, Math.Sqrt(right * right + up * up));
                double kx = right / length, ky = -up / length;
                var want = new HashSet<Keys>();
                if (kx > 0.38) want.Add(keys.MoveRight);
                if (kx < -0.38) want.Add(keys.MoveLeft);
                if (ky > 0.38) want.Add(keys.MoveBack);
                if (ky < -0.38) want.Add(keys.MoveForward);
                Let(want);
                await Task.Delay(200, token);
            }
        }
        finally
        {
            if (World is { } last2 && !double.IsNaN(startLeft) && _clock.Elapsed - started >= TripToldEvery)
                Progress(last2, end: true);
            _tripWalking = false;
            foreach (var k in held)
                input.Enqueue(new KeyUpAction(k));
            CameraBack();
            await Task.Delay(300, CancellationToken.None);
        }
        return stuck;
    }

    /// <summary>
    /// Held up <paramref name="atSpot"/> times at one place: still the way we were on, round that place, when a new one would be
    /// much longer. Only the first time, twice where a mob or a player stood in the way (they move on); after that any way
    /// (2026-12-27: held up once by a sleeping mob, the way drawn anew led 120-150 m back over another road, 5 trips of 8).
    /// </summary>
    internal static bool KeepsWay(int atSpot, bool someone) => atSpot <= (someone ? 2 : 1);

    /// <summary>
    /// Whether a way the characters really walked goes before the drawn one: where the map's roads aren't known, and where the
    /// ground itself held us up this often on the trip (a wall the map doesn't show). Seen 2027-01-01 06:54: the drawn way
    /// (362 m) led through a 16 m wall, tried every 2 m for 88 s and given up, with a walked way of 142 m known.
    /// </summary>
    internal static bool TakesWalkedWay(bool roadsKnown, int groundStucks) => !roadsKnown || groundStucks >= WalkedWayAfter;
    internal const int WalkedWayAfter = 3;

    /// <summary>Further than 15 m from every stretch of the way: off it.</summary>
    private static bool OffTheWay(List<Vec3> way, Vec3 me)
    {
        int i = MapTerrain.NextCorner(way, me);
        var a = i == 0 ? way[0] : way[i - 1];
        var b = way[i];
        double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
        double t = len <= 0 ? 0 : Math.Clamp(((me.X - a.X) * dx + (me.Y - a.Y) * dy) / len, 0, 1);
        double px = a.X + dx * t - me.X, py = a.Y + dy * t - me.Y;
        return i > 0 && px * px + py * py > 1500 * 1500; // on the way to the first corner: not off it
    }

    /// <summary>The route to <paramref name="target"/> around everything known (see <see cref="WalkRouteAsync"/>);
    /// when there is none, the mobs, then the learned places are left out. Null: straight on.</summary>
    private List<Vec3>? Route(WorldSnapshot world, Vec3 target, IReadOnlyList<MapTerrain.Circle> stuckHere)
    {
        if (_terrain.Of(world.MapName) is not { } map)
            return null;
        var me = world.Player;
        double reach = me.DistanceXY(target) + 3000;
        var learned = _obstacles.Sized(world.MapName, me, reach).Select(o => new MapTerrain.Circle(o.X, o.Y, o.Radius))
            .Concat(_noGo.Places(world.MapName, DateTime.Now).Where(p => Math.Abs(p.X - me.X) < reach && Math.Abs(p.Y - me.Y) < reach)
                .Select(p => new MapTerrain.Circle(p.X, p.Y, NoGoMap.Radius * 0.6)))
            .Concat(stuckHere).ToList();
        // A mob right by the character is kept away from too, with a smaller circle (it was left out, the character
        // walked into it and got held up): never one the character stands in, which the way would leave out.
        var mobs = InTheWay(world, reach);
        var crowd = _tripCrowd;
        _bareRoute = false;
        if ((map.WayTo(me, target, avoid: learned, roads: true, mobs: mobs, crowd: crowd)
             ?? map.WayTo(me, target, avoid: learned, roads: true, crowd: crowd)) is { } way)
            return way;
        _bareRoute = true;
        return map.WayTo(me, target, avoid: stuckHere)
               ?? map.WayTo(me, target);
    }

    /// <summary>The learned spots left no way, so the last route was drawn without them (told where the trip gets stuck).</summary>
    private volatile bool _bareRoute;

    /// <summary>
    /// For the log: where the ground held a trip up, where it was heading, by which keys and on what kind of way. c2's town
    /// gate holds the characters up again and again inside a 4,3 m opening and nothing told where exactly (2027-01-02).
    /// </summary>
    internal static string StuckAt(Vec3 me, Vec3 aim, IEnumerable<Keys> held, string way) =>
        FormattableString.Invariant($"🔬 Yolda takıldı: {me.X:0};{me.Y:0};{me.Z:0} → {aim.X:0};{aim.Y:0}, tuşlar {string.Join("+", held.Order())}, {way}.");

    /// <summary>The living mobs within <paramref name="reach"/> and the town's NPCs (the one we go to stands in the goal's
    /// circle and doesn't count), as circles to walk round.</summary>
    private static List<MapTerrain.Circle> InTheWay(WorldSnapshot world, double reach)
    {
        var me = world.Player;
        return [.. world.Mobs.Where(m => m.Hp > 0 && m.Position.DistanceXY(me) < reach)
            .Select(m => new MapTerrain.Circle(m.Position.X, m.Position.Y,
                Math.Min(PassMobsBy, Math.Max(MobBody, m.Position.DistanceXY(me) - MapTerrain.Margin - 30))))
            .Concat((world.TownNpcs ?? []).Where(n => n.Position.DistanceXY(me) < reach)
                .Select(n => new MapTerrain.Circle(n.Position.X, n.Position.Y, PassNpcsBy)))];
    }

    /// <summary>The way along a route the user taught (see <see cref="TaughtWay"/>); null: none fits.</summary>
    private List<Vec3>? Taught(WorldSnapshot world, Vec3 target, IReadOnlyList<MapTerrain.Circle> stuckHere)
    {
        if (!TaughtInMemory || _tripLooting || _terrain.Of(world.MapName) is not { } map)
            return null;
        var around = InTheWay(world, world.Player.DistanceXY(target) + 3000).Concat(stuckHere)
            .Where(c => !c.Holds(target, MapTerrain.Margin) && !c.Holds(world.Player, MapTerrain.Margin)).ToList();
        if (TaughtWay(map, VisionRoutes.On(world.MapName), world.Player, target, around, _onTaught) is not { } taught)
            return null;
        if (_taughtTold != taught.Name)
        {
            _taughtTold = taught.Name;
            _log($"🛣 Öğretilen rotadan gidiliyor ({taught.Name}, {MapTerrain.Length(world.Player, taught.Way) / 100:0} m).");
        }
        return taught.Way;
    }

    private string Failed(string why)
    {
        _sellFailedAt = _clock.Elapsed;
        _sellFailsInRow++;
        int wait = (int)SellWaitAfter(_sellFailsInRow).TotalMinutes;
        if (_sellFailsInRow == 3)
            Notify($"💰 {_world?.CharacterName} satıcıya 3 kez üst üste gidemedi ({why}). Çanta dolu kalabilir; yolu bir kez elle yürütmek işe yarar.");
        return $"💰 Satılamadı: {why}. Eşyalar eskisi gibi atılacak; {wait} dakika satış denenmeyecek.";
    }
}
