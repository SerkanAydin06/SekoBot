using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// How each mob on us came to be: of a group gone for, or another one, how far off it was and what the bot was doing. The
/// number to gather mostly holds (7–15 % of the fights begin with more), yet 2 to 6 more join before HP is low (2027-01-02,
/// three characters, 88 dangers), and nothing told from where. Only written, with a danger.
/// </summary>
internal sealed class Joiners
{
    private sealed record Joined(TimeSpan At, bool Gathered, double Distance, bool Beside, string Doing);
    private readonly Dictionary<int, Joined> _on = [];

    /// <param name="gathered">Whether a group was gone for (being hit, or hit a moment ago).</param>
    /// <param name="doing">What the bot was doing as they came.</param>
    public void Tick(TimeSpan now, IReadOnlyList<TargetInfo> targets, Func<int, bool> gathered, string doing)
    {
        List<TargetInfo>? fresh = null;
        int attacking = 0;
        foreach (var t in targets)
        {
            if (!t.AttacksMe)
                continue;
            attacking++;
            if (!_on.ContainsKey(t.Id))
                (fresh ??= []).Add(t);
        }
        if (attacking < _on.Count + (fresh?.Count ?? 0))
        {
            var still = targets.Where(t => t.AttacksMe).Select(t => t.Id).ToHashSet();
            foreach (int id in _on.Keys.Where(id => !still.Contains(id)).ToList())
                _on.Remove(id);
        }
        if (fresh == null)
            return;
        // Right beside one already on us as it woke: the swings reached it.
        var before = targets.Where(t => _on.ContainsKey(t.Id)).ToList();
        foreach (var t in fresh)
            _on[t.Id] = new Joined(now, t.Group != 0 && gathered(t.Group), t.Distance,
                t.Position is { } at && before.Any(b => b.Position is { } there && there.DistanceXY(at) <= Brain.WokenWith), doing);
    }

    /// <summary>For the log; null: nobody on us.</summary>
    public string? Told(TimeSpan now)
    {
        if (_on.Count == 0)
            return null;
        string One(Joined j) => FormattableString.Invariant($"{(now - j.At).TotalSeconds:0} sn önce {j.Distance / 100:0} m'den")
            + (j.Gathered ? "" : (j.Beside ? ", dövüşülenin yanından" : "") + $", o sırada: {j.Doing}");
        string List(IEnumerable<Joined> some) => string.Join(" | ", some.OrderByDescending(j => now - j.At).Select(One));
        var own = _on.Values.Where(j => j.Gathered).ToList();
        var others = _on.Values.Where(j => !j.Gathered).ToList();
        return $"🔬 Moblar nereden geldi: toplanan gruptan {own.Count}{(own.Count > 0 ? $" ({List(own)})" : "")}; "
            + $"başka {others.Count}{(others.Count > 0 ? $" ({List(others)})" : "")}.";
    }
}
