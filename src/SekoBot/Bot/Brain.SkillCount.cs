using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>How many skill presses did something: told every half hour, so that presses for nothing are seen (before, only the
/// first one of each skill was written, and how often it happens wasn't known).</summary>
internal sealed partial class Brain
{
    internal const int SkillTellMs = 1_800_000;
    private sealed class SkillCount { public string Name = ""; public int Pressed, Took, Early, Missed; }
    private readonly SortedDictionary<Keys, SkillCount> _skillCounts = [];
    private TimeSpan _skillCountSince = Never;

    private SkillCount CountOf(Keys key, string name)
    {
        if (!_skillCounts.TryGetValue(key, out var c))
            _skillCounts[key] = c = new SkillCount();
        if (name.Length > 0)
            c.Name = name;
        return c;
    }

    private void TellSkillCounts(TimeSpan now, List<BotAction> actions)
    {
        if (_skillCountSince == Never)
            _skillCountSince = now;
        if (now - _skillCountSince < Ms(SkillTellMs))
            return;
        _skillCountSince = now;
        if (_skillCounts.Values.Any(c => c.Pressed > 0))
            actions.Add(new NoteAction("🎯 Beceriler (yarım saatte): " + string.Join(" · ", _skillCounts.Where(c => c.Value.Pressed > 0).Select(c =>
                $"{KeyName(c.Key)} {c.Value.Name} {c.Value.Pressed} basış, {c.Value.Took} tuttu" + (c.Value.Early > 0 ? $", {c.Value.Early} erken" : "") +
                (c.Value.Missed > 0 ? $", {c.Value.Missed} boşa" : ""))) + "."));
        _skillCounts.Clear();
    }

    /// <summary>For the log: what was going on when a press did nothing.</summary>
    private string AtTheMiss(GameState state, TimeSpan pressed, TimeSpan before)
    {
        var near = state.Targets.Select(t => (double?)t.Distance).Min();
        return " [" + string.Join(", ", new[]
        {
            before != Never ? $"önceki beceriden {(pressed - before).TotalSeconds:0.0} sn sonra" : "",
            near is double d ? $"en yakın mob {d / 100:0.0} m" : "mob yok",
            state.MpPoints is int mp ? $"MP {mp}" : "", state.Walking == true ? "yürürken" : "",
        }.Where(t => t.Length > 0)) + "]";
    }
}
