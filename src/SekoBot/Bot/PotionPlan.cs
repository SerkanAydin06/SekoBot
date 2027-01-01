namespace SekoBot.Bot;

/// <summary>
/// How the yang is shared between the HP and MP potions, and whether a walk to the shop is worth it (the user, 2027-01-01:
/// "1000 can alıp 5 mana da kalmaması lazım … dengeli alım yapması lazım", "parası yetiyor ise gitmesi lazım").
/// Both are filled to the same level, a kind drunk slower to a lower one, so they run out at about the same time. Pure logic.
/// </summary>
internal static class PotionPlan
{
    /// <param name="Price">Yang for one.</param>
    /// <param name="Used">Drunk in this run (to weigh the kinds).</param>
    internal readonly record struct Kind(string Name, int Have, int Want, long Price, int Used);

    /// <summary>A kind drunk slowly still gets this share of the other's count.</summary>
    internal const double LeastShare = 0.25;
    /// <summary>With fewer drunk than this the pace isn't known: the same count of each.</summary>
    internal const int KnownFrom = 30;
    /// <summary>A walk is worth this many potions; nearly out of HP potions fewer will do.</summary>
    internal const int WorthHp = 70, WorthMp = 60, WorthLastHp = 40, LastHp = 20;
    /// <summary>None left at all, which is deadly: even this many are worth the walk.</summary>
    internal const int WorthNoHp = 20, NoHp = 5;

    /// <summary>HP potions come first up to this many: without them the bot can't farm at all, without mana it can.
    /// Not more: with 200 a level 12 came home with 200 HP and 19 mana potions, and the mana was gone in 15 minutes.</summary>
    internal const int HpFirst = 100;

    /// <summary>How many of each to have after buying with <paramref name="yang"/> (never less than there are).</summary>
    public static int[] Targets(IReadOnlyList<Kind> kinds, long yang)
    {
        kinds = [.. kinds.Select(k =>
        {
            if (k.Name != "HP" || k.Have >= Math.Min(HpFirst, k.Want))
                return k;
            int first = (int)Math.Clamp(yang / Math.Max(1, k.Price), 0, Math.Min(HpFirst, k.Want) - k.Have);
            yang -= first * Math.Max(1, k.Price);
            return k with { Have = k.Have + first };
        })];
        int most = kinds.Count == 0 ? 0 : kinds.Max(k => k.Used);
        bool known = kinds.Sum(k => k.Used) >= KnownFrom;
        int At(Kind k, int level)
        {
            double share = known ? Math.Clamp((double)k.Used / most, LeastShare, 1) : 1;
            return Math.Max(k.Have, (int)Math.Min(k.Want, level * share));
        }
        long Cost(int level) => kinds.Sum(k => (At(k, level) - k.Have) * Math.Max(1, k.Price));
        int low = 0, high = kinds.Count == 0 ? 0 : (int)Math.Ceiling(kinds.Max(k => k.Want) / LeastShare);
        while (low < high)
        {
            int middle = low + (high - low + 1) / 2;
            if (Cost(middle) <= yang)
                low = middle;
            else
                high = middle - 1;
        }
        return [.. kinds.Select(k => At(k, low))];
    }

    /// <summary>Whether the yang buys enough of a kind that runs low (<paramref name="below"/>) to walk to the shop for it.</summary>
    public static bool WorthTrip(IReadOnlyList<Kind> kinds, long yang, int below)
    {
        var targets = Targets(kinds, yang);
        for (int i = 0; i < kinds.Count; i++)
        {
            var k = kinds[i];
            int enough = k.Name != "HP" ? WorthMp : k.Have <= NoHp ? WorthNoHp : k.Have <= LastHp ? WorthLastHp : WorthHp;
            // A small target ("Şu sayıya tamamla"): most of what is missing is enough.
            if (k.Have < below && targets[i] - k.Have >= Math.Max(1, Math.Min(enough, (k.Want - k.Have) * 8 / 10)))
                return true;
        }
        return false;
    }
}
