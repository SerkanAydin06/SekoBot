using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>Prices of one price group (see <see cref="MarketPrice.Key"/>) over the shops that sell it (per piece).</summary>
/// <param name="Name">The price group: the item's name, for a bonused item with its bonuses and their values after " ✦ ".</param>
/// <param name="Average">The market price (see <see cref="MarketPrice"/>): the middle of the sellers' cheapest pieces,
/// parked prices (100m for a 1m item, 9999999999) left out — not an average any more, kept under this name.</param>
/// <param name="Low">The usual range's cheap end (a quarter of the sellers cheaper).</param>
/// <param name="High">The usual range's dear end (a quarter of the sellers dearer).</param>
/// <param name="Sellers">Different sellers (each counted once).</param>
/// <param name="Parked">Listings left out as parked (over 3× the middle price).</param>
/// <param name="Floor">A bonused group with too few sellers: what it is worth at least (see <see cref="MarketPrice.Floor"/>); 0: unknown.</param>
/// <param name="FloorSellers">The sellers that came from.</param>
/// <param name="Estimate">An item with many bonuses: about what it is worth (see <see cref="MarketEstimate"/>); 0: unknown.</param>
/// <param name="EstimateSpread">Three of four such guesses are within this many times the price.</param>
internal sealed record ItemStats(string Name, int Shops, int Listings, long Pieces, double Min, string MinSeller, int MinShop,
    double Average, double Median, double Max, int Sellers = 0, double Low = 0, double High = 0, int Parked = 0,
    double Floor = 0, int FloorSellers = 0, double Estimate = 0, double EstimateSpread = 0, int Agree = 0)
{
    /// <summary>The market price is one most sellers ask: over half of them within its band (older saved lists: <see cref="Sure"/>).
    /// 2026-12-21: Görev Kitabı(Uzman) at 5.000 / 200.000 / 10 million / 30 million was "20 million", "up 7.900 %".</summary>
    [JsonIgnore] public bool Agreed => Sure && (Agree == 0 || Agree * 2 > (Sellers > 0 ? Sellers : Shops));

    /// <summary>Sellers enough for "the usual price" (older saved lists: by shops).</summary>
    public bool Sure => (Sellers > 0 ? Sellers : Shops) >= MarketPrice.SureSellers;

    /// <summary>The price to measure a listing by: its group's own, else (too few sellers) what it is worth at least; null: neither.</summary>
    [JsonIgnore] public ItemStats? Comparable => Sure ? this : Floor > 0 ? this with { Average = Floor, Sellers = FloorSellers } : null;
}

/// <summary>One item for sale, found in the market list: what, for how much, in which shop and where.</summary>
internal sealed record MarketListing(string Name, int Count, long Price, double UnitPrice, string Bonuses,
    int ShopId, string Owner, double X, double Y, DateTime Seen, int Vnum = 0, double Score = 0, int? BonusValue = null,
    int Level = 0, string Title = "", DateTime First = default);

/// <summary>How the market list is ordered.</summary>
internal enum MarketSort { Cheapest, BonusValue, Score, Newest, Dearest }

/// <summary>A search of the market list: words (in the name or the bonuses), and, when given, only items of an
/// item group, only those with a bonus of at least a value; ordered as asked.</summary>
/// <param name="MinPrice">Per piece at least (0: any).</param>
/// <param name="MaxPrice">Per piece at most (0: any).</param>
/// <param name="OnlyBonused">Only items with bonuses.</param>
/// <param name="Seller">Only this seller's shop (part of the name).</param>
internal sealed record MarketQuery(string Text, string? Group = null, string? Bonus = null, int MinValue = 0,
    MarketSort Sort = MarketSort.Cheapest, long MinPrice = 0, long MaxPrice = 0, bool OnlyBonused = false, string? Seller = null)
{
    public bool Empty => Text.Trim().Length == 0 && Group == null && Bonus == null && MinPrice <= 0 && MaxPrice <= 0 &&
                         !OnlyBonused && string.IsNullOrWhiteSpace(Seller);
}

/// <summary>
/// The market of one map, kept up to date: every shop ever opened with its items and prices and
/// when it was read, and where every shop of the map stands. One file per map (pazar/[map].json):
/// every scan, every shop the bot or the player opens updates it, and shops that are gone from the
/// map are taken out at once. Also written as a table (….csv, Excel) and a report to look at (….html).
/// </summary>
internal sealed class MarketBook
{
    private readonly Dictionary<int, Shop> _shops = [];
    private readonly Dictionary<int, (double X, double Y)> _all = [];
    private readonly object _gate = new();

    public MarketBook(string map)
    {
        Map = map;
    }

    public string Map { get; }
    /// <summary>The folder it was read from (its game server's): saved there again, also after the game went to another server.</summary>
    public string? Folder { get; set; }
    /// <summary>When something changed last.</summary>
    public DateTime Updated { get; private set; } = DateTime.Now;
    public bool Changed { get; private set; }

    public int Shops { get { lock (_gate) return _shops.Count; } }
    public int Items { get { lock (_gate) return _shops.Values.Sum(s => s.Items.Count); } }
    public bool Has(int shopId) { lock (_gate) return _shops.ContainsKey(shopId); }

