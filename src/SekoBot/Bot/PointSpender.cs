using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>Which stat / skill the next point goes to: the first choice until it is full, then the second, then the third.</summary>
internal static class PointPlan
{
    /// <summary>A stat takes points up to this; a skill at this level (or more) without a "+" takes no more points (books from there on).</summary>
    internal const int StatFull = 90, SkillFull = 17, SkillMaster = 20;
    /// <summary>"Otomatik": the stat with this many points and this many times the next one's is what the player puts them into.</summary>
    internal const int ClearPoints = 10;
    internal const double ClearTimes = 1.5;

    internal static string Name(StatKind kind) => kind switch
    {
        StatKind.Attack => "Saldırı (STR)", StatKind.Hp => "Can (VIT)", StatKind.Mana => "Mana (INT)", StatKind.Defence => "Savunma (DEX)", _ => "Yok",
    };

    /// <summary>What the player has put the points into so far; None when it isn't clear (points can't be taken back: not guessed).</summary>
    internal static StatKind Usual(IReadOnlyDictionary<StatKind, int> stats)
    {
        var most = stats.OrderByDescending(s => s.Value).ToList();
        return most.Count >= 2 && most[0].Value >= ClearPoints && most[0].Value >= most[1].Value * ClearTimes ? most[0].Key : StatKind.None;
    }

    /// <summary>The stat the next point goes to; None: nothing chosen, or all of it full.</summary>
    internal static StatKind NextStat(BotProfile p, IReadOnlyDictionary<StatKind, int> stats)
    {
        var first = (StatKind)p.StatFirst;
        StatKind[] order = [first == StatKind.None ? Usual(stats) : first, (StatKind)p.StatSecond, (StatKind)p.StatThird];
        // The first choice not clear: nothing is given, the second would get what belongs to the first.
        if (order[0] == StatKind.None)
            return StatKind.None;
        return order.FirstOrDefault(k => stats.TryGetValue(k, out int points) && points < StatFull);
    }

    private static readonly System.Globalization.CultureInfo Turkish = new("tr-TR");

    internal static bool SameSkill(string a, string b) => a.Trim().ToLower(Turkish) == b.Trim().ToLower(Turkish);

    /// <summary>The skill the next point goes to; null: none chosen that this character has, or all of them full.</summary>
    /// <param name="windowOpen">The skill window is open: a skill from level 17 on without its "+" is full.</param>
    internal static SkillPointView? NextSkill(BotProfile p, IReadOnlyList<SkillPointView> skills, bool windowOpen)
    {
        foreach (string wanted in new[] { p.SkillFirst, p.SkillSecond, p.SkillThird })
        {
            if (wanted.Length == 0 || skills.FirstOrDefault(s => SameSkill(s.Name, wanted)) is not { } skill)
                continue;
            if (skill.Level >= SkillMaster || windowOpen && skill.Level >= SkillFull && skill.Plus == null)
                continue;
            return skill;
        }
        return null;
    }
}

/// <summary>
/// Spends the stat and skill points as the settings say (the user, 2027-01-01: "ilk seçtiğimi fullesin, sonra ikincisini"):
/// the character window opened, the "+" clicked a point at a time, the skill window opened from there for the skills, both
/// closed. Points can't be taken back, so every click is checked in the game's memory: the right one must have risen before
/// the next click; anything else rising ends it for good (<see cref="Wrong"/>). Only works out what to press; the engine sends it.
/// </summary>
internal sealed class PointSpender
{
    private enum Step { Open, Stats, OpenSkills, Skills, Close }

    /// <summary>Waited after a key or button (a window opening), between looks after a click, at most for a click to count, at most for all.</summary>
    internal static readonly TimeSpan AfterKey = TimeSpan.FromMilliseconds(800), AfterClick = TimeSpan.FromMilliseconds(450),
        ClickCounts = TimeSpan.FromSeconds(3), Longest = TimeSpan.FromSeconds(45);

