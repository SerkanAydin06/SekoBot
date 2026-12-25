using SekoBot.Config;
using SekoBot.Vision;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// BELLEK mode: when the bot changes channel by itself (the user, 2026-12-21):
/// killed by players twice within <see cref="TwoKillsWithin"/>: back up in the town, another channel there, then to the
/// market NPC (selling, potions) and back to the farm; someone writing "bot" (or the like) in the chat or a whisper; one of
/// our own characters (<see cref="OwnCharacters"/>) farming close by — the bots run on separate machines, so they can't see
/// each other's place files: the one whose name comes later moves.
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>Killed by players this many times within this: back up in the town and off to another channel.</summary>
    internal static readonly TimeSpan TwoKillsWithin = TimeSpan.FromMinutes(15);
    /// <summary>One of our characters this close (world units, 50 m) farms the same place.</summary>
    internal const double OwnNear = 5000;
    /// <summary>Close by this long (not just passing) before one moves.</summary>
    internal static readonly TimeSpan OwnFor = TimeSpan.FromSeconds(15);
    /// <summary>A channel one of ours was seen on is kept off this long.</summary>
    internal static readonly TimeSpan OwnSeenFor = TimeSpan.FromMinutes(30);
    /// <summary>"bot" in the chat changes the channel at most this often.</summary>
    internal static readonly TimeSpan BotTalkCooldown = TimeSpan.FromMinutes(10);

    private readonly List<DateTime> _pvpKills = [];
    /// <summary>This death: "Şehirde yeniden başla".</summary>
    private volatile bool _townRevive;
    /// <summary>Up in the town: once on another channel, to the market NPC and back to the farm.</summary>
    private volatile bool _townErrand;
    /// <summary>The last channel change worked.</summary>
    private bool _channelMoved;
    /// <summary>The trip to the market NPC was asked for by the user (Telegram), not after a channel change.</summary>
    private volatile bool _errandAsked;
    private string? _channelWhy;
    /// <summary>The one channel to go to (0: the emptiest other one).</summary>
    private int _channelTo;

    /// <summary>In the game on another channel than before it was lost: back to that one on the next calm moment.</summary>
    public void BackToChannel(int channel) =>
        AskChannel($"🔀 Oyundan çıkmadan önceki kanala ({channel}) geri dönülüyor.", channel);
    private readonly Dictionary<(string Map, int Channel), DateTime> _ownSeen = [];
    private DateTime _ownSince = DateTime.MinValue, _botTalkAt = DateTime.MinValue;

    private volatile string? _leaveWhy;

    /// <summary>Out of the game for a while, on the next quiet moment (the user, 2026-12-23); why, in words.</summary>
    private void AskLeave(string why) => _leaveWhy ??= why;

    /// <summary>Why the farm should leave the game for a while (told once), or null.</summary>
    public string? TakeLeave() => Interlocked.Exchange(ref _leaveWhy, null);

    /// <summary>A channel change wanted on the next calm moment, with the line the log gets then.</summary>
    private void AskChannel(string why, int to = 0)
    {
        _channelTo = to;
        _channelWhy = why;
        _channelAsked = true;
    }

    private const string FarmFirst = "Bellek modunda farm çalışmıyor; önce botu başlat.";

    /// <summary>The user wants it to the market NPC now (Telegram): on the next calm moment.</summary>
    public string SellSoon()
    {
        if (!BotRunning || Profile.ScreenPlay)
            return "💰 " + FarmFirst;
        if (_selling)
            return "💰 Zaten satıcıya gidiliyor.";
        (_errandAsked, _townErrand) = (true, true);
        return "💰 Dövüş bitince satıcıya gidilecek: satılacaklar satılacak, iksirler tamamlanacak, sonra farma dönülecek.";
    }

    /// <summary>The user wants another channel (Telegram): on the next calm moment.</summary>
    public string ChannelSoon()
    {
        if (!BotRunning || Profile.ScreenPlay)
            return "🔀 " + FarmFirst;
        if (_channelSince != null || _channelAsked)
            return "🔀 Kanal zaten değiştiriliyor.";
        AskChannel("🔀 Telegram'dan istendi; kanal değiştiriliyor.");
        return $"🔀 Dövüş bitince başka kanala geçilecek (şu an kanal {(_myChannel > 0 ? _myChannel : "bilinmiyor")}).";
    }

    /// <summary>A player kill now: true when it is the second within <see cref="TwoKillsWithin"/> (the kills then forgotten).</summary>
    internal static bool SecondKill(List<DateTime> kills, DateTime now)
    {
        kills.Add(now);
        kills.RemoveAll(t => now - t > TwoKillsWithin);
        if (kills.Count < 2)
            return false;
        kills.Clear();
        return true;
    }

    /// <summary>Of two of ours in one place the one whose name comes later moves (both see each other: only one goes).</summary>
    internal static bool ShouldYield(string me, string mate) =>
        me.Length > 0 && string.Compare(me.Trim(), mate.Trim(), StringComparison.OrdinalIgnoreCase) > 0;

    /// <summary>One of our own characters farming close by, or null.</summary>
    private static OtherPlayer? OwnNearby(WorldSnapshot world, string me) =>
        (world.Players ?? []).Where(p => p.Name.Length > 0 && !string.Equals(p.Name, me, StringComparison.OrdinalIgnoreCase)
                && OwnCharacters.Has(p.Name) && p.Position.DistanceXY(world.Player) <= OwnNear)
            .OrderBy(p => p.Position.DistanceXY(world.Player)).FirstOrDefault();

    /// <summary>Inside <see cref="CrowdTick"/>: one of ours by us (moved off it), the town errand after a channel change.</summary>
    private IReadOnlyList<BotAction>? OwnAndErrandTick(GameState state, BotProfile p, WorldSnapshot world, DateTime now)
    {
        bool calm = !state.Dead && state.Attackers.Count == 0 && !_selling && !_cleaner.Active;
        // Not before the channel change (asked on reviving) is done.
        if (_townErrand && calm && !_channelAsked && _channelSince == null)
        {
            if (!TakeTurn())
                return null;
            bool asked = _errandAsked;
            _townErrand = _errandAsked = false;
            if (TryStartSellTrip(p, townVisit: true) is { } trip)
            {
                _log(asked ? "💰 İstendiği için satıcıya gidiliyor; sonra farm alanına dönülecek." : (_channelMoved ? "🏙 Kanal değişti" : "🏙 Kanal değişmedi, aynı kanalda kalındı") + "; satıcıya gidilip satılacaklar satılacak, iksirler alınacak, sonra farm alanına dönülecek.");
                return trip;
            }
            LetGoTurn();
            _log("🏙 Satılacak eşya ya da alınacak iksir yok; farm alanına dönülüyor.");
            if (asked)
                Notify("💰 Satıcıya gidilmedi: satılacak eşya ve alınacak iksir yok ya da yakında bilinen satıcı yok.");
        }
        string me = CharacterName;
        if (OwnNearby(world, me) is not { } mate || _myChannel == 0)
        {
            _ownSince = DateTime.MinValue;
            return null;
        }
        _ownSeen[(world.MapName, _myChannel)] = now;
        if (!ShouldYield(me, mate.Name))
            return null;
        if (_ownSince == DateTime.MinValue)
            _ownSince = now;
        if (now - _ownSince < OwnFor || now - _lastChannelChange < CrowdCooldown || !calm || _brain.Traveling || _channelSince != null)
            return null;
        _ownSince = DateTime.MinValue;
        _channelAvoid.Clear();
        _log($"👥 Kendi karakterimiz {mate.Name} yanımızda ({mate.Position.DistanceXY(world.Player) / 100:0} m, kanal {_myChannel}); bu bot başka kanala geçiyor.");
        return StartChannelChange(state, p, now);
    }

    /// <summary>Channels to keep off on this map: where one of ours was seen lately.</summary>
    private IEnumerable<int> OwnChannels(string map, DateTime now)
    {
        foreach (var key in _ownSeen.Where(s => now - s.Value > OwnSeenFor).Select(s => s.Key).ToList())
            _ownSeen.Remove(key);
        return _ownSeen.Keys.Where(k => k.Map == map).Select(k => k.Channel);
    }
}