    /// <summary>Read within <paramref name="within"/> (no need to open it again).</summary>
    public bool Fresh(int shopId, TimeSpan within, DateTime now)
    {
        lock (_gate)
            return _shops.TryGetValue(shopId, out var s) && now - s.Seen < within;
    }

    /// <summary>A shop found unchanged is looked at this many times more seldom at most.</summary>
    internal const int CalmMost = 3;

    /// <summary>How long a shop's reading holds: <paramref name="refresh"/>, and as long again for each reading in a row that
    /// found nothing changed (2026-12-24: of 1.726 shops 144 changed in 3 hours, 977 in a day; all were read every hour).</summary>
    public TimeSpan Holds(int shopId, TimeSpan refresh)
    {
        lock (_gate)
            return _shops.TryGetValue(shopId, out var s) ? Holds(s, refresh) : TimeSpan.Zero;
    }

    /// <summary>The user's own shops are looked at at least this often (what sold is told).</summary>
    internal static readonly TimeSpan OwnRefresh = TimeSpan.FromMinutes(20);

    private TimeSpan Holds(Shop s, TimeSpan refresh) => Own(s.Owner) ? (refresh < OwnRefresh ? refresh : OwnRefresh) : refresh * (1 + Math.Clamp(s.Calm, 0, CalmMost));

    /// <summary>When <paramref name="count"/> shops are due to be read again (all of them, with fewer); null: none known.</summary>
    public DateTime? DueAt(TimeSpan refresh, int count)
    {
        lock (_gate)
        {
            var due = _shops.Values.Select(s => s.Seen + Holds(s, refresh)).Order().Take(count).ToList();
            return due.Count == 0 ? null : due[^1];
        }
    }

    private static bool Same(List<Item> a, List<Item> b)
    {
        static IEnumerable<(int, int, long, string)> Of(List<Item> items) => items.Select(i => (i.Vnum, i.Count, i.Price, i.Bonuses)).Order();
        return a.Count == b.Count && Of(a).SequenceEqual(Of(b));
    }

    /// <summary>Every item for sale (for the quick item search).</summary>
    public List<MarketListing> AllListings()
    {
        lock (_gate)
            return [.. _shops.Values.SelectMany(s => s.Items.Select(i => new MarketListing(i.Name, i.Count, i.Price, i.UnitPrice, i.Bonuses,
                s.Id, s.Owner, s.X, s.Y, s.Seen, i.Vnum, Level: s.Level, Title: s.Title, First: s.First)))];
    }

    /// <summary>The game's skills by number (a skill book is named by the skill it teaches).</summary>
    public IReadOnlyDictionary<int, string> Skills { get; set; } = new Dictionary<int, string>();

    /// <summary>Where the sales and price changes found on reading a shop again go (none: not looked for).</summary>
    public MarketSales? Sales { get; set; }

    /// <summary>Every shop now: its owner and level and its items (for the sellers' view).</summary>
    public List<(string Owner, int Level, List<Item> Items)> AllShops()
    {
        lock (_gate)
            return [.. _shops.Values.Select(s => (s.Owner, s.Level, s.Items.ToList()))];
    }

    /// <summary>The items looked for (shown first in the report).</summary>
    public IReadOnlyList<MarketWant> Wanted { get; set; } = [];

    /// <summary>Whether a shop's owner is one of the user's own characters (<see cref="OwnCharacters"/>).</summary>
    public Func<string, bool> Own { get; set; } = OwnCharacters.Has;

    /// <summary>Every shop of the map now (where it stands). Shops gone from the map are taken out
    /// of the list (closed: what they sold can't be bought any more).</summary>
    /// <returns>How many known shops were gone.</returns>
    public int SetAllShops(IReadOnlyCollection<MarketShop> shops)
    {
        if (shops.Count == 0)
            return 0; // not read (a loading screen): nothing is taken out
        lock (_gate)
        {
            var now = shops.Select(s => s.Id).ToHashSet();
            int gone = 0;
            foreach (int id in _shops.Keys.Where(id => !now.Contains(id)).ToList())
            {
                if (_shops[id] is { Items.Count: > 0 } shop && Own(shop.Owner))
                    _ownGone.Add(new OwnShops.Gone(id, shop.Owner, shop.Items.Count, shop.Items.Sum(i => (double)i.Price), DateTime.Now));
                _shops.Remove(id);
                gone++;
            }
            _all.Clear();
            foreach (var s in shops)
            {
                _all[s.Id] = (s.X, s.Y);
                if (_shops.TryGetValue(s.Id, out var known) && known.X == 0 && known.Y == 0)
                    (known.X, known.Y) = (s.X, s.Y);
            }
            if (gone > 0)
                Touch();
            return gone;
        }
    }

    private readonly List<OwnShops.Gone> _ownGone = [];
    private readonly List<(string Owner, List<MarketSale> Sold, int Left)> _ownSold = [];

