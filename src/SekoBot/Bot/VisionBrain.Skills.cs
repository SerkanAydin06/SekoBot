using SekoBot.Config;
using SekoBot.Vision;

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

    /// <summary>Each buff's own picture in the row at the top left (learned seeing it come up after a press), whether
    /// the skill bar's picture was ever found there (the old way works for it).</summary>
    private float[]?[] _rowPicture = new float[BotProfile.SkillSlots][];
    private bool[] _rowWorked = new bool[BotProfile.SkillSlots];
    /// <summary>A skill pressed: the row as it was, looked at a few seconds for a new icon.</summary>
    private (int Slot, TimeSpan At, IReadOnlyList<float[]?> Before)? _rowWatch;
    /// <summary>The row a moment ago (a new icon is one that stays).</summary>
    private IReadOnlyList<float[]?>? _rowPrev;
    private TimeSpan _rowPrevAt = Never;
    /// <summary>A new icon in the row looked for this long after a press (the game shows it ~0.5 s after the cast).</summary>
    internal static readonly TimeSpan RowWatchFor = TimeSpan.FromMilliseconds(3500);
    internal bool BuffPictureKnown(int slot) => slot < _rowPicture.Length && _rowPicture[slot] != null;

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
        _rowPicture = new float[n][];
        _rowWorked = new bool[n];
        _rowWatch = null;
        _rowPrev = null;
        _probe = -1;
    }

    /// <summary>The skills go by the skill bar on screen (read, and the setting on).</summary>
    private static bool ScreenSkillsOn(VisionView view, BotProfile p) => p.AutoSkills && view.Skills is { Count: > 0 };

    private static string KindWord(SkillKind kind) => kind == SkillKind.Buff ? "buff" : "saldırı/alan skili";

    /// <summary>Learned what a skill is: kept by its picture.</summary>
    private void Learned(int i, ScreenSlot s, SkillKind kind, float[]? row = null)
    {
        _kinds[i] = kind;
        _kindIcon[i] = s.Icon;
        _unknownSince[i] = null;
        if (row != null)
            _rowPicture[i] = row;
        if (s.Icon != null)
            SkillBook?.Learn(s.Icon, kind, row);
    }

    /// <summary>
    /// After a press: a new icon come up in the row at the top left (where nothing like it was, and staying) makes the
    /// skill a buff, that icon its picture (2026-12-14: F1's buff taken for an attack skill, its picture in the bar not
    /// like the one in the row; used only in a crowd, off for minutes on the way). Moving, the ground behind the row
    /// changes all over: nothing is learned then (one place changed only).
    /// </summary>
    private void WatchRow(VisionView view, TimeSpan now, IReadOnlyList<ScreenSlot> slots, Keys[] keys, BotProfile p, List<BotAction> actions)
    {
        if (view.BuffRow is not { } row)
            return;
        if (_rowWatch is { } w)
        {
            if (now - w.At > RowWatchFor || w.Slot >= slots.Count)
                _rowWatch = null;
            else if (now - w.At >= TimeSpan.FromMilliseconds(800) && _rowPrev is { } prev && _rowPrevAt - w.At >= TimeSpan.FromMilliseconds(300))
            {
                int changed = 0, steady = 0, found = -1;
                for (int k = 0; k < row.Count && k < w.Before.Count && k < prev.Count; k++)
                {
                    if (w.Before[k] is not { } b || row[k] is not { } c || prev[k] is not { } q)
                        continue;
                    var now_ = ScreenBuffRow.Picture(c);
                    if (ScreenBuffRow.Like(ScreenBuffRow.Picture(b), now_) >= 0.6)
                        continue;
                    changed++;
                    if (ScreenBuffRow.Like(ScreenBuffRow.Picture(q), now_) >= 0.95 && ScreenBuffRow.IconLike(c) >= ScreenBuffRow.IconAt)
                        (steady, found) = (steady + 1, k);
                }
                if (changed == 1 && steady == 1 && row[found] is { } icon)
                {
                    var pic = ScreenBuffRow.Picture(icon);
                    int i = w.Slot;
                    bool other = Enumerable.Range(0, _rowPicture.Length)
                        .Any(j => j != i && _rowPicture[j] is { } o && ScreenBuffRow.Like(o, pic) >= ScreenBuffRow.ShowsAt);
                    if (!other)
                    {
                        var was = _kinds[i];
                        Learned(i, slots[i], SkillKind.Buff, pic);
                        actions.Add(new NoteAction(was == SkillKind.Buff
                            ? $"✨ {keys[i]} buff'ının sol üstteki simgesi öğrenildi; simgesi gidince hemen yeniden basılacak."
                            : $"✨ {keys[i]} bir buff (basınca sol üstte simgesi çıktı{(was == SkillKind.Attack ? "; önce saldırı skili sanılıyordu" : "")}); simgesi gidince hemen yeniden basılacak."));
                        if (_probe == i)
                            _probe = -1;
                    }
                    _rowWatch = null;
                }
            }
        }
        if (now - _rowPrevAt >= TimeSpan.FromMilliseconds(400))
            (_rowPrev, _rowPrevAt) = (row, now);
    }

    /// <summary>A buff to be pressed: its icon not in the row (by its own picture when learned; else the skill bar's
    /// picture when that was ever found there); never found either way: pressed whenever it can be (it is cast anew).</summary>
    private bool BuffOff(int i, ScreenSlot s, VisionView view)
    {
        if (_rowPicture[i] is { } pic && view.BuffRow is { } row)
            return !ScreenBuffRow.Shows(row, pic);
        if (_rowWorked[i])
            return s.Buffed == false;
        return s.Buffed != null;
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
                _rowPicture[i] = null;
                _rowWorked[i] = false;
                continue;
            }
            // Another skill put in the slot (its picture changed): what it is, learned again.
            if (s.Icon != null && _kindIcon[i] is { } was && VisionSkillBook.Like(s.Icon, was) < VisionSkillBook.Alike)
            {
                _kinds[i] = SkillKind.Unknown;
                _kindIcon[i] = null;
                _probeTries[i] = 0;
                _rowPicture[i] = null;
                _rowWorked[i] = false;
            }
            if (_kinds[i] == SkillKind.Unknown && s.Icon != null && SkillBook?.Find(s.Icon) is { } known)
            {
                _kinds[i] = known;
                _kindIcon[i] = s.Icon;
                _unknownSince[i] = null;
                _rowPicture[i] = known == SkillKind.Buff ? SkillBook?.FindRow(s.Icon) : null;
                actions.Add(new NoteAction($"🧠 {keys[i]} resminden tanındı: {KindWord(known)}" +
                    (known == SkillKind.Buff ? " (sol üstte simgesi gidince yeniden basılacak)." : $" (etrafta en az {p.VisionAreaSkillMobs} mob varken kullanılacak).")));
            }
            if (_kinds[i] == SkillKind.Unknown)
                _unknownSince[i] ??= now;
            if (s.Buffed == true)
                _rowWorked[i] = true;
            if (s.Buffed == true && _kinds[i] != SkillKind.Buff)
            {
                Learned(i, s, SkillKind.Buff);
                actions.Add(new NoteAction($"✨ {keys[i]} bir buff (simgesi sol üstteki aktif buff'larda); simgesi gidince yeniden basılacak."));
            }
            // Pressed and its slot went dark: it was used.
            if (!s.Ready && now - _pressedAt[i] < TimeSpan.FromSeconds(3))
                _fails[i] = 0;
        }
        WatchRow(view, now, slots, keys, p, actions);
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
            // Still looked at for a new icon in the row (a buff's comes up a moment after the cast).
            if (now - _probeAt < ProbeWait || _rowWatch?.Slot == i)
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
        // A crowd round the character: the mobs by their names near its feet (the one targeted at least).
        var me = Feet(view.State);
        int round = view.Mobs.Count(m => Distance(m.Body, me) <= view.State.Height * CrowdRing);
        // Fighting: hitting a target, or gathering mobs (the user, 2026-12-14: "skilleri olabildiğince kullanabilmemiz
        // lazım"; the gathering took minutes with the mobs round it, no attack skill used meanwhile), or hit with mobs by.
        bool fighting = view.State.HasTarget && (_attackHeld || _pull == PullState.Pulling) || now - _hitAt < HitLately && round > 0;
        bool calm = !_attackHeld && !view.State.HasTarget && Phase is BotPhase.Searching or BotPhase.Moving or BotPhase.Turning;
        bool mana = view.State.Mp is not double mp || mp >= 0.1;
        bool crowd = fighting && Math.Max(round, view.State.HasTarget ? 1 : 0) >= Math.Max(1, p.VisionAreaSkillMobs);
        for (int i = 0; i < n; i++)
        {
            var s = slots[i];
            if (!s.Filled || !s.Ready || now < _restUntil[i] || now - _pressedAt[i] < PressGap)
                continue;
            bool press = _kinds[i] switch
            {
                SkillKind.Buff => BuffOff(i, s, view),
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
            // A new icon in the row after it: a buff (and its picture there), whatever it was taken for.
            if (view.BuffRow is { } before && !(_kinds[i] == SkillKind.Buff && _rowPicture[i] != null))
                _rowWatch = (i, now, before);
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
