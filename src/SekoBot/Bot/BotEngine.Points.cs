using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>The stat and skill points spent as the settings say, at a calm moment (see <see cref="PointSpender"/>).</summary>
internal sealed partial class BotEngine
{
    private readonly PointSpender _points = new();
    private volatile PointsView? _pointsView;
    private DateTime _pointsReadAt;
    private TimeSpan _pointsLookAt, _pointsPauseUntil;
    private string _pointsTold = "";
    private int _pointsFailures;
    private volatile IReadOnlyList<string> _skillChoices = [];

    /// <summary>The names of the character's skills, learned or not (for the settings; empty until read).</summary>
    public IReadOnlyList<string> SkillChoices => _skillChoices;

    internal static readonly TimeSpan PointsLookEvery = TimeSpan.FromSeconds(10), PointsPause = TimeSpan.FromMinutes(10), PointsPauseAfterHit = TimeSpan.FromSeconds(30),
        PointsPauseBlocked = TimeSpan.FromMinutes(3);
    /// <summary>After this many failures in a row it isn't tried again until the bot is started anew.</summary>
    internal const int PointsMostFailures = 3;

    /// <summary>On the perception thread: read at each look while points are spent, else now and then.</summary>
    private void LookAtPoints()
    {
        var now = DateTime.Now;
        if (!_points.Active && now < _pointsReadAt)
            return;
        _pointsReadAt = now + PointsLookEvery;
        LookAtQuests(now);
        var view = _world?.ReadPoints();
        _pointsView = view;
        if (view is { Skills.Count: > 0 })
            _skillChoices = [.. view.Skills.Select(s => s.Name).Distinct()];
    }

    private PointsView? ReadPointsNow()
    {
        lock (_worldGate)
            return _world?.ReadPoints();
    }

    /// <summary>Inside <see cref="_botGate"/>: the spending going on, or started when there are points; null when nothing to do.</summary>
    private IReadOnlyList<BotAction>? PointsTick(GameState state, BotProfile p)
    {
        bool attacked = state.Dead || state.Attackers.Count > 0 || state.Targets.Any(t => t.AttacksMe);
        if (_points.Active)
        {
            if (attacked)
                _points.Abort("saldırı geldi");
            var actions = _points.Tick(state.Time, _pointsView, p, ReadPointsNow);
            if (!_points.Active)
                PointsDone(state.Time);
            return actions;
        }
        if (attacked || _cleaner.Active || _refill.Active || _selling || _tidying || _brain.WantsClean || _whisper.Active || _points.Wrong
            || _pointsFailures >= PointsMostFailures || World == null || state.Time < _pointsLookAt || state.Time < _pointsPauseUntil)
            return null;
        _pointsLookAt = state.Time + PointsLookEvery;
        if (_pointsView is not { } view)
            return null;
        bool stats = p.SpendStats && view.StatPoints > 0, skills = p.SpendSkills && view.SkillPoints > 0;
        var stat = stats ? PointPlan.NextStat(p, view.Stats) : StatKind.None;
        var skill = skills ? PointPlan.NextSkill(p, view.Skills, windowOpen: false) : null;
        if (stats && stat == StatKind.None && p.StatFirst == (int)StatKind.None)
            TellPoints($"⬆ {view.StatPoints} statü puanı bekliyor; hangisine verileceği belli değil. Ayarlar → Puanlar'dan 1. sırayı seç.");
        if (stat == StatKind.None && skill == null)
            return null;
        if (!FrontTurn.Shared.TryTake(_world?.CharacterName is { Length: > 0 } me ? me : "başka bir PARDUS"))
            return null;
        if (GrowForWork())
            return [];
        _points.Start(state.Time);
        _log("⬆ Puanlar dağıtılıyor: " + string.Join(", ", new[]
        {
            stat != StatKind.None ? $"{view.StatPoints} statü → {PointPlan.Name(stat)}" : "", skill != null ? $"{view.SkillPoints} beceri → {skill.Name}{(skill.Level >= PointPlan.SkillFull ? " (dolduysa sıradaki)" : "")}" : "",
        }.Where(t => t.Length > 0)) + ".");
        return StandStill(p);
    }

    /// <summary>The same words only once.</summary>
    private void TellPoints(string text)
    {
        if (_pointsTold == text)
            return;
        _pointsTold = text;
        _log(text);
    }

    private void PointsDone(TimeSpan now)
    {
        if (_points.Given.Length > 0)
            _log($"⬆ Puan verildi: {_points.Given}.");
        if (_points.Problem is { } problem)
        {
            bool hit = problem == "saldırı geldi";
            _pointsFailures = hit || _points.Blocked ? _pointsFailures : _pointsFailures + 1;
            var pause = hit ? PointsPauseAfterHit : _points.Blocked ? PointsPauseBlocked : PointsPause;
            _pointsPauseUntil = now + pause;
            bool last = _points.Wrong || _pointsFailures >= PointsMostFailures;
            string text = $"⬆ Puan dağıtma yarıda kaldı ({problem}); " + (last ? "bot yeniden başlatılana kadar denenmeyecek." : $"{WaitWords(pause)} sonra yeniden denenecek.");
            _log(text);
            if (last)
                Notify(text);
        }
        else
        {
            _pointsFailures = 0;
            // Nothing could be given (a skill that is full only with its window open): not opened again every few seconds.
            if (_points.Given.Length == 0)
                _pointsPauseUntil = now + PointsPause;
        }
        StartTidy(); // nothing left open, then the turn goes
    }

    /// <summary>The bot started again: tried anew.</summary>
    private void ForgetPoints()
    {
        _points.Reset();
        _pointsFailures = 0;
        _pointsTold = "";
        _pointsLookAt = _pointsPauseUntil = TimeSpan.Zero;
    }
}
