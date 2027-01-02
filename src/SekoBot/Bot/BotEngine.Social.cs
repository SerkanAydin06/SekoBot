using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// While the bot runs: private messages, requests, the game's questions, our name or a GM in the
/// chat, the server's announcements, drop events and unspent points go to the log and Telegram (see
/// <see cref="SocialWatch"/>); urgent ones also with a sound. The reward items of all drop events are
/// picked up. The game's own lines tell the brain an item on the ground is someone else's, or that a
/// skill was pressed too soon ("WAIT!").
/// </summary>
internal sealed partial class BotEngine
{
    private readonly SocialWatch _social = new();
    /// <summary>Points the character has left to spend, in words ("" none).</summary>
    public string PointsLeft => _social.PointsLeft;
    private bool _toldLoaded;
    private static string ToldPath => Path.Combine(ProfileStore.Directory, ToldMessages.FileName);

    /// <summary>Every event reward ever seen (kept in a file: an event over or the game's list
    /// changed, its item still counts as an event item).</summary>
    private static readonly HashSet<int> _knownEventItems = LoadEventItems();
    private static string EventItemsFile => Path.Combine(ProfileStore.Directory, "etkinlik-esyalari.json");

    private static HashSet<int> LoadEventItems()
    {
        try
        {
            if (File.Exists(EventItemsFile) && System.Text.Json.JsonSerializer.Deserialize<int[]>(File.ReadAllText(EventItemsFile)) is { } saved)
            {
                Loot.EventItems = Loot.AllEventItems = saved;
                return [.. saved];
            }
        }
        // Every error deliberately: this runs as the class is first used, and an error here would leave the bot unusable
        // until PARDUS restarts. Told, not hidden.
        catch (Exception ex)
        {
            Trouble.Tell("Bilinen etkinlik eşyaları okunamadı; liste baştan öğreniliyor", ex);
        }
        return [];
    }

    /// <returns>The items not known before.</returns>
    private static List<int> KeepEventItems(IEnumerable<int> items)
    {
        var fresh = items.Where(Loot.CanBeEvent).Where(_knownEventItems.Add).ToList();
        // Those that got in before this was looked at go, once the items are known.
        bool added = _knownEventItems.RemoveWhere(v => !Loot.CanBeEvent(v)) > 0 | fresh.Count > 0;
        if (added)
            try { Trouble.WriteSafely(EventItemsFile, System.Text.Json.JsonSerializer.Serialize(_knownEventItems.Order().ToArray())); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trouble.Tell("Etkinlik eşyaları kaydedilemedi", ex);
            }
        return fresh;
    }

    /// <summary>
    /// Event items ticked "Topla" in the item list (the user 2026-12-18: the new event's doughs weren't in the list):
    /// a newly seen one at once, all known ones once (<see cref="BotProfile.EventPickVersion"/>). One the user ticked
    /// "At" or "Alma", or unticked later, stays so.
    /// </summary>
    internal static bool TickEventItems(BotProfile profile, IEnumerable<int> fresh, IEnumerable<int> known)
    {
        var items = profile.EventPickVersion >= BotProfile.EventPickUpgrade ? fresh : known.Concat(fresh);
        var add = items.Distinct().Where(v => !profile.LootPick.Contains(v) && !profile.LootThrow.Contains(v) && !profile.LootSkip.Contains(v)).ToList();
        int[] none = [.. profile.LootPick.Where(v => !Loot.IsVnum(v))]; // no items at all (see Loot.CanBeEvent)
        if (none.Length > 0)
            profile.LootPick = [.. profile.LootPick.Except(none)];
        bool changed = add.Count > 0 || none.Length > 0 || profile.EventPickVersion < BotProfile.EventPickUpgrade;
        if (add.Count > 0)
            profile.LootPick = [.. profile.LootPick, .. add]; // replaced, not changed: read elsewhere
        profile.EventPickVersion = BotProfile.EventPickUpgrade;
        return changed;
    }
    private TimeSpan _socialReadAt = TimeSpan.FromDays(-1), _refusedAt = TimeSpan.FromDays(-1);

    /// <summary>What is written beside us is told only where it can be meant for us: not in the town, away from our farm or in a crowd
    /// (the user 2027-01-02: dead at the merchant's, the sale was over and the town's chatter came one by one).</summary>
    internal static bool MeantForUs(bool town, bool awayFromFarm, int playersNear) => !town && !awayFromFarm && playersNear < Crowd;
    internal const int Crowd = 5;

