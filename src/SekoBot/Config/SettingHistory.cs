using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.Config;

/// <summary>One setting changed: from what to what, or what was put on and taken off a list.</summary>
internal sealed class SettingChange
{
    /// <summary>The setting ("PullMaxMobs", "Keys.Attack").</summary>
    public string Name { get; set; } = "";
    public JsonNode? Old { get; set; }
    public JsonNode? New { get; set; }
    public List<JsonNode?>? Added { get; set; }
    public List<JsonNode?>? Removed { get; set; }
}

/// <summary>The changes made together in one PARDUS (within a few minutes).</summary>
internal sealed class SettingEntry
{
    public DateTime AtUtc { get; set; }
    public string Profile { get; set; } = "";
    public string Machine { get; set; } = "";
    public string Character { get; set; } = "";
    public List<SettingChange> Changes { get; set; } = [];
}

/// <summary>
/// What was changed in the profiles, when and on which computer, kept beside them and shared in the pool (items ticked "Topla" came
/// back twice in December 2026 and nobody could tell from where), and how to put one back.
/// </summary>
internal static class SettingHistory
{
    internal const string FileName = "profiller-gecmis.json";
    internal static string File => NamedProfiles.Folder + "-gecmis.json";
    internal const int Most = 300;
    /// <summary>A slider dragged is one change, not thirty.</summary>
    internal static readonly TimeSpan Together = TimeSpan.FromMinutes(3);

    /// <summary>Lists whose order says nothing: told as what came and what went.</summary>
    private static readonly HashSet<string> Lists =
    [
        nameof(BotProfile.LootPick), nameof(BotProfile.LootSkip), nameof(BotProfile.LootThrow), nameof(BotProfile.LootBonuses), nameof(BotProfile.MarketWanted),
        nameof(BotProfile.VisionStayItems), nameof(BotProfile.VisionSellItems), nameof(BotProfile.VisionThrowItems),
    ];

    /// <summary>PARDUS's own bookkeeping, not somebody's change.</summary>
    private static readonly HashSet<string> Own = [nameof(BotProfile.EventPickVersion), nameof(BotProfile.LootVersion)];

    private static readonly HashSet<string> Shares =
    [
        nameof(BotProfile.FleeAtHp), nameof(BotProfile.FleeUntilHp), nameof(BotProfile.PotionHpBelow), nameof(BotProfile.PotionMpBelow), nameof(BotProfile.PullMinHp), nameof(BotProfile.ReviveHealTo),
    ];

