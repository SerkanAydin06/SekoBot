using System.Globalization;
using System.Text;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>Whether an item in the bag is kept or thrown, and why (for the log).</summary>
internal readonly record struct ItemVerdict(bool Throw, string Why, ItemInfo? Info)
{
    /// <summary>Left in the bag (neither thrown nor sold): the slot becomes the user's, never touched again.</summary>
    public bool Stay { get; init; }
}

/// <summary>
/// GÖRÜNTÜ mode: an item's name read off the screen (its tooltip in the inventory) found in the saved item data
/// (esya-bilgisi.json: name, type, shop price) and judged by the mode's own settings: potions and everything that
/// isn't a weapon, armour or material always kept; weapons and armour kept when worth enough (the shop's price or
/// the market's cheapest of the last days, the higher); the names the user wrote kept or thrown whatever they are.
/// Nothing of this reads the game's memory: only files saved before.
/// </summary>
internal static class VisionItems
{
    /// <summary>A name for comparing: lower case, no spaces, Turkish letters plain (the reader may miss the dots).</summary>
    internal static string Plain(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char ch in name.ToLower(new CultureInfo("tr-TR")))
            sb.Append(ch switch
            {
                'ı' or 'i' or 'î' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c',
                ' ' or '\t' or '.' or '\'' => '\0',
                // The reader may take the + of an upgrade for a dot or a star.
                '•' or '*' or '÷' or '†' or '‡' or '·' => '+',
                _ => ch,
            });
        return sb.ToString().Replace("\0", "");
    }

    private sealed record NameMap(Dictionary<string, ItemInfo> Map, int Count);
    private static volatile NameMap? _byName;

    private static Dictionary<string, ItemInfo> ByName()
    {
        // Map and count kept as one: two threads building at once can't leave an old map with the new count.
        int count = ItemBook.Count;
        if (_byName is { } known && known.Count == count)
            return known.Map;
        var map = new Dictionary<string, ItemInfo>();
        foreach (var info in ItemBook.All().OrderBy(i => i.Vnum))
            map.TryAdd(Plain(info.Name), info);
        // The count from before: an item learned meanwhile isn't in the map, so it is made again next time.
        _byName = new NameMap(map, count);
        return map;
    }

    /// <summary>The saved item with this name (read off the screen: one or two letters may be read wrong).</summary>
    public static ItemInfo? Find(string read)
    {
        if (FindRead(read) is { } found)
            return found;
        // The chat's item picture read as a letter or two before the name ("C) Geniş Kılıç+1", "O Keşiş Plaka Zırh+0").
        var words = read.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int skip = 1; skip <= 2 && skip < words.Length; skip++)
        {
            string w = words[skip - 1];
            if (w.Length > 2 && w.All(char.IsLetter))
                break;
            if (FindRead(string.Join(' ', words.Skip(skip))) is { } after)
                return after;
        }
        return null;
    }

    private static ItemInfo? FindRead(string read)
    {
        string want = Plain(read);
        if (want.Length < 3)
            return null;
        var byName = ByName();
        if (byName.TryGetValue(want, out var exact))
            return exact;
        // The start of a longer name cut off (half hidden behind another label): not taken for a like one. Seen: "lan
        // Yelpazesi+0" of "Siyah Kaplan Yelpazesi+0" (120 yang) found as "Yılan yelpazesi+0" (72.000 yang) and chased as
        // important while it was junk. Read again instead.
        if (byName.Keys.Any(n => n.Length >= want.Length + 3 && n.EndsWith(want, StringComparison.Ordinal)))
            return null;
        // The upgrade at the end must match exactly ("+0" ≠ "+3": another price).
        string plus = UpgradeOf(want);
        ItemInfo? best = null;
        int bestDistance = int.MaxValue;
        // Long names may have a few more read wrong ("Zincir Kapşarl" for "Zincir Kapşon").
        int most = want.Length <= 6 ? 1 : want.Length < 12 ? 2 : 3;
        foreach (var (name, info) in byName)
        {
            if (Math.Abs(name.Length - want.Length) > most || UpgradeOf(name) != plus)
                continue;
            int d = Distance(name, want, most);
            if (d < bestDistance)
                (best, bestDistance) = (info, d);
        }
        return bestDistance <= most ? best : null;
    }

    /// <summary>Whether another saved item's name starts with this whole name and goes on with another word.</summary>
    internal static bool StartOfLonger(string name)
    {
        string want = Plain(name);
        string spaced = name.Trim().ToLower(new CultureInfo("tr-TR")) + " ";
        return ItemBook.All().Any(i => i.Name.Length > name.Length + 1 && i.Name.ToLower(new CultureInfo("tr-TR")).StartsWith(spaced, StringComparison.Ordinal)
                                       && Plain(i.Name) != want);
    }

    /// <summary>Whether another saved item's name ends with this read (its start cut off under another label: "lan
    /// Yelpazesi+0" of "Siyah Kaplan Yelpazesi+0", 2026-12-10/11 taken for the 72.000 yang "Yılan yelpazesi+0").</summary>
    internal static bool EndOfLonger(string read)
    {
        string end = read.Trim().ToLower(new CultureInfo("tr-TR"));
        if (end.Length < 4)
            return false;
        // A letter misread allowed on a long one ("Ian Yelpazesi+0": l read as I).
        int most = end.Length >= 8 ? 1 : 0;
        return ItemBook.All().Any(i =>
        {
            string name = i.Name.Trim().ToLower(new CultureInfo("tr-TR"));
            return name.Length > end.Length + 1 && Distance(name[^end.Length..], end, most + 1) <= most;
        });
    }

    private static string UpgradeOf(string plain)
    {
        int i = plain.LastIndexOf('+');
        return i < 0 ? "" : plain[i..];
    }

    /// <summary>How many letters differ (stops counting past <paramref name="most"/>).</summary>
    internal static int Distance(string a, string b, int most)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
            prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int rowLeast = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                rowLeast = Math.Min(rowLeast, cur[j]);
            }
            if (rowLeast > most)
                return most + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    private static IEnumerable<string> Names(string list) =>
        list.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(Plain).Where(n => n.Length >= 2);

    /// <summary><see cref="BotProfile.VisionOtherItems"/>: sold, left in the bag, thrown.</summary>
    public const int OtherItemsSell = 0, OtherItemsStay = 1, OtherItemsThrow = 2;

    /// <summary>What the item is worth: the shop's price or the market's cheapest of its last day, the higher.</summary>
    public static int Worth(ItemInfo info, Func<string, double?>? market) =>
        (int)Math.Max(VisionPriceBook.Price(info.Name) ?? info.Sell, market?.Invoke(info.Name) ?? 0);

    /// <summary>One of the game's event items (the list the memory mode learnt from the event notices).</summary>
    public static bool IsEvent(ItemInfo? info) => info != null && Array.IndexOf(EventVnums(), info.Vnum) >= 0;

    private static int[]? _eventFile;
    /// <summary>The event items: as the memory mode keeps them now, else read once from its file (the screen mode
    /// never reads the game's memory, so it may not have loaded them).</summary>
    private static int[] EventVnums()
    {
        var live = SekoBot.Memory.Loot.AllEventItems;
        if (live.Length > 0)
            return live;
        if (_eventFile != null)
            return _eventFile;
        try
        {
            string file = Path.Combine(SekoBot.Config.ProfileStore.Directory, "etkinlik-esyalari.json");
            _eventFile = File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<int[]>(File.ReadAllText(file)) ?? [] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _eventFile = [];
        }
        return _eventFile;
    }

    /// <summary>A potion (HP / MP…): picked up by the bot it is drunk, not sold.</summary>
    /// <summary>A potion: HP / MP, or one that raises a stat a while (purple, green: "USE_ABILITY_UP"; 2026-12-11 a purple
    /// one was shown "satılacak").</summary>
    public static bool IsPotion(ItemInfo? info) => info?.SubType is { } sub && (sub.Contains("POTION") || sub == "USE_ABILITY_UP");

    /// <summary>What the bot does with an item it picked up: thrown, or sold at the seller (nothing it picks is kept:
    /// the user: "bundan sonra alınacak herşey ya atılacak ya satılacaktır").</summary>
    public static ItemVerdict Judge(string read, BotProfile p, Func<string, double?>? market = null)
    {
        string plain = Plain(read);
        var info = Find(read);
        string name = info?.Name ?? read;
        // Picked in the item list (the item itself, every upgrade of it), left in the bag first (the user: "atılmaması
        // gereken bazı etkinlik itemleri oluyor").
        string kind = Plain(VisionIconBook.Base(name));
        bool Listed(List<string> list) => list.Any(n => Plain(n) == kind);
        if (Listed(p.VisionStayItems))
            return new(false, $"{name}: listede \"Tut\" seçili, tutulacak", info) { Stay = true };
        if (Listed(p.VisionSellItems))
            return new(false, $"{name}: listede \"Sat\" seçili, satılacak", info);
        if (Listed(p.VisionThrowItems))
            return new(true, $"{name}: listede \"At\" seçili", info);
        // The game's event items (learnt from its event notices, kept in etkinlik-esyalari.json): always picked, never
        // sold or thrown (the user, 2026-12-09: "kesinlikle toplanacak etkinlik itemleri").
        if (IsEvent(info))
            return new(false, $"{name}: etkinlik eşyası, tutulacak", info) { Stay = true };
        if (Names(p.VisionStayNames).Any(plain.Contains))
            return new(false, $"{name}: \"tut\" listesinde, tutulacak", info) { Stay = true };
        if (Names(p.VisionKeepNames).Any(plain.Contains))
            return new(false, $"{name}: \"atma\" listesinde, satılacak", info);
        if (Names(p.VisionThrowNames).Any(plain.Contains))
            return new(true, $"{name}: \"her zaman at\" listesinde", info);
        if (info == null)
            return new(false, $"{read}: kayıtlı eşya bilgisinde bulunamadı, atılmıyor (satılacak)", null);
        int worth = Worth(info, market);
        switch (info.Type)
        {
            case "ITEM_WEAPON" or "ITEM_ARMOR":
                return worth >= p.VisionKeepMinValue
                    ? new(false, $"{name}: değeri {worth:N0} yang (en az {p.VisionKeepMinValue:N0}), satılacak", info)
                    : new(true, $"{name}: değeri {worth:N0} yang (satmak için en az {p.VisionKeepMinValue:N0} isteniyor)", info);
            case "ITEM_MATERIAL" or "ITEM_METIN":
                if (p.VisionKeepMaterials || worth >= p.VisionKeepMinValue)
                    return new(false, $"{name}: malzeme, satılacak", info);
                return new(true, $"{name}: malzeme, değeri {worth:N0} yang", info);
            default:
                // Potions drunk; the rest (event and quest items, boxes, costumes…) as the setting says.
                if (IsPotion(info))
                    return new(false, $"{name}: iksir, içilecek", info);
                return p.VisionOtherItems switch
                {
                    OtherItemsStay => new(false, $"{name}: silah / zırh / malzeme değil, tutulacak", info) { Stay = true },
                    OtherItemsThrow => new(true, $"{name}: silah / zırh / malzeme değil, atılacak", info),
                    _ => new(false, $"{name}: silah / zırh / malzeme değil, satılacak", info),
                };
        }
    }

    /// <summary>
    /// Why an item seen on the ground is important (null: it isn't): picked in the item list ("Tut" / "Sat"), or worth at
    /// least <see cref="BotProfile.VisionImportantValue"/>. Never what would be thrown, nor potions. An item whose upgrade
    /// wasn't read (<paramref name="sure"/> false): its lowest upgrade's worth.
    /// </summary>
    public static string? Important(string name, BotProfile p, Func<string, double?>? market = null, bool sure = true)
    {
        var info = Find(name);
        if (info == null || IsPotion(info))
            return null;
        string kind = Plain(VisionIconBook.Base(info.Name));
        if (p.VisionStayItems.Any(n => Plain(n) == kind))
            return "listede \"Tut\" seçili";
        if (p.VisionSellItems.Any(n => Plain(n) == kind))
            return "listede \"Sat\" seçili";
        if (p.VisionThrowItems.Any(n => Plain(n) == kind))
            return null;
        if (IsEvent(info))
            return "etkinlik eşyası";
        if (p.VisionImportantValue <= 0)
            return null;
        var v = Judge(info.Name, p, market);
        if (v.Throw)
            return null;
        int worth = Worth(info, market);
        return worth >= p.VisionImportantValue ? $"değeri {worth:N0} yang" + (sure ? "" : " ya da daha çok") : null;
    }

    /// <summary>
    /// The verdict for an item known only by its picture (its name without "+N"): the same for every upgrade of it in
    /// the saved item data, or null (it depends on the upgrade: its name read to know).
    /// </summary>
    public static ItemVerdict? JudgeBase(string baseName, BotProfile p, Func<string, double?>? market = null, int upTo = int.MaxValue)
    {
        string want = Plain(baseName);
        // Only the upgrades up to upTo (on the ground: what mobs drop; the bag's own items are judged on all of them).
        static int Upgrade(string key, int from) => int.TryParse(key[(from + 1)..], out int n) ? n : 0;
        var all = ByName().Where(kv => kv.Key == want || (kv.Key.StartsWith(want, StringComparison.Ordinal) && kv.Key.Length > want.Length && kv.Key[want.Length] == '+'
                                                          && Upgrade(kv.Key, want.Length) <= upTo))
            .Select(kv => kv.Value).ToList();
        if (all.Count == 0)
            return null;
        ItemVerdict? first = null;
        foreach (var info in all)
        {
            var v = Judge(info.Name, p, market);
            if (first is { } f && (f.Throw != v.Throw || f.Stay != v.Stay))
                return null;
            first ??= v;
        }
        var one = first!.Value;
        string why = one.Why.IndexOf(": ", StringComparison.Ordinal) is int k and >= 0 ? one.Why[(k + 2)..] : one.Why;
        return one with { Why = $"{baseName} (resminden tanındı): {why}" };
    }

    /// <summary>
    /// A bag slot's item judged by the name known for it (read from the chat with its "+N", or from its picture without):
    /// a potion is drunk, never the bot's to sell (kept like an item to keep); null when it can't be told.
    /// </summary>
    public static ItemVerdict? BagVerdict(string name, BotProfile p, Func<string, double?>? market = null)
    {
        // Only the item of this very name (the lookup forgives a few letters: "Demir Plaka Zırh" found "Keşiş Plaka
        // Zırh", worth little, and a "Tut" armour was marked to throw; 2026-12-11).
        string kind = Plain(VisionIconBook.Base(name));
        ItemInfo? Same(ItemInfo? i) => i != null && Plain(VisionIconBook.Base(i.Name)) == kind ? i : null;
        var exact = Same(Find(name));
        var info = exact ?? Same(Find(VisionIconBook.Base(name) + "+0"));
        // A potion named by its picture without its size ("Kırmızı İksir" for "Kırmızı İksir(K)"; 2026-12-12 its slot
        // stayed the bot's, shown "satılacak"): the potion that starts so.
        if (info == null && Find(name) is { } potion && IsPotion(potion) && Plain(potion.Name).StartsWith(kind, StringComparison.Ordinal))
            info = potion;
        if (IsPotion(info))
            return new(false, $"{info!.Name}: iksir, içilecek", info) { Stay = true };
        return exact != null ? Judge(name, p, market) : JudgeBase(VisionIconBook.Base(name), p, market);
    }

    /// <summary>The market's cheapest price of an item on its last day, from the saved price history of this server.</summary>
    public static Func<string, double?> Market(string folder)
    {
        MarketHistory? history = null;
        try
        {
            string server = File.Exists(Path.Combine(folder, "son-sunucu.txt")) ? File.ReadAllText(Path.Combine(folder, "son-sunucu.txt")).Trim() : "";
            var dir = Path.Combine(folder, server);
            if (server.Length > 0 && Directory.Exists(dir))
            {
                var file = Directory.GetFiles(dir, "pazar-gecmis-*.json").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                if (file != null)
                {
                    string map = Path.GetFileNameWithoutExtension(file)["pazar-gecmis-".Length..];
                    history = MarketHistory.Load(dir, map);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return name => history?.Of(name) is { Count: > 0 } days ? days[^1].Min : null;
    }
}