    private Step _step;
    private TimeSpan _started, _waitUntil, _clickedAt;
    private int _opens, _skillOpens, _misses, _closes, _unread;
    private PointsView? _before;
    private ClickAction? _click;
    private int _refused;
    private StatKind _stat;
    private int _skill;
    private readonly SortedDictionary<string, int> _given = [];

    public bool Active { get; private set; }
    /// <summary>Why it ended with points left that had a place to go (null: all went well).</summary>
    public string? Problem { get; private set; }
    /// <summary>A point went elsewhere than it should: not tried again.</summary>
    public bool Wrong { get; private set; }
    /// <summary>Ended because the clicks couldn't be made at all (the user's own window in front): no failure of the spending.</summary>
    public bool Blocked { get; private set; }
    /// <summary>What was given, in words ("Saldırı (STR) +6, Güçlü beden +2"); empty: nothing.</summary>
    public string Given => string.Join(", ", _given.Select(g => $"{g.Key} +{g.Value}"));

    public void Start(TimeSpan now)
    {
        Active = true;
        _step = Step.Open;
        _started = _waitUntil = now;
        _opens = _skillOpens = _misses = _closes = _unread = _refused = 0;
        _before = null;
        Blocked = false;
        _given.Clear();
        Problem = null;
        Wrong = false;
    }

    /// <summary>Forgotten (the bot started again).</summary>
    public void Reset()
    {
        Active = false;
        Wrong = false;
    }

    /// <summary>Stopped (attacked): the windows closed next.</summary>
    public void Abort(string why)
    {
        if (Active && _step != Step.Close)
            Finish(why);
    }

    private void Finish(string? problem)
    {
        Problem ??= problem;
        _before = null;
        _step = Step.Close;
    }

    public IReadOnlyList<BotAction> Tick(TimeSpan now, PointsView? view, BotProfile p, Func<PointsView?>? readNow = null)
    {
        if (!Active || now < _waitUntil)
            return [];
        if (view == null)
        {
            // Never clicked blind; the windows left open are closed by the brain.
            if (++_unread > 40)
            {
                Problem ??= "pencereler okunamadı";
                Active = false;
            }
            return [];
        }
        _unread = 0;
        if (_before != null && !Counted(now, view))
            return [];
        if (_step != Step.Close && now - _started > Longest)
            Finish("45 saniyede bitmedi");
        Func<bool>? When(Func<PointsView, bool> check) => readNow == null ? null : () => readNow() is { } live && check(live);

        if (_step is Step.Open or Step.Stats)
        {
            if (!view.CharacterOpen)
            {
                if (_opens++ >= 3)
                    Finish("karakter penceresi açılamadı");
                else
                {
                    _waitUntil = now + AfterKey;
                    return [new KeyTapAction(p.Keys.Character) { StillWanted = When(v => !v.CharacterOpen) }];
                }
            }
            else if (_step == Step.Open)
            {
                // Open now: looked at once more when it is drawn.
                _step = Step.Stats;
                _waitUntil = now + AfterClick;
                return [];
            }
            else if (p.SpendStats && view.StatPoints > 0 && PointPlan.NextStat(p, view.Stats) is var stat and not StatKind.None)
            {
                if (view.StatPlus?.TryGetValue(stat, out var plus) == true)
                    return Click(now, view, plus, stat, 0, When(v => v.CharacterOpen && v.StatPoints == view.StatPoints && v.StatPlus?.GetValueOrDefault(stat) == plus));
                // The skills don't wait for it.
                Problem ??= $"{PointPlan.Name(stat)} artısının yeri bulunamadı [{view.Note}]";
                _step = Step.OpenSkills;
            }
            else
                _step = Step.OpenSkills;
        }
        if (_step is Step.OpenSkills or Step.Skills)
        {
            if (!p.SpendSkills || view.SkillPoints <= 0 || PointPlan.NextSkill(p, view.Skills, view.SkillsOpen) is not { } skill)
                Finish(null);
            else if (!view.SkillsOpen)
            {
                if (_skillOpens++ >= 3 || view.OpenSkills is not { } open)
                    Finish("beceri penceresi açılamadı");
                else
                {
                    _waitUntil = now + AfterKey;
                    return [new ClickAction(BagCleaner.ClickPoint(open), Slow: true, StillWanted: When(v => !v.SkillsOpen && v.OpenSkills == open))];
                }
            }
            else if (_step == Step.OpenSkills)
            {
                _step = Step.Skills;
                _waitUntil = now + AfterClick;
                return [];
            }
            else if (skill.Plus is { } plus)
                return Click(now, view, plus, StatKind.None, skill.Id, When(v => v.SkillsOpen && v.SkillPoints == view.SkillPoints
                    && v.Skills.FirstOrDefault(s => s.Id == skill.Id)?.Plus == plus));
            else
                Finish($"{skill.Name} (Sv {skill.Level}) artısı görünmüyor [{string.Join(" · ", view.Skills.Select(s => $"{s.Id} {s.Name} {s.Level} {(s.Plus is { } r ? $"{r.X},{r.Y},{r.Width}x{r.Height}" : "-")}"))}]");
        }
        if (view is { CharacterOpen: false, SkillsOpen: false } || _closes >= 5)
        {
            Active = false;
            return [];
        }
        _closes++;
        _waitUntil = now + AfterKey;
        return [new KeyTapAction(p.Keys.CloseWindow) { StillWanted = When(v => v.CharacterOpen || v.SkillsOpen) }];
    }

