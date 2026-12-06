using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// Groups (Grupları topla on): the mobs are touched one by one (walked to, hit a moment) so they follow the character;
/// once enough are round it (or none left near, or the HP drops), all are hit together with the attack skills. How
/// many is learned: a fight the HP stayed high in, two more next time; one it dropped low in, one fewer.
/// </summary>
internal sealed partial class VisionBrain
{
    internal enum PullState { Off, Pulling, Fighting }

    private PullState _pull;
    private TimeSpan _pullSince;
    private TimeSpan? _calmSince;
    private int _touched, _fightMost;
    /// <summary>Where mobs were touched lately (not gone to again while gathering; fought after).</summary>
    private readonly List<(Point Spot, TimeSpan Until)> _touchedMobs = [];
    private double _fightLow = 1;
    /// <summary>How many to gather now (learned; at most the setting).</summary>
    private int _pullWant;
    internal PullState Pulling => _pull;
    internal int PullWant => _pullWant;

    /// <summary>Mobs this near the character's feet (of the height) are with it (following, fighting).</summary>
    internal const double NearRing = 0.12;
    /// <summary>Only mobs this near (of the height) are gone to for the group; none left: the group is fought.</summary>
    internal const double PullReach = 0.4;
    /// <summary>A mob is hit this long to have it follow.</summary>
    internal static readonly TimeSpan TouchTime = TimeSpan.FromMilliseconds(700);
    /// <summary>Gathering at most this long.</summary>
    internal static readonly TimeSpan PullMost = TimeSpan.FromSeconds(25);
    /// <summary>The HP this low while gathering: fought at once.</summary>
    internal const double PullStopHp = 0.6;
    /// <summary>How many to gather at first.</summary>
    internal const int PullFirst = 3;

    /// <summary>No gathering till then (after dying, after a mob too strong).</summary>
    private TimeSpan _noPullUntil;

    /// <summary>Died: fewer gathered from now on, none for a while.</summary>
    private void PullAfterDeath(TimeSpan now, List<BotAction> actions)
    {
        if (!profile().PullGroups)
            return;
        int was = _pullWant;
        // Halved, and never as many again this run (seen 2026-12-06: grown back to 9 bears, died again).
        _pullCeiling = Math.Max(2, was - 2);
        _pullWant = Math.Max(2, was / 2);
        _pull = PullState.Off;
        _noPullUntil = now + TimeSpan.FromMinutes(2);
        actions.Add(new NoteAction($"🐺 Ölündüğü için mob toplama 2 dakika yapılmayacak; sonra {_pullWant} mob toplanacak (önce {was})."));
    }

    /// <summary>At most this many gathered this run (lowered by each death).</summary>
    private int _pullCeiling = int.MaxValue;

    private void ResetPull()
    {
        _noPullUntil = TimeSpan.Zero;
        _pullCeiling = int.MaxValue;
        _pull = PullState.Off;
        _calmSince = null;
        _pullWant = Math.Min(PullFirst, Math.Max(2, profile().PullMaxMobs));
    }

    /// <summary>Mobs gone to for the group: farther than the ring round the character, within reach, not left lately.</summary>
    private bool MoreToGather(VisionView view, Point me, int h, TimeSpan now)
    {
        _touchedMobs.RemoveAll(t => t.Until <= now);
        return view.Mobs.Any(m => Distance(m.Body, me) is var d && d > h * NearRing && d <= h * PullReach
                                  && !_triedMobs.Any(t => Distance(t.Spot, m.Body) <= h * 0.05)
                                  && !_touchedMobs.Any(t => Distance(t.Spot, m.Body) <= h * 0.05));
    }

    /// <summary>
    /// A mob hitting already (or one targeted) while more stand near: those hitting are part of the group, and the
    /// others are gathered too before all are hit (the user: "yanında moblar olduğu hâlde hâlâ toplu kesmiyor").
    /// Not with the HP low, nor when enough are round the character already. True: gathering started now.
    /// </summary>
    private bool GatherThoughHit(VisionView view, TimeSpan now, BotProfile p, double hp, bool hit, bool bar, List<BotAction> actions)
    {
        // Not before the start's steps are done (the windows, the buffs): what hits only fought back.
        if (_pull != PullState.Off || !(bar || hit) || !p.PullGroups || _revived != Revived.No || _returning || _trip != null || now < _noPullUntil
            || hp < PullStartHp || _start != StartStep.Done)
            return false;
        int h = view.State.Height;
        var me = Feet(view.State);
        int near = view.Mobs.Count(m => Distance(m.Body, me) <= h * NearRing);
        _pullWant = Math.Clamp(_pullWant, 2, Math.Max(2, p.PullMaxMobs));
        if (near >= _pullWant || !MoreToGather(view, me, h, now))
            return false;
        _pull = PullState.Pulling;
        _pullSince = now;
        _touched = Math.Max(1, near);
        _goal = null;
        _nearSince = null;
        actions.Add(new NoteAction(hit
            ? $"🐺 {Math.Max(1, near)} mob zaten vuruyor, yakında başkaları da var: onlar da toplanıyor (hedef {_pullWant} mob)."
            : $"🐺 Bir mob seçili, yakında başkaları da var: onlar da toplanıyor (hedef {_pullWant} mob)."));
        return true;
    }