    /// <summary>What happened to the user's own shops since asked last, each once: what sold, and shops gone for over
    /// <paramref name="sure"/> (the list of shops may miss one for a moment).</summary>
    public (List<(string Owner, List<MarketSale> Sold, int Left)> Sold, List<OwnShops.Gone> Gone) TakeOwnNews(DateTime now, TimeSpan sure)
    {
        lock (_gate)
        {
            var sold = _ownSold.ToList();
            _ownSold.Clear();
            _ownGone.RemoveAll(g => _all.ContainsKey(g.Id));
            var gone = _ownGone.Where(g => now - g.At >= sure).ToList();
            _ownGone.RemoveAll(gone.Contains);
            return (sold, gone);
        }
    }

    /// <summary>Where a shop stands (null: not on the map now).</summary>
    public (double X, double Y)? Where(int shopId)
    {
        lock (_gate)
            return _all.TryGetValue(shopId, out var at) ? at : _shops.TryGetValue(shopId, out var s) && (s.X != 0 || s.Y != 0) ? (s.X, s.Y) : null;
    }

    /// <summary>A shop was opened: its newest contents replace what was known.</summary>
    public void Add(OpenShop shop, DateTime seen)
    {
        lock (_gate)
        {
            var at = _all.TryGetValue(shop.Id, out var known) ? known : _shops.TryGetValue(shop.Id, out var old) ? (old.X, old.Y) : (0.0, 0.0);
            var first = _shops.TryGetValue(shop.Id, out var before) && before.Owner == shop.Owner && before.First != default ? before.First : seen;
            var made = new Shop
            {
                Id = shop.Id, Owner = shop.Owner, Level = shop.Level, Title = shop.Title, X = at.Item1, Y = at.Item2, Seen = seen, First = first,
                Items = [.. shop.Items.Select(i => new Item
                {
                    Name = Name(i), Vnum = i.Vnum, Count = i.Count, Price = i.Price, Socket = i.Socket,
                    Bonuses = i.Bonuses.Count == 0 ? "" : ItemBonuses.Describe(i.Bonuses),
                })],
            };
            // Unchanged since the last reading (one some time ago: opened twice in a row says nothing).
            if (before != null && before.Owner == shop.Owner && Same(before.Items, made.Items))
                made.Calm = seen - before.Seen >= TimeSpan.FromMinutes(20) ? Math.Min(before.Calm + 1, CalmMost) : before.Calm;
            // What sold and which prices changed since its last reading.
            if (before != null && Sales is { } sales)
            {
                var changes = MarketSales.Compare(before, shop.Owner, made.Items, seen);
                sales.Add(changes);
                if (Own(shop.Owner) && changes.Where(c => c.Kind == MarketSale.Sold).ToList() is { Count: > 0 } sold)
                    _ownSold.Add((shop.Owner, sold, made.Items.Count));
            }
            _shops[shop.Id] = made;
            Touch();
        }
    }

    /// <summary>The reading of a shop as it is now, for another bot; null: not read.</summary>
    internal Shop? Reading(int shopId)
    {
        lock (_gate)
            return _shops.TryGetValue(shopId, out var s) ? new Shop
            {
                Id = s.Id, Owner = s.Owner, Level = s.Level, Title = s.Title, X = s.X, Y = s.Y, Seen = s.Seen, First = s.First, Calm = s.Calm, Items = s.Items,
            } : null;
    }

    /// <summary>A shop another bot read just now: kept if it is the later reading and the shop stands here in the same place
    /// (a number can mean another shop on another channel). What sold in it that bot writes down.</summary>
    /// <param name="listedAt">Given where the market isn't watched: a shop not in the list is new when it was read after the
    /// list was written (closed since, when before). Nothing to be saved here then: the bot that read it does that.</param>
    internal bool TakeReading(Shop shop, double age, DateTime now, DateTime? listedAt = null)
    {
        if (shop.Items == null || shop.Owner is not { Length: > 0 } || age is < 0 or > 3600)
            return false;
        lock (_gate)
        {
            var seen = now - TimeSpan.FromSeconds(age);
            bool here = _all.TryGetValue(shop.Id, out var at) && Math.Abs(at.Item1 - shop.X) <= 300 && Math.Abs(at.Item2 - shop.Y) <= 300;
            if (!here && !(seen > listedAt))
                return false;
            if (_shops.TryGetValue(shop.Id, out var mine) && mine.Seen >= seen)
                return false;
            if (!here)
                _all[shop.Id] = (shop.X, shop.Y);
            shop.First = shop.First == default ? seen : shop.First + (seen - shop.Seen);
            shop.Seen = seen;
            _shops[shop.Id] = shop;
            bool changed = Changed;
            Touch();
            if (listedAt != null)
                Changed = changed;
            return true;
        }
    }

    /// <summary>The later readings of the list shown until now go over to this one, read anew from the file; a shop the file
    /// has no more is gone.</summary>
    internal void KeepLater(MarketBook before)
    {
        Shop[] old;
        lock (before._gate)
            old = [.. before._shops.Values];
        lock (_gate)
            foreach (var shop in old)
                if (_all.TryGetValue(shop.Id, out var at) && Math.Abs(at.Item1 - shop.X) <= 300 && Math.Abs(at.Item2 - shop.Y) <= 300
                    && (!_shops.TryGetValue(shop.Id, out var mine) || mine.Seen < shop.Seen))
                {
                    _shops[shop.Id] = shop;
                    Touch();
                }
    }