    internal static readonly Dictionary<string, string> Titles = new()
    {
        [nameof(BotProfile.SkillEverySec)] = "Beceri aralıkları (sn)", [nameof(BotProfile.AutoSkills)] = "Becerileri kendisi kullansın", [nameof(BotProfile.AreaSkillMinMobs)] = "Alan becerisi: en az mob",
        [nameof(BotProfile.SpendStats)] = "Statü puanlarını dağıt", [nameof(BotProfile.StatFirst)] = "Statü puanı: 1. sıra", [nameof(BotProfile.StatSecond)] = "Statü puanı: 2. sıra", [nameof(BotProfile.StatThird)] = "Statü puanı: 3. sıra",
        [nameof(BotProfile.SpendSkills)] = "Beceri puanlarını dağıt", [nameof(BotProfile.SkillFirst)] = "Beceri puanı: 1. sıra", [nameof(BotProfile.SkillSecond)] = "Beceri puanı: 2. sıra", [nameof(BotProfile.SkillThird)] = "Beceri puanı: 3. sıra",
        [nameof(BotProfile.RetreatAtPotions)] = "Kaç HP iksiri kalınca kaç", [nameof(BotProfile.FleeAtHp)] = "Kaçma sınırı (can %)", [nameof(BotProfile.FleeUntilHp)] = "Kaçınca dolacak can",
        [nameof(BotProfile.SkillGapMs)] = "Beceriler arası (ms)", [nameof(BotProfile.SkillCastMs)] = "Beceri süresi (ms)", [nameof(BotProfile.PotionHpBelow)] = "HP iksiri (%)", [nameof(BotProfile.PotionMpBelow)] = "MP iksiri (%)",
        [nameof(BotProfile.PotionCooldownMs)] = "İksir arası (ms)", [nameof(BotProfile.PullGroups)] = "Mobları toplayıp birden kes", [nameof(BotProfile.PullMaxMobs)] = "En fazla mob",
        [nameof(BotProfile.PullAreaMetres)] = "Toplama alanı (metre)", [nameof(BotProfile.PullMinHp)] = "Mob toplamak için en az can", [nameof(BotProfile.AutoArea)] = "Güçlü moblara gitme",
        [nameof(BotProfile.FarmSpot)] = "En iyi farm alanı", [nameof(BotProfile.MySpot)] = "Kaydedilen farm alanı", [nameof(BotProfile.UseFarmSpot)] = "Kayıtlı alanda başla", [nameof(BotProfile.LeashMeters)] = "Alan sınırı (metre)",
        [nameof(BotProfile.ReviveOnDeath)] = "Ölünce yeniden başla", [nameof(BotProfile.ReviveHealTo)] = "Dirilince dolacak can", [nameof(BotProfile.Attack)] = "Saldırı açık", [nameof(BotProfile.FollowName)] = "Takip edilecek karakter",
        [nameof(BotProfile.AttackersFirst)] = "Önce bana saldıranı kes", [nameof(BotProfile.MaxMobLevel)] = "En yüksek mob seviyesi", [nameof(BotProfile.OnlyMobs)] = "Sadece bu moblar", [nameof(BotProfile.SkipMobs)] = "Bu mobları atla",
        [nameof(BotProfile.Metins)] = "Metin taşları", [nameof(BotProfile.PickUpDrops)] = "Yerdeki eşyaları topla", [nameof(BotProfile.LootYang)] = "Yang topla", [nameof(BotProfile.LootPotions)] = "İksir topla",
        [nameof(BotProfile.LootEquipment)] = "Silah / zırh topla", [nameof(BotProfile.LootOther)] = "Diğer eşyaları topla", [nameof(BotProfile.DropRangeMetres)] = "Eşyaya gitme uzaklığı (metre)",
        [nameof(BotProfile.StopInSafeZone)] = "Şehre girince dur", [nameof(BotProfile.QuitOnIpChange)] = "IP değişirse oyunu kapat", [nameof(BotProfile.ForbidSameIp)] = "Aynı IP'den girişi yasakla", [nameof(BotProfile.Breaks)] = "Ara sıra kısa mola ver",
        [nameof(BotProfile.BreakEveryMin)] = "Kısa mola aralığı (dk)", [nameof(BotProfile.BreakSeconds)] = "Kısa mola süresi (sn)", [nameof(BotProfile.LogoutBreaks)] = "Belli aralıkla oyundan çık",
        [nameof(BotProfile.LogoutPlayMin)] = "Çalışma süresi (dk)", [nameof(BotProfile.LogoutRestMin)] = "Mola süresi (dk)", [nameof(BotProfile.StopAtLevel)] = "Bu seviyede dur", [nameof(BotProfile.StopAfterHours)] = "Şu kadar saat sonra dur",
        [nameof(BotProfile.StopNearGm)] = "GM görünce dur", [nameof(BotProfile.LootEquipmentMinGold)] = "Silah / zırh satış fiyatı en az", [nameof(BotProfile.LootBonuses)] = "Efsun listesi",
        [nameof(BotProfile.LootBonusMaxLevel)] = "Efsunu için en fazla seviye", [nameof(BotProfile.MarketWanted)] = "Pazarda arananlar", [nameof(BotProfile.MarketBirdsEye)] = "Pazarda kuş bakışı kamera",
        [nameof(BotProfile.MarketNotify)] = "Aranan bulununca Telegram", [nameof(BotProfile.MarketOwnTell)] = "Dükkânımdan satılınca Telegram", [nameof(BotProfile.MarketFlipTell)] = "Al-sat fırsatı Telegram",
        [nameof(BotProfile.MarketFlipLeast)] = "Al-sat: en az kâr", [nameof(BotProfile.MarketFreshGame)] = "Pazarda oyun ağırlaşınca yeniden açsın", [nameof(BotProfile.MarketRefreshMinutes)] = "Dükkân yeniden okuma (dk)",
        [nameof(BotProfile.MarketDeals)] = "Kelepirleri bildir", [nameof(BotProfile.MarketDealPercent)] = "Kelepir indirimi (%)", [nameof(BotProfile.MarketAutoRefresh)] = "Pazar listesi kendisi yenilensin",
        [nameof(BotProfile.LootAlways)] = "Her zaman alınacak adlar", [nameof(BotProfile.LootPick)] = "\"Topla\" listesi", [nameof(BotProfile.LootSkip)] = "\"Alma\" listesi", [nameof(BotProfile.LootThrow)] = "\"At\" listesi",
        [nameof(BotProfile.LootOwnClass)] = "Sadece kendi sınıfım", [nameof(BotProfile.LootRewards)] = "Ödül ve özel eşyalar", [nameof(BotProfile.EventLoot)] = "Etkinlik eşyaları",
        [nameof(BotProfile.ThrowWhenInventoryFull)] = "Çanta dolunca atılacakları at", [nameof(BotProfile.SellToNpc)] = "Satıcıya sat", [nameof(BotProfile.BuyPotions)] = "Satıcıdan iksir al",
        [nameof(BotProfile.BuyPotionsBelow)] = "İksir şu sayının altında alınır", [nameof(BotProfile.BuyPotionsUpTo)] = "İksir şu sayıya tamamlanır", [nameof(BotProfile.BuyHpPotionSize)] = "HP iksiri boyu",
        [nameof(BotProfile.BuyMpPotionSize)] = "MP iksiri boyu", [nameof(BotProfile.KeepYang)] = "Harcanmayacak yang", [nameof(BotProfile.AvoidPlayerMinutes)] = "Oyuncu şu kadar dk kalınca", [nameof(BotProfile.AvoidPlayerExpDrop)] = "EXP düşüşü (%)",
        [nameof(BotProfile.PvpGuard)] = "Oyuncu saldırısına karşı koruma", [nameof(BotProfile.CrowdGuard)] = "Botlar aynı yerde kasmasın", [nameof(BotProfile.MoveAwayFromPlayers)] = "Oyuncu gelince başka alana geç",
        [nameof(BotProfile.FishAutoPick)] = "Balık resmini bot seçsin", [nameof(BotProfile.FishNotify)] = "Balık takılınca Telegram", [nameof(BotProfile.NotifyWhispers)] = "Bildirim: fısıltı", [nameof(BotProfile.NotifyRequests)] = "Bildirim: takas / grup isteği",
        [nameof(BotProfile.NotifyMentions)] = "Bildirim: sohbette adım ya da GM", [nameof(BotProfile.NotifyBonusItems)] = "Bildirim: efsunlu eşya", [nameof(BotProfile.NotifyEvents)] = "Bildirim: etkinlik", [nameof(BotProfile.NotifyPoints)] = "Bildirim: dağıtılmamış puan",
        [nameof(BotProfile.NotifyBonus)] = "Bildirim: bonus", [nameof(BotProfile.NotifyDrops)] = "Bildirim: eşya düşünce", [nameof(BotProfile.NotifyLevelUp)] = "Bildirim: seviye", [nameof(BotProfile.NotifyUpdates)] = "Bildirim: güncelleme",
        [nameof(BotProfile.NotifySells)] = "Bildirim: satış", [nameof(BotProfile.NotifyBans)] = "Bildirim: ban mesajı", [nameof(BotProfile.NotifyStuck)] = "Bildirim: sıkışma",
        [nameof(BotProfile.VisionStayItems)] = "Görüntü: \"Tut\" listesi", [nameof(BotProfile.VisionSellItems)] = "Görüntü: \"Sat\" listesi", [nameof(BotProfile.VisionThrowItems)] = "Görüntü: \"At\" listesi",
        ["Keys.Attack"] = "Tuş: saldırı", ["Keys.Pickup"] = "Tuş: eşya alma", ["Keys.HpPotion"] = "Tuş: HP iksiri", ["Keys.MpPotion"] = "Tuş: MP iksiri",
    };

