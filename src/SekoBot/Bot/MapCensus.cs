using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// How far the game's list of the whole map can be trusted, measured before the bot decides anything by it: how near the
/// listed places are to where the drawn mobs really stand, and whether the far ones move, go and come (a list kept up
/// to date) or stay as they were put. Nothing but the log line comes of it. Pure logic.
/// </summary>
internal sealed class MapCensus
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1), TellEvery = TimeSpan.FromMinutes(15);
    /// <summary>A mob counts as moved from this far (world units, 1 m).</summary>
    internal const double Moved = 100;

    private string _map = "";
    private Dictionary<int, MapMob>? _last;
    private TimeSpan? _lookedAt, _toldAt;
    private readonly HashSet<int> _metins = [];
    private readonly List<double> _near = [];
    private long _far, _farMoved;
    private int _gone, _came, _looks;

    /// <summary>Time for another look (reading the list isn't free).</summary>
    public bool Due(string map, TimeSpan now) => map != _map || _lookedAt is not { } at || now - at >= Every;

    /// <summary>One look at the list; the lines for the log.</summary>
    /// <param name="name">A kind's name ("" not known).</param>
    public List<string> Look(string map, Vec3 player, IReadOnlyList<MapMob> mobs, IReadOnlyList<MapMob> metins, Func<int, string> name, TimeSpan now)
    {
        var lines = new List<string>();
        if (map != _map)
        {
            _map = map;
            _last = null;
            _toldAt = null;
            _metins.Clear();
            Forget();
        }
        _lookedAt = now;

        foreach (var m in metins.Where(m => _metins.Add(m.Id)).Take(5))
            lines.Add($"🪨 Haritada metin: {(name(m.Vnum) is { Length: > 0 } called ? called : $"#{m.Vnum}")}, {new Vec3(m.X, m.Y, 0).DistanceXY(player) / 100:0} m uzakta.");
        _metins.IntersectWith(metins.Select(m => m.Id)); // the same number may come back for another stone

        var here = new Dictionary<int, MapMob>();
        foreach (var m in mobs)
            here[m.Id] = m;
        foreach (var m in here.Values)
            if (m.Body is { } body)
                _near.Add(new Vec3(m.X, m.Y, 0).DistanceXY(body));
        if (_last is { } last)
        {
            _looks++;
            foreach (var (id, was) in last)
                if (!here.TryGetValue(id, out var m))
                    _gone++;
                else if (was.Body == null && m.Body == null)
                {
                    _far++;
                    if (new Vec3(m.X, m.Y, 0).DistanceXY(new Vec3(was.X, was.Y, 0)) >= Moved)
                        _farMoved++;
                }
            _came += here.Keys.Count(id => !last.ContainsKey(id));
        }
        _last = here;

        if (_looks > 0 && (_toldAt is not { } told || now - told >= TellEvery))
        {
            _toldAt = now;
            _near.Sort();
            int known = here.Values.Count(m => name(m.Vnum).Length > 0);
            lines.Add($"🧭 Harita listesi (yalnız ölçüm): {here.Count} mob ({known} tanesinin türü biliniyor), {metins.Count} metin. " +
                      (_near.Count > 0 ? $"Yakındakilerin yeri ortanca {_near[_near.Count / 2] / 100:0.0} m şaşıyor. " : "Yakında çizilen yok. ") +
                      $"Uzaktakilerin %{(_far > 0 ? 100.0 * _farMoved / _far : 0):0}'i dakikada yer değiştirdi; dakikada {(double)_gone / _looks:0} silindi, {(double)_came / _looks:0} eklendi.");
            Forget();
        }
        return lines;
    }

    /// <summary>The listed ones that can be fought, with what the game's table says of their kind. Townsfolk are in the list too:
    /// mobs are numbered under 8000, Metin stones 8000–8999.</summary>
    /// <param name="myHp">The character's full HP (0: not known).</param>
    public static List<WorldMob> Fightable(IEnumerable<MapMob> all, IReadOnlyDictionary<int, MobInfo> kinds, int myHp)
    {
        var mobs = new List<WorldMob>();
        foreach (var m in all)
            if (m.Vnum is > 0 and < 9000 && kinds.TryGetValue(m.Vnum, out var kind) && kind.Traits is { MaxHp: > 0 } t)
                mobs.Add(new WorldMob(m.Id, m.Vnum, kind.Name, kind.Level, t.MaxHp, t.MaxHp, m.Body ?? new Vec3(m.X, m.Y, 0),
                    IsMetin: m.Vnum >= 8000, Exp: kind.Exp, DamageMax: t.DamageMax)
                {
                    Boss = GameWorldReader.IsBossRank(t.Rank),
                    HitsHard = myHp > 0 && t.DamageMax >= myHp * WorldMob.HeavyHit,
                });
        return mobs;
    }

    private void Forget()
    {
        _near.Clear();
        (_far, _farMoved, _gone, _came, _looks) = (0, 0, 0, 0, 0);
    }
}
