using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>Where on the shopkeeper to click when players stand on it: a click on one of them opens no shop (2027-01-02 14:45, the
/// first sale of 113 that failed at all eight tries, in a crowd).</summary>
internal sealed partial class BotEngine
{
    /// <summary>A player this close to the NPC (world units) may lie under the click.</summary>
    internal const double OnNpc = 90;
    /// <summary>Still on the NPC's body this far from its middle.</summary>
    internal const double NpcBody = 30;

    /// <summary>How far beside the NPC's middle to click: nothing when nobody stands on it, else the side furthest from them (the
    /// next best ones at the tries after).</summary>
    internal static (double X, double Y) FreeSideOfNpc(Vec3 npc, IEnumerable<Vec3> players, int tries)
    {
        var on = players.Where(p => p.DistanceXY(npc) <= OnNpc).ToList();
        if (on.Count == 0)
            return (0, 0);
        return Enumerable.Range(0, 8).Select(i => (X: Math.Cos(i * Math.PI / 4) * NpcBody, Y: Math.Sin(i * Math.PI / 4) * NpcBody))
            .OrderByDescending(s => on.Min(p => p.DistanceXY(new Vec3(npc.X + s.X, npc.Y + s.Y, npc.Z)))).ElementAt(tries % 3);
    }
}