    internal static string TitleOf(string name) => Titles.GetValueOrDefault(name) ?? (name.StartsWith("Keys.", StringComparison.Ordinal) ? "Tuş: " + name[5..] : name.StartsWith("Vision", StringComparison.Ordinal) ? "Görüntü: " + name[6..] : name);

    // ── What changed ──

    /// <summary>A wanted item without how many were bought (that grows by itself).</summary>
    private static string Bare(JsonNode? item)
    {
        if (item is not JsonObject row || !row.ContainsKey(nameof(MarketWant.Bought)))
            return item?.ToJsonString() ?? "null";
        var copy = row.DeepClone().AsObject();
        copy.Remove(nameof(MarketWant.Bought));
        copy.Remove(nameof(MarketWant.BuyLeft));
        return copy.ToJsonString();
    }

    private static List<JsonNode?> Without(JsonArray of, JsonArray those)
    {
        var there = those.Select(Bare).ToHashSet();
        return [.. of.Where(i => !there.Contains(Bare(i))).Select(i => i?.DeepClone())];
    }

    /// <summary>The settings that differ; one that only one of them has (a newer PARDUS knows more) isn't a change.</summary>
    internal static List<SettingChange> Differences(string before, string after)
    {
        var changes = new List<SettingChange>();
        if (JsonNode.Parse(before) is JsonObject old && JsonNode.Parse(after) is JsonObject now)
            Compare("", old, now, changes);
        return changes;
    }