    /// <summary>Gathering is started (while hit) only with the HP at least this high.</summary>
    internal const double PullStartHp = 0.75;

    /// <summary>The group's state this tick (true: gathering, the mobs not with the character yet gone to).</summary>
    private bool Pull(VisionView view, TimeSpan now, BotProfile p, double hp, bool hit, List<BotAction> actions)
    {
        if (!p.PullGroups || _revived != Revived.No || _returning || _trip != null || now < _noPullUntil || _start != StartStep.Done)
        {
            _pull = PullState.Off;
            return false;
        }
        int h = view.State.Height;
        var me = Feet(view.State);
        int near = view.Mobs.Count(m => Distance(m.Body, me) <= h * NearRing);
        int cap = Math.Max(2, p.PullMaxMobs);
        _pullWant = Math.Clamp(_pullWant, 2, cap);
        switch (_pull)
        {
            case PullState.Off:
                // Something hitting already (a bar, the HP going down): fought first.
                if (view.State.HasTarget || hit)
                {
                    StartFight(now, near);
                    return false;
                }
                if (view.Mobs.Count == 0)
                    return false;
                _pull = PullState.Pulling;
                _pullSince = now;
                _touched = 0;
                actions.Add(new NoteAction($"🐺 Mob toplanıyor: birer kez vurup peşine takılmaları sağlanıyor (hedef {_pullWant} mob)."));
                break;
            case PullState.Pulling:
            {
                bool more = MoreToGather(view, me, h, now);
                string? why = near >= _pullWant ? $"{near} mob toplandı"
                    : hp < PullStopHp ? $"can %{hp * 100:0}'e düştü ({near} mob yanında)"
                    : now - _pullSince >= PullMost ? $"{PullMost.TotalSeconds:0} sn doldu ({near} mob yanında)"
                    : !more && _touched > 0 ? $"yakında başka mob yok ({near} mob yanında)"
                    : null;
                if (why == null)
                {
                    Enter(BotPhase.Gathering, now);
                    return true;
                }
                actions.Add(new NoteAction($"🐺 Toplama bitti: {why}; hepsine birden saldırılıyor."));
                StartFight(now, near);
                return false;
            }
            case PullState.Fighting:
                _fightLow = Math.Min(_fightLow, hp);
                _fightMost = Math.Max(_fightMost, near);
                if (near > 0 || view.State.HasTarget)
                {
                    _calmSince = null;
                    return false;
                }
                _calmSince ??= now;
                if (now - _calmSince < TimeSpan.FromSeconds(1.5))
                    return false;
                // The group is done: how many next time by how the HP held.
                int was = _pullWant;
                // Fewer at once when the HP went under half; one more only when it held well (the HP going under a
                // third with 9 bears killed the character twice: grown slowly).
                if (_fightLow < 0.5)
                    _pullWant = Math.Max(2, _pullWant - (_fightLow < 0.35 ? 2 : 1));
                else if (_fightLow > 0.75 && _fightMost >= _pullWant - 1)
                    _pullWant = Math.Min(Math.Min(cap, _pullCeiling), _pullWant + 1);
                if (_pullWant != was)
                    actions.Add(new NoteAction($"🐺 Grup kesildi (en düşük can %{_fightLow * 100:0}); bundan sonra {_pullWant} mob toplanacak."));
                _pull = PullState.Off;
                return false;
        }
        Enter(BotPhase.Gathering, now);
        return _pull == PullState.Pulling;
    }

    private void StartFight(TimeSpan now, int near)
    {
        _touchedMobs.Clear();
        _pull = PullState.Fighting;
        _fightLow = 1;
        _fightMost = near;
        _calmSince = null;
        _goal = null;
        _nearSince = null;
    }

    /// <summary>Gathering, next to a mob: hit a moment, then on to the next (true: touched now).</summary>
    private bool Touched(Point at, TimeSpan now)
    {
        if (_nearSince is not { } since || now - since < TouchTime)
            return false;
        _touched++;
        // Not gone to again while gathering (it follows; those round the character aren't gone to anyway).
        _touchedMobs.Add((at, now + TimeSpan.FromSeconds(6)));
        _goal = null;
        _nearSince = null;
        return true;
    }
}
