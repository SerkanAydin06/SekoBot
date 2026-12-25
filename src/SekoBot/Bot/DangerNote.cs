using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// What stood round us when HP fell (2026-12-25 06:07: a bot in danger once in a whole night, then seven times in eight minutes,
/// drinking nine times as much; nothing in the log told why): the mobs on us with their strongest hits, and what is on (buffs).
/// Only written.
/// </summary>
internal static class DangerNote
{
    public static string Of(WorldSnapshot world, double? hp, int potions, TimeSpan over)
    {
        string on = Attackers(world);
        string effects = world.Effects is not { } all ? "okunamadı" : all.Count == 0 ? "yok"
            : string.Join(", ", all.Select(e => Short(e.Text) + (e.Left is { } left ? $" {Math.Max(0, left.TotalSeconds):0} sn" : "")));
        return $"🔬 Tehlike anı: can %{hp * 100:0} / {world.Stats?.MaxHp}; saldıranlar: {(on.Length > 0 ? on : "yok")}; "
            + $"üstümüzdeki etkiler: {effects}; son {Math.Max(0, over.TotalMinutes):0.0} dk'da {Math.Max(0, potions)} kırmızı iksir; yakında {world.OtherPlayers} oyuncu.";
    }

    /// <summary>The mobs on us, the hardest hitting first; empty without any.</summary>
    /// <param name="kinds">At most this many kinds, by name only (0: all, with their level and hits).</param>
    public static string Attackers(WorldSnapshot world, int kinds = 0)
    {
        var on = world.Mobs.Where(m => m.AttacksMe).GroupBy(m => (m.Name, m.Level)).OrderByDescending(g => g.Max(m => m.DamageMax)).ToList();
        int named = kinds > 0 ? Math.Min(kinds, on.Count) : on.Count;
        int more = on.Skip(named).Sum(g => g.Count());
        return string.Join(", ", on.Take(named).Select(g => $"{(g.Count() > 1 ? g.Count() + "× " : "")}{g.Key.Name}{(kinds > 0 ? "" : $" (Sv {g.Key.Level}, en çok {g.Max(m => m.DamageMax)} vurur)")}"))
            + (more > 0 ? $" ve {more} mob daha" : "");
    }

    private static string Short(string text)
    {
        string line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > 40 ? line[..40].TrimEnd() + "…" : line;
    }
}