    private static void Compare(string head, JsonObject old, JsonObject now, List<SettingChange> changes)
    {
        foreach (var (key, value) in now)
        {
            if (!old.TryGetPropertyValue(key, out var had) || JsonNode.DeepEquals(had, value) || Own.Contains(key) || NamedProfiles.Outside(key))
                continue;
            string name = head + key;
            if (name == nameof(BotProfile.Keys) && had is JsonObject keysOld && value is JsonObject keysNow)
                Compare(name + ".", keysOld, keysNow, changes);
            else if (Lists.Contains(name) && had is JsonArray a && value is JsonArray b)
            {
                var (added, removed) = (Without(b, a), Without(a, b));
                if (added.Count + removed.Count > 0)
                    changes.Add(new() { Name = name, Added = added, Removed = removed });
            }
            else
                changes.Add(new() { Name = name, Old = had?.DeepClone(), New = value?.DeepClone() });
        }
    }

    /// <summary>A later change put onto an earlier one; false: nothing is left of the two.</summary>
    private static bool Join(SettingChange first, SettingChange then)
    {
        if (first.Added == null || first.Removed == null || then.Added == null || then.Removed == null)
        {
            first.New = then.New?.DeepClone();
            return !JsonNode.DeepEquals(first.Old, first.New);
        }
        foreach (var (came, went) in new[] { (then.Added, first.Removed), (then.Removed, first.Added) })
            foreach (var item in came)
                if (went.FindIndex(i => Bare(i) == Bare(item)) is >= 0 and var at)
                    went.RemoveAt(at);
                else
                    (ReferenceEquals(came, then.Added) ? first.Added : first.Removed).Add(item?.DeepClone());
        return first.Added.Count + first.Removed.Count > 0;
    }

    /// <summary>Written down; the same PARDUS's changes within a few minutes are one entry.</summary>
    internal static void Record(string profile, string before, string after, string machine, string character, DateTime utc)
    {
        var changes = Differences(before, after);
        if (changes.Count == 0)
            return;
        SharedFile.Update<Dictionary<string, SettingEntry>>(File, all =>
        {
            var entry = all.Values.Where(e => e.Machine == machine && e.Character == character && e.Profile == profile).MaxBy(e => e.AtUtc);
            if (entry == null || utc - entry.AtUtc > Together || utc < entry.AtUtc)
                all[$"{utc:yyyyMMddHHmmssfff}-{machine}-{Environment.ProcessId}"] = entry = new() { AtUtc = utc, Profile = profile, Machine = machine, Character = character };
            foreach (var change in changes)
                if (entry.Changes.Find(c => c.Name == change.Name) is not { } had)
                    entry.Changes.Add(change);
                else if (!Join(had, change))
                    entry.Changes.Remove(had);
            foreach (string gone in all.Where(e => e.Value.Changes.Count == 0).Select(e => e.Key).Concat(all.OrderByDescending(e => e.Value.AtUtc).Skip(Most).Select(e => e.Key)).ToList())
                all.Remove(gone);
        });
    }