    private void Touch()
    {
        _version++;
        Changed = true;
        Updated = DateTime.Now;
    }

    /// <summary>The wanted items this shop sells at the wanted price or cheaper.</summary>
    public List<(MarketWant Want, string Item, double UnitPrice)> WantedIn(OpenShop shop) => Own(shop.Owner) ? [] :
        [.. shop.Items.Select(i => (Item: i, Name: Name(i), Bonuses: i.Bonuses.Count == 0 ? "" : ItemBonuses.Describe(i.Bonuses)))
            .SelectMany(i => Wanted.Where(w => w.Matches(i.Name, i.Bonuses) && (w.MaxPrice <= 0 || i.Item.UnitPrice <= w.MaxPrice))
                .Select(w => (w, w.Bonuses.Count > 0 ? $"{i.Name} ({i.Bonuses})" : i.Name, i.Item.UnitPrice)))];

    /// <summary>The items of the shop to buy by themselves (cheapest first): wanted ones with a count still to buy, at the
    /// price or cheaper, a stack no bigger than what is left to buy.</summary>
    public List<(MarketWant Want, ShopItem Item, string Name)> BuyableIn(OpenShop shop) => Own(shop.Owner) ? [] :
        [.. shop.Items.OrderBy(i => i.UnitPrice).Select(i => (Item: i, Name: Name(i), Bonuses: i.Bonuses.Count == 0 ? "" : ItemBonuses.Describe(i.Bonuses)))
            .SelectMany(i => Wanted.Where(w => w.BuyLeft > 0 && i.Item.Count <= w.BuyLeft && i.Item.UnitPrice <= w.MaxPrice && w.Matches(i.Name, i.Bonuses))
                .Take(1).Select(w => (w, i.Item, i.Name)))];

    /// <summary>
    /// Shops on the market now whose last reading had something to buy (a wanted item with pieces left to buy, at its
    /// price or cheaper): gone to first, to buy it or to learn it was sold (the user 2026-12-19).
    /// </summary>
    public List<(int Id, string Owner, double X, double Y, List<Item> Items)> BuyTargets(IReadOnlySet<int> onMarket)
    {
        lock (_gate)
        {
            // Looked through at every step of the scan, some 90.000 items: plain loops (with Where and Any it threw away 4 MB a second).
            var found = new List<(int, string, double, double, List<Item>)>();
            var wants = Wanted.Where(w => w.BuyLeft > 0).ToArray();
            if (wants.Length == 0)
                return found;
            foreach (var shop in _shops.Values)
            {
                if (!onMarket.Contains(shop.Id) || Own(shop.Owner))
                    continue;
                List<Item>? items = null;
                foreach (var item in shop.Items)
                    foreach (var want in wants)
                        if (item.Count <= want.BuyLeft && item.UnitPrice <= want.MaxPrice && Named(want, item.Name)
                            && (want.Bonuses.Count == 0 || want.Matches(item.Name, item.Bonuses)))
                        {
                            (items ??= []).Add(item);
                            break;
                        }
                if (items != null)
                    found.Add((shop.Id, shop.Owner, shop.X, shop.Y, items));
            }
            return found;
        }
    }

    private readonly Dictionary<(string Want, string Item), bool> _named = [];

    /// <summary>Whether the item goes by the wanted name: worked out once for each name (the same few thousand names compared
    /// letter by letter at every step took 170 ms). Under the gate.</summary>
    private bool Named(MarketWant want, string item)
    {
        if (_named.TryGetValue((want.Name, item), out bool named))
            return named;
        if (_named.Count > 50_000)
            _named.Clear();
        return _named[(want.Name, item)] = want.Matches(item);
    }

    /// <summary>We bought it there: not in the shop any more (it was looked for again at once and told as "Satılmış").</summary>
    public void Bought(int shopId, ShopItem item, DateTime now)
    {
        lock (_gate)
        {
            if (!_shops.TryGetValue(shopId, out var shop))
                return;
            int at = shop.Items.FindIndex(i => i.Vnum == item.Vnum && i.Count == item.Count && i.Price == item.Price);
            if (at < 0)
                return;
            List<Item> left = [.. shop.Items.Where((_, i) => i != at)];
            Sales?.Add(MarketSales.Compare(shop, shop.Owner, left, now));
            shop.Items = left;
            Touch();
        }
    }

    /// <summary>Of the items expected in a shop, those its new reading no longer has (the same item, count and price).</summary>
    internal static List<Item> Missing(IEnumerable<Item> expected, OpenShop read) =>
        [.. expected.Where(e => !read.Items.Any(i => i.Vnum == e.Vnum && i.Count == e.Count && i.Price == e.Price))];

