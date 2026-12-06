using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>
/// The skills by the skill bar on screen (Becerileri otomatik kullan on): an empty slot isn't pressed, a dark one
/// (waiting) isn't either. What each skill is, is learned from the screen: its picture at the top left (where the buffs
/// that are on show): a buff, pressed again when its picture there is gone. Pressed and its slot went dark with no
/// picture there: an attack skill, used only while hitting a crowd (at least "Alan skili: etrafta en az mob" round the
/// character; the user: "alan skilini etrafı kalabalıkken vurması lazım"). What a skill is, is kept by its picture
/// (<see cref="VisionSkillBook"/>): known again on the next start, not pressed to find out.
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

    /// <summary>The skills known by their picture (null: none kept, as in the tests).</summary>
    internal VisionSkillBook? SkillBook { get; init; }
    /// <summary>Each slot's picture its kind goes with (another skill put in the slot: learned again).</summary>
    private float[]?[] _kindIcon = new float[BotProfile.SkillSlots][];
    /// <summary>Since when a slot's skill isn't known (pressed to learn it while calm only after a while: an area
    /// skill wasted with no one round).</summary>
    private TimeSpan?[] _unknownSince = new TimeSpan?[BotProfile.SkillSlots];
    /// <summary>A skill not known this long is pressed while calm to learn it (else only in a crowd).</summary>
    internal static readonly TimeSpan CalmProbeAfter = TimeSpan.FromMinutes(2);
    /// <summary>Mobs this near the character's feet (of the height) count for the crowd the attack skills wait for.</summary>
    internal const double CrowdRing = 0.15;

    internal SkillKind KindOf(int slot) => slot < _kinds.Length ? _kinds[slot] : SkillKind.Unknown;

    private void ResetSkills()
    {
        int n = Math.Max(BotProfile.SkillSlots, profile().Keys.Skills.Length);
        _kinds = new SkillKind[n];
        _pressedAt = Enumerable.Repeat(Never, n).ToArray();
        _restUntil = new TimeSpan[n];
        _fails = new int[n];
        _probeTries = new int[n];
        _kindIcon = new float[n][];
        _unknownSince = new TimeSpan?[n];
        _probe = -1;
    }

    /// <summary>The skills go by the skill bar on screen (read, and the setting on).</summary>
    private static bool ScreenSkillsOn(VisionView view, BotProfile p) => p.AutoSkills && view.Skills is { Count: > 0 };

    private static string KindWord(SkillKind kind) => kind == SkillKind.Buff ? "buff" : "saldırı/alan skili";

    /// <summary>Learned what a skill is: kept by its picture.</summary>
    private void Learned(int i, ScreenSlot s, SkillKind kind)
    {
        _kinds[i] = kind;
        _kindIcon[i] = s.Icon;
        _unknownSince[i] = null;
        if (s.Icon != null)
            SkillBook?.Learn(s.Icon, kind);
    }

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
                _kindIcon[i] = null;
                _unknownSince[i] = null;
                _probeTries[i] = 0;
                continue;
            }
            // Another skill put in the slot (its picture changed): what it is, learned again.
            if (s.Icon != null && _kindIcon[i] is { } was && VisionSkillBook.Like(s.Icon, was) < VisionSkillBook.Alike)
            {
                _kinds[i] = SkillKind.Unknown;
                _kindIcon[i] = null;
                _probeTries[i] = 0;
            }
            if (_kinds[i] == SkillKind.Unknown && s.Icon != null && SkillBook?.Find(s.Icon) is { } known)
            {
                _kinds[i] = known;
                _kindIcon[i] = s.Icon;
                _unknownSince[i] = null;
                actions.Add(new NoteAction($"🧠 {keys[i]} resminden tanındı: {KindWord(known)}" +
                    (known == SkillKind.Buff ? " (sol üstte simgesi gidince yeniden basılacak)." : $" (etrafta en az {p.VisionAreaSkillMobs} mob varken kullanılacak).")));
            }
            if (_kinds[i] == SkillKind.Unknown)
                _unknownSince[i] ??= now;
            if (s.Buffed == true && _kinds[i] != SkillKind.Buff)
            {
                Learned(i, s, SkillKind.Buff);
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
                    Learned(i, slots[i], SkillKind.Attack);
                    actions.Add(new NoteAction($"⚔ {keys[i]} bir saldırı/alan skili (basınca sol üstte buff çıkmadı); etrafta en az {p.VisionAreaSkillMobs} mob varken kullanılacak."));
                }
                else if (++_probeTries[i] >= 3)
                {
                    Learned(i, slots[i], SkillKind.Attack);
                    actions.Add(new NoteAction($"⚔ {keys[i]} basınca bir şey değişmedi (hedef isteyen bir skill olabilir); etrafta en az {p.VisionAreaSkillMobs} mob varken denenecek."));
                }
            }
            return;
        }
        bool fighting = _attackHeld && view.State.HasTarget && _pull != PullState.Pulling;
        bool calm = !_attackHeld && !view.State.HasTarget && Phase is BotPhase.Searching or BotPhase.Moving or BotPhase.Turning;
        bool mana = view.State.Mp is not double mp || mp >= 0.1;
        // A crowd round the character: the mobs by their names near its feet (the one targeted at least).
        var me = Feet(view.State);
        int round = view.Mobs.Count(m => Distance(m.Body, me) <= view.State.Height * CrowdRing);
        bool crowd = fighting && Math.Max(round, view.State.HasTarget ? 1 : 0) >= Math.Max(1, p.VisionAreaSkillMobs);
        for (int i = 0; i < n; i++)
        {
            var s = slots[i];
            if (!s.Filled || !s.Ready || now < _restUntil[i] || now - _pressedAt[i] < PressGap)
                continue;
            bool press = _kinds[i] switch
            {
                SkillKind.Buff => s.Buffed == false,
                SkillKind.Attack => crowd && mana,
                // Not known yet: pressed to learn it in a crowd (an area skill isn't wasted), or calm after a while.
                _ => crowd || calm && _unknownSince[i] is { } since && now - since >= CalmProbeAfter,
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
