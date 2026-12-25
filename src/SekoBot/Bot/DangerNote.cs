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
        var on = world.Mobs.Where(m => m.AttacksMe).GroupBy(m => (m.Name, m.Level)).OrderByDescending(g => g.Max(m => m.DamageMax))
            .Select(g => $"{(g.Count() > 1 ? g.Count() + "× " : "")}{g.Key.Name} (Sv {g.Key.Level}, en çok {g.Max(m => m.DamageMax)} vurur)");
        string effects = world.Effects is not { } all ? "okunamadı" : all.Count == 0 ? "yok"
            : string.Join(", ", all.Select(e => Short(e.Text) + (e.Left is { } left ? $" {Math.Max(0, left.TotalSeconds):0} sn" : "")));
        return $"🔬 Tehlike anı: can %{hp * 100:0} / {world.Stats?.MaxHp}; saldıranlar: {(on.Any() ? string.Join(", ", on) : "yok")}; "
            + $"üstümüzdeki etkiler: {effects}; son {Math.Max(0, over.TotalMinutes):0.0} dk'da {Math.Max(0, potions)} kırmızı iksir; yakında {world.OtherPlayers} oyuncu.";
    }

    private static string Short(string text)
    {
        string line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > 40 ? line[..40].TrimEnd() + "…" : line;
    }
}
