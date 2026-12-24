using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// The mobs another player is fighting are left to that player (the user, 2026-12-24: fewer reasons to complain about us):
/// the ones after them, the rest of those groups, and the sleeping ones right beside someone fighting. A mob after us is
/// always fought. Left for a few seconds longer than seen, so going for a mob and letting go of it don't alternate.
/// </summary>
internal sealed class OthersMobs
{
    /// <summary>A sleeping mob this close to a fighting player (world units, 3.5 m), and closer to them than to us, is theirs.</summary>
    internal const double Beside = 350;
    /// <summary>A player counts as fighting this long after a mob was last after them.</summary>
    internal static readonly TimeSpan Fighting = TimeSpan.FromSeconds(8);
    internal static readonly TimeSpan Keep = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, TimeSpan> _fighting = [];
    private readonly Dictionary<int, TimeSpan> _left = [];

    /// <param name="own">One of the user's own characters: they share.</param>
    /// <returns>The numbers of the mobs to leave.</returns>
    public IReadOnlySet<int> Look(WorldSnapshot world, TimeSpan now, Func<string, bool> own)
    {
        foreach (var mob in world.Mobs)
            if (mob.AfterPlayer.Length > 0 && !own(mob.AfterPlayer))
            {
                _fighting[mob.AfterPlayer] = now;
                _left[mob.Id] = now;
            }
        foreach (var (name, when) in _fighting.ToList())
            if (now - when > Fighting)
                _fighting.Remove(name);
        // The rest of a group that is after someone comes along in a moment.
        if (_left.Count > 0)
        {
            var groups = BotEngine.SpawnGroups(world.Mobs);
            var theirs = world.Mobs.Where(m => m.AfterPlayer.Length > 0 && _left.ContainsKey(m.Id) && groups.ContainsKey(m.Id)).Select(m => groups[m.Id]).ToHashSet();
            foreach (var mob in world.Mobs)
                if (groups.TryGetValue(mob.Id, out int group) && theirs.Contains(group))
                    _left[mob.Id] = now;
        }
        foreach (var player in (world.Players ?? []).Where(p => _fighting.ContainsKey(p.Name)))
            foreach (var mob in world.Mobs)
                if (!mob.IsMetin && mob.Position.DistanceXY(player.Position) is var away && away <= Beside && away < mob.Position.DistanceXY(world.Player))
                    _left[mob.Id] = now;
        foreach (var (id, when) in _left.ToList())
            if (now - when > Keep)
                _left.Remove(id);
        return _left.Count == 0 ? System.Collections.Frozen.FrozenSet<int>.Empty : _left.Keys.ToHashSet();
    }
}