    private IReadOnlyList<BotAction> Click(TimeSpan now, PointsView view, Rectangle plus, StatKind stat, int skill, Func<bool>? wanted)
    {
        _before = view;
        (_stat, _skill) = (stat, skill);
        _clickedAt = now;
        _waitUntil = now + AfterClick;
        _click = new ClickAction(BagCleaner.ClickPoint(plus), Slow: true, StillWanted: wanted) { Completion = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        return [_click];
    }

    /// <summary>Whether the last click is settled: its point counted where it should, or given up on. False: still waited for.</summary>
    private bool Counted(TimeSpan now, PointsView view)
    {
        var before = _before!;
        // A skill missing from one of the two reads says nothing.
        int Rose(int id) => view.Skills.FirstOrDefault(s => s.Id == id) is { } after && before.Skills.FirstOrDefault(s => s.Id == id) is { } then ? after.Level - then.Level : 0;
        // A level gained meanwhile brings points, never stats: what rose tells where the point went.
        var otherStat = view.Stats.FirstOrDefault(s => s.Key != _stat && s.Value > before.Stats.GetValueOrDefault(s.Key));
        var otherSkill = view.Skills.FirstOrDefault(s => s.Id != _skill && Rose(s.Id) > 0);
        int mine = _stat != StatKind.None ? view.Stats[_stat] - before.Stats[_stat] : Rose(_skill);
        string name = _stat != StatKind.None ? PointPlan.Name(_stat) : view.Skills.FirstOrDefault(s => s.Id == _skill)?.Name ?? "";
        if (otherStat.Value > 0 || otherSkill != null)
        {
            Wrong = true;
            Finish($"{name} seçiliyken puan {(otherSkill?.Name ?? PointPlan.Name(otherStat.Key))} tarafına gitti");
            return true;
        }
        if (mine > 0)
        {
            _given[name] = _given.GetValueOrDefault(name) + mine;
            _misses = _refused = 0;
            _before = null;
            return true;
        }
        // Never clicked: nothing to wait for, and not the button's fault (2027-01-02 01:11: the game couldn't be brought to
        // the front twice, told as "clicked but not given"; after three such times no point was given until a new start).
        if (_click?.Completion is { } done && done.Ended() && !done.Sent())
        {
            _before = null;
            if (++_refused >= 2)
            {
                Blocked = true;
                Finish("oyun penceresi öne getirilemediği için tıklanamadı");
            }
            return true;
        }
        if (now - _clickedAt < ClickCounts)
        {
            _waitUntil = now + TimeSpan.FromMilliseconds(200);
            return false;
        }
        _before = null;
        if (++_misses >= 2)
            Finish($"{name} artısına tıklandı ama puan verilmedi");
        return true;
    }
}
