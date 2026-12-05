using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// The skills by the skill bar on screen (Becerileri otomatik kullan on): an empty slot isn't pressed, a dark one
/// (waiting) isn't either. What each skill is, is learned from the screen: its picture at the top left (where the buffs
/// that are on show): a buff, pressed again when its picture there is gone. Pressed and its slot went dark with no
/// picture there: an attack skill, used while hitting mobs (in a gathered group: on all of them).
/// </summary>
internal sealed partial class VisionBrain
{
    internal enum SkillKind { Unknown, Buff, Attack }

    private SkillKind[] _kinds = new SkillKind[BotProfile.SkillSlots];
    private TimeSpan[] _pressedAt = new TimeSpan[BotProfile.SkillSlots], _restUntil = new TimeSpan[BotProfile.SkillSlots];
    private int[] _fails = new int[BotProfile.SkillSlots], _probeTries = new int[BotProfile.SkillSlots];
    /// <summary>A skill pressed to see what it is (-1: none), when, whether its slot went dark since.</summary>
    private int _probe = -1;
    private TimeSpan _probeAt;
    private bool _probeDark;
    /// <summary>After pressing a skill to learn it: this long to see its picture at the top left.</summary>
    internal static readonly TimeSpan ProbeWait = TimeSpan.FromMilliseconds(2500);
    /// <summary>The same skill pressed again no sooner than this (its slot goes dark a moment after).</summary>
    internal static readonly TimeSpan PressGap = TimeSpan.FromMilliseconds(1500);

    internal SkillKind KindOf(int slot) => slot < _kinds.Length ? _kinds[slot] : SkillKind.Unknown;

    private void ResetSkills()
    {
        int n = Math.Max(BotProfile.SkillSlots, profile().Keys.Skills.Length);
        _kinds = new SkillKind[n];
        _pressedAt = Enumerable.Repeat(Never, n).ToArray();
        _restUntil = new TimeSpan[n];
        _fails = new int[n];
        _probeTries = new int[n];
        _probe = -1;
    }

    /// <summary>The skills go by the skill bar on screen (read, and the setting on).</summary>
    private static bool ScreenSkillsOn(VisionView view, BotProfile p) => p.AutoSkills && view.Skills is { Count: > 0 };

    private void AutoSkills(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        var slots = view.Skills!;
        var keys = p.Keys.Skills;
        int n = Math.Min(Math.Min(slots.Count, keys.Length), _kinds.Length);
        for (int i = 0; i < n; i++)
        {
            var s = slots[i];
            if (!s.Filled)
            {
                _kinds[i] = SkillKind.Unknown;
                _probeTries[i] = 0;
                continue;
            }
            if (s.Buffed == true && _kinds[i] != SkillKind.Buff)
            {
                _kinds[i] = SkillKind.Buff;
                actions.Add(new NoteAction($"✨ {keys[i]} bir buff (simgesi sol üstteki aktif buff'larda); simgesi gidince yeniden basılacak."));
            }
            // Pressed and its slot went dark: it was used.
            if (!s.Ready && now - _pressedAt[i] < TimeSpan.FromSeconds(3))
                _fails[i] = 0;
        }
        // A skill pressed to learn it: what it did.
        if (_probe >= 0)
        {
            int i = _probe;
            if (i >= n)
            {
                _probe = -1;
                return;
            }
            if (!slots[i].Ready)
                _probeDark = true;
            if (now - _probeAt < ProbeWait)
                return;
            _probe = -1;
            if (_kinds[i] == SkillKind.Unknown)
            {
                if (_probeDark)
                {
                    _kinds[i] = SkillKind.Attack;
                    actions.Add(new NoteAction($"⚔ {keys[i]} bir saldırı skili (basınca sol üstte buff çıkmadı); moblara vururken kullanılacak."));
                }
                else if (++_probeTries[i] >= 3)
                {
                    _kinds[i] = SkillKind.Attack;
                    actions.Add(new NoteAction($"⚔ {keys[i]} basınca bir şey değişmedi (hedef isteyen bir skill olabilir); moblara vururken denenecek."));
                }
            }
            return;
        }
        bool fighting = _attackHeld && view.State.HasTarget && _pull != PullState.Pulling;
        bool calm = !_attackHeld && !view.State.HasTarget && Phase is BotPhase.Searching or BotPhase.Moving or BotPhase.Turning;
        bool mana = view.State.Mp is not double mp || mp >= 0.1;
        for (int i = 0; i < n; i++)
        {
            var s = slots[i];
            if (!s.Filled || !s.Ready || now < _restUntil[i] || now - _pressedAt[i] < PressGap)
                continue;
            bool press = _kinds[i] switch
            {
                SkillKind.Buff => s.Buffed == false,
                SkillKind.Attack => fighting && mana,
                _ => calm,
            };
            if (!press)
                continue;
            // Pressed a moment ago and its slot never went dark: it can't be used now (no MP, ...): a rest after a few.
            if (now - _pressedAt[i] < TimeSpan.FromSeconds(5) && ++_fails[i] >= 3)
            {
                _fails[i] = 0;
                _restUntil[i] = now + TimeSpan.FromSeconds(20);
                continue;
            }
            actions.Add(new KeyTapAction(keys[i]));
            _pressedAt[i] = now;
            if (_kinds[i] == SkillKind.Unknown)
            {
                _probe = i;
                _probeAt = now;
                _probeDark = false;
            }
            return; // one a tick
        }
    }
}