    /// <param name="market">The market scan or fishing goes on (no farm): only told what came, the farm's reactions (channel, picking) left out.</param>
    private void SocialTick(WorldSnapshot world, BotProfile profile, TimeSpan now, bool market = false)
    {
        if (now - _socialReadAt < TimeSpan.FromSeconds(1) || _world?.ReadSocial() is not { } social)
            return;
        _socialReadAt = now;
        HeardChat(social.NewChat);
        List<SocialNotice> notices;
        lock (_social)
        {
            if (!_toldLoaded)
                _social.Told.Load(ToldPath);
            _toldLoaded = true;
            notices = _social.Update(social, profile, world.Level, DateTime.Now, farming: !market && BotRunning && !SellingNow && !_selling && MeantForUs(world.InSafeZone, GoingToFarm(world, profile),
                (world.Players ?? []).Count(pl => RealPlayer(pl) && pl.Position.DistanceXY(world.Player) <= KillerRange)));
            _social.Told.Save(ToldPath, DateTime.Now);
            if (market)
                goto Told;
            _brain.GameSaid(_social.NotOurs, _social.SkillWaits, _social.NoRooms);
            if (_social.VideoTalk is var (filmer, words) && profile.Attack)
                AskLeave($"{filmer} \"{words}\" yazdı");
            else if (_social.BotTalk is var (talker, said) && DateTime.Now - _botTalkAt >= BotTalkCooldown && profile.Attack)
            {
                _botTalkAt = DateTime.Now;
                AskChannel($"💬 {talker} \"bot\" gibi bir şey yazdı (\"{said}\"); kanal değiştiriliyor.");
                Notify($"💬 {CharacterName}: {talker} \"{said}\" yazdı; kanal değiştiriliyor.");
            }
            if (_social.NotOurs > 0 && _world is { } reader && PickProbe.OthersNamed(world, reader.CharacterName))
                reader.TrustOwnerNames();
            if (_social.NotOurs > 0 && now - _refusedAt > TimeSpan.FromSeconds(10) && PickProbe.Refused(world) is { } refused)
            {
                _refusedAt = now;
                _log(refused);
            }
            // Every event's reward, not only the one going on now (an item may still drop or lie around).
            var fresh = KeepEventItems(_social.EventItems);
            if (TickEventItems(profile, fresh, _knownEventItems))
            {
                if (fresh.Count > 0)
                    _log($"🎉 Yeni etkinlik eşyası eşya listesinde \"Topla\" işaretlendi: {string.Join(", ", fresh.Select(Memory.ItemBook.NameOf))}.");
                _brain.ProfileChanged = true;
            }
            Loot.AllEventItems = [.. _knownEventItems];
            Loot.EventItems = profile.EventLoot ? [.. _knownEventItems] : [];
        }
        Told:
        foreach (var notice in notices)
        {
            _log(notice.Text);
            if (notice.Send)
                Notify(notice.Text);
            if (notice.Urgent)
                Alert();
        }
    }

    /// <summary>
    /// The drop events now: the ones going on (also those this character is too low for: said so), the next two;
    /// null when the game's list wasn't read (the bot not running yet).
    /// </summary>
    public (IReadOnlyList<GameEvent> Live, IReadOnlyList<GameEvent> Next)? EventsNow()
    {
        lock (_social)
        {
            if (_social.Events.Count == 0)
                return null;
            var now = DateTime.Now;
            var live = _social.Events.Where(e => e.Active || now >= e.Start && now < e.End).OrderBy(e => e.End).ToList();
            var next = _social.Events.Where(e => e.Start > now && !live.Contains(e)).OrderBy(e => e.Start).Take(2).ToList();
            return (live, next);
        }
    }

    /// <summary>The drop events for the window: the ones going on now first, then the next ones.</summary>
    public string EventsSummary()
    {
        lock (_social)
        {
            var now = DateTime.Now;
            var active = _social.ActiveEvents;
            var next = _social.Events.Where(e => e.Start > now).OrderBy(e => e.Start).Take(2).ToList();
            if (active.Count == 0 && next.Count == 0)
                return _social.Events.Count == 0 ? "Bot çalışınca görünür." : "Şu an etkinlik yok.";
            var lines = active.Select(e => $"▶ {ItemBook.NameOf(e.Item)} — {e.End:HH:mm}'e kadar")
                .Concat(next.Select(e => $"{e.Start:HH:mm} {ItemBook.NameOf(e.Item)}" + (e.MinLevel > 1 ? $" (Sv {e.MinLevel}+)" : "")));
            return string.Join("\n", lines);
        }
    }
}
