using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// Who most likely killed us when the game named nobody and nobody had us selected (2027-01-02 14:30: dead at the merchant's from
/// 100 % in one blow, 13 players around — a skill hitting an area needs no target). What each player near did is kept for a few
/// seconds; only those the game lets hit us come into question. A guess: always told as one.
/// </summary>
internal sealed class KillerGuess
{
    /// <summary>What someone did this long before the death still counts.</summary>
    internal static readonly TimeSpan Lately = TimeSpan.FromSeconds(3);

    /// <param name="Away">Metres from us.</param>
    /// <param name="Hostile">Of another kingdom, or with PvP on.</param>
    /// <param name="Attacked">Was hitting something; <paramref name="SkillOnUs"/>: used a skill on us.</param>
    internal sealed record Near(string Name, int Level, double Away, bool Hostile, bool Attacked, bool SkillOnUs)
    {
        public int Points => (SkillOnUs ? 8 : 0) + (Hostile ? 4 : 0) + (Attacked ? 3 : 0) + (Away <= 6 ? 1 : 0);
        public override string ToString() => Name + " (" + string.Join(", ", new[] { Level > 0 ? $"Sv {Level}" : "", $"{Away:0} m",
            Hostile ? "düşman ya da PvP açık" : "", SkillOnUs ? "becerisi bize dönüktü" : Attacked ? "saldırı yapıyordu" : "" }.Where(t => t.Length > 0)) + ")";
    }

    private readonly Dictionary<string, (DateTime Attacked, DateTime SkillOnUs)> _did = new(StringComparer.Ordinal);

    /// <summary>Alive: what the players around do now.</summary>
    public void Look(IEnumerable<OtherPlayer> players, DateTime now)
    {
        foreach (var p in players.Where(p => p.Attacking || p.SkillOnMe))
        {
            var was = _did.GetValueOrDefault(p.Name);
            _did[p.Name] = (p.Attacking ? now : was.Attacked, p.SkillOnMe ? now : was.SkillOnUs);
        }
        if (_did.Count > 100)
            foreach (string old in _did.Where(d => now - d.Value.Attacked > Lately && now - d.Value.SkillOnUs > Lately).Select(d => d.Key).ToList())
                _did.Remove(old);
    }

    /// <summary>The players around at the death, the likeliest first.</summary>
    public List<Near> Around(IEnumerable<OtherPlayer> players, Vec3 me, int ownEmpire, DateTime now) =>
        [.. players.Select(p =>
            {
                var did = _did.GetValueOrDefault(p.Name);
                return new Near(p.Name, p.Level, p.Position.DistanceXY(me) / 100, BotEngine.LooksHostile(p, ownEmpire), p.Attacking || now - did.Attacked <= Lately,
                    p.SkillOnMe || now - did.SkillOnUs <= Lately);
            }).OrderByDescending(n => n.Points).ThenBy(n => n.Away)];

    /// <summary>The one to name; null: nobody stands out (nobody hostile, or two alike).</summary>
    public static Near? Likeliest(IReadOnlyList<Near> around) =>
        around.Count > 0 && (around[0].SkillOnUs || around[0].Hostile) && (around.Count == 1 || around[0].Points > around[1].Points) ? around[0] : null;
}