    /// <summary>The newest first.</summary>
    internal static List<SettingEntry> Load(string? file = null)
    {
        file ??= File;
        try
        {
            return !System.IO.File.Exists(file) ? [] : [.. (JsonSerializer.Deserialize<Dictionary<string, SettingEntry>>(System.IO.File.ReadAllText(file)) ?? []).Values.OrderByDescending(e => e.AtUtc)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    // ── Putting back ──

    /// <summary>The profile with this one change taken back (the list keeps what else was put on it since).</summary>
    internal static string Undone(string json, SettingChange change)
    {
        var all = JsonNode.Parse(json)!.AsObject();
        var (at, key) = (all, change.Name);
        if (change.Name.StartsWith("Keys.", StringComparison.Ordinal) && all[nameof(BotProfile.Keys)] is JsonObject keys)
            (at, key) = (keys, change.Name[5..]);
        if (change.Added == null || change.Removed == null)
            at[key] = change.Old?.DeepClone();
        else if (at[key] is JsonArray list)
        {
            var gone = change.Added.Select(Bare).ToHashSet();
            for (int i = list.Count - 1; i >= 0; i--)
                if (gone.Contains(Bare(list[i])))
                    list.RemoveAt(i);
            var there = list.Select(Bare).ToHashSet();
            foreach (var item in change.Removed.Where(i => !there.Contains(Bare(i))))
                list.Add(item?.DeepClone());
        }
        return all.ToJsonString();
    }

    // ── In words ──

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static string ValueWords(string name, JsonNode? value)
    {
        switch (value)
        {
            case null:
                return "yok";
            case JsonValue one when one.TryGetValue(out bool on):
                return on ? "açık" : "kapalı";
            // Kept as the number of the choice ("0 → 1" told nothing).
            case JsonValue one when name is nameof(BotProfile.StatFirst) or nameof(BotProfile.StatSecond) && one.TryGetValue(out int stat):
                return stat == (int)StatKind.None ? "seçilmedi" : Bot.PointPlan.Name((StatKind)stat);
            case JsonValue one when one.TryGetValue(out double number):
                return Shares.Contains(name) ? "%" + (number * 100).ToString("0", Turkish) : number.ToString("#,0.##", Turkish);
            case JsonValue one when one.TryGetValue(out string? text):
                return name == nameof(BotProfile.Metins) ? text switch { "Prefer" => "önce onlara git", "Skip" => "atla", _ => "normal mob gibi" } : text.Length == 0 ? "boş" : $"\"{text}\"";
            case JsonArray row:
                return string.Join(" / ", row.Select(v => ValueWords(name, v)));
            default:
                return "başka bir yer";
        }
    }

    private static string ItemWords(string name, JsonNode? item)
    {
        try
        {
            return name switch
            {
                nameof(BotProfile.LootPick) or nameof(BotProfile.LootSkip) or nameof(BotProfile.LootThrow) => ItemBook.NameOf(item!.GetValue<int>()),
                nameof(BotProfile.LootBonuses) when item.Deserialize<BonusWant>() is { } b => $"{ItemBonuses.NameOf(b.Type)} en az {b.Min}{(b.Items.Length > 0 ? $" ({b.Items})" : "")}",
                nameof(BotProfile.MarketWanted) when item.Deserialize<MarketWant>() is { } w => w.Label() + (w.MaxPrice > 0 ? $" ≤ {w.MaxPrice.ToString("#,0", Turkish)}" : "") + (w.BuyMost > 0 ? $", en çok {w.BuyMost} tane al" : ""),
                _ => item?.ToString() ?? "",
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return "?"; }
    }

    /// <summary>"15 → 20", "eklendi: Kemik, Diş · çıkarıldı: Ok ve 12 tane daha".</summary>
    internal static string Words(SettingChange change, int most = 4)
    {
        if (change.Added == null || change.Removed == null)
            return $"{ValueWords(change.Name, change.Old)} → {ValueWords(change.Name, change.New)}";
        string Row(string word, List<JsonNode?> items) => $"{word}: {string.Join(", ", items.Take(most).Select(i => ItemWords(change.Name, i)))}{(items.Count > most ? $" ve {items.Count - most} tane daha" : "")}";
        return string.Join(" · ", new[] { change.Added.Count > 0 ? Row("eklendi", change.Added) : "", change.Removed.Count > 0 ? Row("çıkarıldı", change.Removed) : "" }.Where(t => t.Length > 0));
    }

    /// <summary>For one line of the log.</summary>
    internal static string Line(IReadOnlyList<SettingChange> changes) =>
        string.Join(" | ", changes.Take(3).Select(c => $"{TitleOf(c.Name)}: {Words(c, 3)}")) + (changes.Count > 3 ? $" | ve {changes.Count - 3} ayar daha" : "");
}
