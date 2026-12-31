using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>The game's list of the whole map, measured only (<see cref="MapCensus"/>), and its "botter" window told.</summary>
internal sealed partial class BotEngine
{
    private readonly MapCensus _census = new();
    private long _botCheckTold;

    private void CensusTick(WorldSnapshot world, TimeSpan now)
    {
        if (world.MapName.Length == 0 || !_census.Due(world.MapName, now))
            return;
        List<MapMob>? mobs, metins;
        lock (_worldGate)
            (mobs, metins) = (_world?.ReadMapMobs(), _world?.ReadMapMetins());
        if (mobs == null)
            return;
        var kinds = MobKinds();
        foreach (string line in _census.Look(world.MapName, world.Player, mobs, metins ?? [], vnum => kinds.GetValueOrDefault(vnum)?.Name ?? "", now))
            _log(line);
    }

    private Dictionary<int, MobInfo> _mobKinds = [];
    private IReadOnlyList<MobInfo>? _mobKindsFrom;

    /// <summary>Every kind of the game, and this map's as the map lists them.</summary>
    private Dictionary<int, MobInfo> MobKinds()
    {
        var here = MapMobs;
        lock (_worldGate)
        {
            if (_mobKinds.Count > 0 && ReferenceEquals(here, _mobKindsFrom))
                return _mobKinds;
            var kinds = _world?.ReadMobKinds() ?? [];
            foreach (var kind in here)
                kinds[kind.Vnum] = kind;
            _mobKindsFrom = here;
            return _mobKinds = kinds;
        }
    }

    /// <summary>The mobs and Metin stones of the whole map, as the farm-spot finder takes them; empty when the list can't be read.</summary>
    private List<WorldMob> WholeMap(WorldSnapshot world)
    {
        List<MapMob> all;
        lock (_worldGate)
            all = [.. _world?.ReadMapMobs() ?? [], .. _world?.ReadMapMetins() ?? []];
        return MapCensus.Fightable(all, MobKinds(), world.Stats?.MaxHp ?? 0);
    }

    /// <summary>
    /// The game's "botter" window came up: whatever the bot was doing stops and the user is told, once per window. It is
    /// never answered or closed by the bot.
    /// </summary>
    private void BotCheckTick(WorldSnapshot world)
    {
        if (world.BotCheck == _botCheckTold)
            return;
        _botCheckTold = world.BotCheck;
        if (world.BotCheck == 0)
            return;
        string text = "⚠ Oyunda \"botter\" adlı bir pencere açıldı (bot kontrolü olabilir). PARDUS ona dokunmuyor; oyuna kendin bak.";
        _log(text);
        Notify(text);
        Alert();
        if (ScanningMarket)
            StopMarketScan();
        if (Fishing)
            StopFishing();
        if (BotRunning)
            StopFor("oyunda \"botter\" penceresi açıldı");
    }
}