    /// <summary>
    /// Whether the game's question is the purchase meant: buying for exactly this price ("Örümcek Mızrağı+5 Eşyasını
    /// 500.000 Yang karşılığında satın almak ister misin?"). The name isn't required: the game shows some items under
    /// another name than its item table (2026-12-19: "Fasulyeli Hamur" in the table, "Kartopu" on the screen); the
    /// question comes from right-clicking that very slot. Anything else is answered "Hayır".
    /// </summary>
    internal static bool AsksToBuy(string question, long price) =>
        AsksToBuy(question)
        && System.Text.RegularExpressions.Regex.IsMatch(question, $@"(^|[^\d.]){System.Text.RegularExpressions.Regex.Escape(price.ToString("N0", Turkish))} Yang");

    /// <summary>The game asks about buying something, for whatever price.</summary>
    internal static bool AsksToBuy(string question) => question.Contains("satın al", StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The cheapest piece for sale of a wanted item (with the bonuses asked for); null: none.</summary>
    public MarketListing? Cheapest(MarketWant want)
    {
        lock (_gate)
            return _shops.Values.Where(s => !Own(s.Owner)).SelectMany(s => s.Items.Where(i => want.Matches(i.Name, i.Bonuses)).Select(i => (Item: i, Shop: s)))
                .OrderBy(x => x.Item.UnitPrice).FirstOrDefault() is { Item: { } i, Shop: { } s }
                ? new MarketListing(i.Name, i.Count, i.Price, i.UnitPrice, i.Bonuses, s.Id, s.Owner, s.X, s.Y, s.Seen)
                : null;
    }

    /// <summary>The items matching the search: name / bonus words, item group, a bonus of at least a value; ordered as asked.</summary>
    /// <param name="allowEmpty">An empty search gives everything (the market window), not nothing.</param>
    public List<MarketListing> Find(MarketQuery query, BonusBook bonuses, int max = 300, bool allowEmpty = false)
    {
        if (query.Empty && !allowEmpty)
            return [];
        // Every word has to be in the name or the bonuses ("kılıç +9", "kavrama 4").
        string[] words = query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string seller = query.Seller?.Trim() ?? "";
        bool Matches(Item i) => words.All(w => i.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) ||
                                               i.Bonuses.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        List<MarketListing> all;
        lock (_gate)
            all = [.. _shops.Values
                    .Where(s => seller.Length == 0 || s.Owner.Contains(seller, StringComparison.CurrentCultureIgnoreCase))
                    .SelectMany(s => s.Items
                    .Where(Matches)
                    .Where(i => query.Group == null || BonusBook.GroupOf(i.Vnum) == query.Group)
                    .Where(i => (query.MinPrice <= 0 || i.UnitPrice >= query.MinPrice) && (query.MaxPrice <= 0 || i.UnitPrice <= query.MaxPrice))
                    .Where(i => !query.OnlyBonused || i.Bonuses.Length > 0)
                    .Select(i => new MarketListing(i.Name, i.Count, i.Price, i.UnitPrice, i.Bonuses, s.Id, s.Owner, s.X, s.Y, s.Seen, i.Vnum,
                        Level: s.Level, Title: s.Title, First: s.First)))];
        if (query.Bonus != null)
            all = [.. all.Select(l => l with { BonusValue = BonusBook.ValueOf(l.Bonuses, query.Bonus) })
                         .Where(l => l.BonusValue is int v && v >= query.MinValue)];
        all = [.. all.Select(l => l with { Score = bonuses.Score(l.Vnum, l.Bonuses) })];
        IEnumerable<MarketListing> ordered = query.Sort switch
        {
            MarketSort.BonusValue when query.Bonus != null => all.OrderByDescending(l => l.BonusValue).ThenBy(l => l.UnitPrice),
            MarketSort.Score or MarketSort.BonusValue => all.OrderByDescending(l => l.Score).ThenBy(l => l.UnitPrice),
            MarketSort.Newest => all.OrderByDescending(l => l.First).ThenBy(l => l.UnitPrice),
            MarketSort.Dearest => all.OrderByDescending(l => l.UnitPrice),
            _ => all.OrderBy(l => l.UnitPrice),
        };
        return [.. ordered.Take(max)];
    }

    /// <summary>Everything one shop sells (cheapest first); empty when it isn't known.</summary>
    public List<MarketListing> ShopListings(int shopId)
    {
        lock (_gate)
            return _shops.TryGetValue(shopId, out var s)
                ? [.. s.Items.Select(i => new MarketListing(i.Name, i.Count, i.Price, i.UnitPrice, i.Bonuses, s.Id, s.Owner, s.X, s.Y, s.Seen, i.Vnum,
                        Level: s.Level, Title: s.Title, First: s.First)).OrderBy(l => l.UnitPrice)]
                : [];
    }

    /// <summary>Every sale of exactly this item (cheapest first).</summary>
    public List<MarketListing> Listings(string name)
    {
        lock (_gate)
            return [.. _shops.Values.SelectMany(s => s.Items.Where(i => string.Equals(i.Name, name, StringComparison.CurrentCultureIgnoreCase))
                    .Select(i => new MarketListing(i.Name, i.Count, i.Price, i.UnitPrice, i.Bonuses, s.Id, s.Owner, s.X, s.Y, s.Seen, i.Vnum,
                        Level: s.Level, Title: s.Title, First: s.First)))
                .OrderBy(l => l.UnitPrice)];
    }

    /// <summary>How many shops of the map stand now, and how many of them were never opened.</summary>
    public (int OnMap, int NeverRead) Coverage()
    {
        lock (_gate)
            return (_all.Count, _all.Keys.Count(id => !_shops.ContainsKey(id)));
    }

    /// <summary>The oldest reading of a shop still standing (how old the list is at worst).</summary>
    public DateTime? OldestRead()
    {
        lock (_gate)
            return _shops.Count == 0 ? null : _shops.Values.Min(s => s.Seen);
    }

    /// <summary>Every item whose name (or bonuses) holds <paramref name="query"/>, cheapest piece first.</summary>
    public List<MarketListing> Find(string query, int max = 300)
    {
        query = query.Trim();
        if (query.Length == 0)
            return [];
        lock (_gate)
            return [.. _shops.Values.SelectMany(s => s.Items
                    .Where(i => i.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                                i.Bonuses.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                    .Select(i => new MarketListing(i.Name, i.Count, i.Price, i.UnitPrice, i.Bonuses, s.Id, s.Owner, s.X, s.Y, s.Seen)))
                .OrderBy(l => l.UnitPrice).Take(max)];
    }

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Its name; a skill book (or spirit stone) with the skill it is for: all books share one name.</summary>
    internal string Name(ShopItem item)
    {
        string name = ItemBook.NameOf(item.Vnum);
        return (name.Contains("Kitab", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Ruh Taşı", StringComparison.OrdinalIgnoreCase)) &&
               Skills.TryGetValue(item.Skill > 0 ? item.Skill : item.Socket, out var skill)
            ? $"{name}: {skill}"
            : name;
    }

    // ── Prices ──

    /// <summary>Per item name: who sells it and at what price per piece.</summary>
    /// <summary>
    /// Item names told apart the way the market window looks them up: "Işınlama Yüzüğü" written two ways (other letter
    /// case, a letter made of two characters) is one item — grouped apart, the window stopped on "same key added".
    /// </summary>
    internal static readonly StringComparer NameComparer = StringComparer.Create(Turkish, ignoreCase: true);

    public List<ItemStats> Stats()
    {
        var estimate = Estimate();
        lock (_gate)
        {
            // Saving asks three times in a row: worked out once for the same list (for two minutes: whose shops are ours may change).
            if (_stats is { } had && had.Version == _version && ReferenceEquals(had.By, estimate) && DateTime.UtcNow - had.At < TimeSpan.FromMinutes(2))
                return [.. had.All];
            var all = StatsNow(estimate);
            _stats = (all, _version, estimate, DateTime.UtcNow);
            return [.. all];
        }
    }

    private (List<ItemStats> All, int Version, MarketEstimate? By, DateTime At)? _stats;
    private int _version;

    private List<ItemStats> StatsNow(MarketEstimate? estimate) =>
            [.. _shops.Values.Where(s => !Own(s.Owner)).SelectMany(s => s.Items.Select(i => (Item: i, Shop: s)))
                .GroupBy(x => x.Item.Key, NameComparer)
                .Select(g => (Group: g, Bonuses: g.First().Item.Bonuses,
                    Listings: (IReadOnlyList<(double, string)>)[.. g.Select(x => (x.Item.UnitPrice, x.Shop.Owner))]))
                .GroupBy(x => x.Group.First().Item.Name, NameComparer)
                .SelectMany(same => same.Select(x =>
                {
                    var g = x.Group;
                    var prices = g.Select(x => x.Item.UnitPrice).Order().ToList();
                    var cheapest = g.MinBy(x => x.Item.UnitPrice);
                    var price = MarketPrice.Of(x.Listings);
                    var floor = x.Bonuses.Length > 0 && (price?.Sellers ?? 0) < MarketPrice.SureSellers
                        ? MarketPrice.Floor(x.Bonuses, same.Select(o => (o.Bonuses, o.Listings)))
                        : null;
                    double about = x.Bonuses.Length > 0 ? estimate?.Of(g.First().Item.Name, x.Bonuses) ?? 0 : 0;
                    return new ItemStats(g.Key, g.Select(x => x.Shop.Id).Distinct().Count(), prices.Count, g.Sum(x => (long)x.Item.Count),
                        prices[0], cheapest.Shop.Owner, cheapest.Shop.Id, price?.Market ?? 0, prices[prices.Count / 2], prices[^1],
                        price?.Sellers ?? 0, price?.Low ?? 0, price?.High ?? 0, price?.Parked ?? 0, floor?.Market ?? 0, floor?.Sellers ?? 0,
                        about, about > 0 ? estimate!.Spread : 0, price?.Agree ?? 0);
                }))
                .OrderBy(s => s.Name, NameComparer)];

    private MarketEstimate? _estimate;
    private DateTime _estimatedAt;

    /// <summary>What the bonuses are worth, learnt again every 10 minutes at most (the list changes a little at a time).</summary>
    private MarketEstimate? Estimate()
    {
        List<(string, string, double, string)> listings;
        lock (_gate)
        {
            if (DateTime.Now - _estimatedAt < TimeSpan.FromMinutes(10))
                return _estimate;
            _estimatedAt = DateTime.Now;
            listings = [.. _shops.Values.SelectMany(s => s.Items.Where(i => i.Bonuses.Length > 0).Select(i => (i.Name, i.Bonuses, i.UnitPrice, s.Owner)))];
        }
        var learnt = MarketEstimate.Learn(listings);
        lock (_gate)
            return _estimate = learnt;
    }

    /// <summary>The average of sorted prices without a tenth at each end (from 5 prices on).</summary>
    internal static double TrimmedAverage(IReadOnlyList<double> sorted)
    {
        int cut = sorted.Count >= 5 ? Math.Max(1, sorted.Count / 10) : 0;
        return sorted.Skip(cut).Take(sorted.Count - 2 * cut).Average();
    }

    internal static string Yang(double price) => price >= 1_000_000_000
        ? (price / 1_000_000_000).ToString("0.##", Turkish) + " milyar"
        : price >= 1_000_000
            ? (price / 1_000_000).ToString("0.##", Turkish) + " milyon"
            : Math.Round(price).ToString("N0", Turkish);

    // ── Files ──

    /// <summary>Every item, one per line (semicolons: Excel opens it as a table).</summary>
    public string Csv()
    {
        var text = new StringBuilder("Eşya;Adet;Fiyat (yang);Tanesi (yang);Efsunlar;Satıcı;Satıcı Sv;Dükkan;Dükkan başlığı;X (m);Y (m);Okundu\r\n");
        lock (_gate)
            foreach (var shop in _shops.Values.OrderBy(s => s.Owner, StringComparer.Create(Turkish, true)))
                foreach (var item in shop.Items.OrderBy(i => i.Name, StringComparer.Create(Turkish, true)))
                    text.Append(string.Join(";", Clean(item.Name), item.Count, item.Price, Math.Round(item.UnitPrice), Clean(item.Bonuses),
                        Clean(shop.Owner), shop.Level, shop.Id, Clean(shop.Title),
                        shop.X == 0 && shop.Y == 0 ? "" : (shop.X / 100).ToString("0", CultureInfo.InvariantCulture),
                        shop.X == 0 && shop.Y == 0 ? "" : (shop.Y / 100).ToString("0", CultureInfo.InvariantCulture),
                        shop.Seen.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture))).Append("\r\n");
        return text.ToString();
    }

    private static string Clean(string text) => text.Replace(';', ',').Replace('\n', ' ').Replace('\r', ' ');

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>All of it as data (what the report shows, and what is read back next time).</summary>
    public string ToJson()
    {
        var stats = Stats();
        lock (_gate)
            return JsonSerializer.Serialize(new Data
            {
                Map = Map, Saved = Updated,
                Shops = [.. _shops.Values],
                All = [.. _all.Select(kv => new[] { kv.Key, Math.Round(kv.Value.X), Math.Round(kv.Value.Y) })],
                Stats = stats,
                Wanted = [.. Wanted],
            }, Json);
    }

    /// <summary>A market saved before, or null.</summary>
    public static MarketBook? FromJson(string json)
    {
        try
        {
            if (JsonSerializer.Deserialize<Data>(json, Json) is not { } data)
                return null;
            var book = new MarketBook(data.Map) { Updated = data.Saved };
            foreach (var shop in data.Shops)
            {
                if (shop.Seen == default)
                    shop.Seen = data.Saved;
                book._shops[shop.Id] = shop;
            }
            foreach (var a in data.All.Where(a => a.Length == 3))
                book._all[(int)a[0]] = (a[1], a[2]);
            return book;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The file names of a map's market (one set per map, kept up to date).</summary>
    public static string Stem(string folder, string map) =>
        Path.Combine(folder, "pazar-" + string.Concat(map.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)));

    /// <summary>Writes the data, the table and the report; returns the report's path.</summary>
    /// <param name="walls">The map's obstacles to draw on the market map (see <see cref="MapReport.Outlines"/>).</param>
    /// <param name="tables">The table and the report too (21 MB, only to look at); without: only when there are none yet.</param>
    public string Save(string folder, string walls = "[]", bool tables = true) => Save(folder, walls, tables, out _);

    /// <param name="json">What was written.</param>
    public string Save(string folder, string walls, bool tables, out string json)
    {
        Directory.CreateDirectory(folder);
        string stem = Stem(folder, Map);
        TakeFromDisk(folder); // another PARDUS / computer read shops since: kept
        json = ToJson();
        Changed = false;
        // Whole or not at all: the pool reads it while it is written, half a list would go to every computer.
        Config.Trouble.WriteSafely(stem + ".json", json);
        Noted(stem + ".json");
        if (!tables && File.Exists(stem + ".html"))
            return stem + ".html";
        // With the BOM Excel reads the Turkish letters right.
        File.WriteAllText(stem + ".csv", Csv(), new UTF8Encoding(true));
        File.WriteAllText(stem + ".html", MarketReport.Html(json, walls), new UTF8Encoding(false));
        return stem + ".html";
    }

    /// <summary>The map's market as saved, or a new empty one.</summary>
    public static MarketBook Load(string folder, string map)
    {
        try
        {
            string file = Stem(folder, map) + ".json";
            if (File.Exists(file) && FromJson(Config.Trouble.ReadPatiently(file)) is { } book && book.Map == map)
            {
                book.Noted(file);
                book.ListedAt = book.LastSeen();
                return book;
            }
            // Before the one list per map, every scan had its own file (pazar-[time].json): the newest one of this map starts the list.
            if (Directory.Exists(folder))
                foreach (var old in new DirectoryInfo(folder).GetFiles("pazar-2*.json").OrderByDescending(f => f.LastWriteTime))
                    if (FromJson(File.ReadAllText(old.FullName)) is { } earlier && earlier.Map == map)
                    {
                        earlier.Changed = true;
                        return earlier;
                    }
        }
        // Not read: everything in the file is taken in before this book is saved over it (TakeFromDisk).
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new MarketBook(map) { _syncedAt = default }; }
        return new MarketBook(map);
    }

    /// <summary>The latest reading in the list the file brought: a shop not in it but read after that is a new one. (Not the
    /// file's own time: the pool brings a list minutes after it was made.)</summary>
    internal DateTime ListedAt { get; private set; }

    private DateTime LastSeen()
    {
        lock (_gate)
            return _shops.Count == 0 ? default : _shops.Values.Max(s => s.Seen);
    }

    /// <summary>The file as this book last wrote or read it, and when.</summary>
    private DateTime _diskWrite, _syncedAt = DateTime.Now;

    private void Noted(string file)
    {
        try { _diskWrite = File.GetLastWriteTimeUtc(file); }
        catch (IOException) { }
        _syncedAt = DateTime.Now;
    }

    /// <summary>
    /// Shops another PARDUS (here, or another computer through the shared pool) read since this book last met its file:
    /// taken in, so they aren't read again and nothing of theirs is written over. A shop read on both: the later reading.
    /// </summary>
    /// <returns>How many came.</returns>
    public int TakeFromDisk(string folder)
    {
        string file = Stem(folder, Map) + ".json";
        try
        {
            if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) == _diskWrite)
                return 0;
            var since = _syncedAt;
            var disk = FromJson(Config.Trouble.ReadPatiently(file));
            Noted(file);
            if (disk == null || disk.Map != Map)
                return 0;
            ListedAt = disk.LastSeen();
            int came = 0;
            lock (_gate)
            {
                foreach (var shop in disk._shops.Values)
                {
                    bool known = _shops.TryGetValue(shop.Id, out var mine);
                    if (known ? shop.Seen > mine!.Seen : shop.Seen > since)
                    {
                        _shops[shop.Id] = shop;
                        came++;
                    }
                }
                foreach (var (id, at) in disk._all)
                    _all.TryAdd(id, at);
            }
            if (came > 0)
                Touch();
            return came;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>The shop to go to next: the nearest one not seen yet (shops stand in rows, so going
    /// to the nearest each time walks the rows one after another).</summary>
    internal static MarketShop? Next(IEnumerable<MarketShop> shops, double x, double y, Func<int, bool> skip) =>
        shops.Where(s => !skip(s.Id)).MinBy(s => (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y));

    // ── What is saved ──

    internal sealed class Shop
    {
        public int Id { get; set; }
        public string Owner { get; set; } = "";
        public int Level { get; set; }
        public string Title { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        /// <summary>When its items were read.</summary>
        public DateTime Seen { get; set; }
        /// <summary>When it was read the first time (a shop new in the market).</summary>
        public DateTime First { get; set; }
        /// <summary>So many readings in a row found nothing changed.</summary>
        public int Calm { get; set; }
        public List<Item> Items { get; set; } = [];
    }

    internal sealed class Item
    {
        public string Name { get; set; } = "";
        public int Vnum { get; set; }
        public int Count { get; set; }
        public long Price { get; set; }
        public int Socket { get; set; }
        public string Bonuses { get; set; } = "";
        [JsonIgnore] public double UnitPrice => Count > 1 ? (double)Price / Count : Price;
        private (string Name, string Bonuses, string Key)? _key;
        /// <summary>Its price group (<see cref="MarketPrice.Key"/>), worked out once.</summary>
        [JsonIgnore] public string Key
        {
            get
            {
                if (_key is not { } k || !ReferenceEquals(k.Name, Name) || !ReferenceEquals(k.Bonuses, Bonuses))
                    _key = k = (Name, Bonuses, MarketPrice.Key(Name, Bonuses));
                return k.Key;
            }
        }
    }

    private sealed class Data
    {
        public string Map { get; set; } = "";
        public DateTime Saved { get; set; }
        public List<Shop> Shops { get; set; } = [];
        public List<double[]> All { get; set; } = [];
        public List<ItemStats> Stats { get; set; } = [];
        public List<MarketWant> Wanted { get; set; } = [];
    }
}
