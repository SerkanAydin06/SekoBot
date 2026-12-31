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
        var kinds = MapMobs;
        var names = new Dictionary<int, string>();
        foreach (var kind in kinds)
            names[kind.Vnum] = kind.Name;
        foreach (string line in _census.Look(world.MapName, world.Player, mobs, metins ?? [], vnum => names.GetValueOrDefault(vnum, ""), now))
            _log(line);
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
