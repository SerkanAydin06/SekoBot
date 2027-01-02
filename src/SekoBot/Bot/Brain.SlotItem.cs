using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// The item on quick slot 5 (the user 2026-12-19: the new "Punç" gives EXP +%10, speed and attack for 30 minutes,
/// shown at the top left; "5. slotta var ise basmamız lazım"): pressed whenever none of its effects is on. Which effects
/// it gives is learnt from what came up at the top left after pressing it; until then the EXP effect is watched.
/// </summary>
internal sealed partial class Brain
{
    /// <summary>For each item: the effects that came up after it was used.</summary>
    private readonly Dictionary<int, HashSet<int>> _itemEffects = [];
    private TimeSpan _slotItemAt = Never;
    private int _slotItemUsed;
    private Dictionary<int, TimeSpan?> _effectsBefore = [];
    private int _slotItemMisses;
    /// <summary>The item whose effect was seen on: it works, also when it was used before this PARDUS started (2026-12-20
    /// 17:36: after an update the Punç was given up after three presses again).</summary>
    private int _slotItemWorked;

    /// <summary>A press is looked at this long after (the effect comes up at once).</summary>
    internal static readonly TimeSpan SlotItemSettle = TimeSpan.FromSeconds(4);
    /// <summary>Three presses with nothing coming up: left this long.</summary>
    internal static readonly TimeSpan SlotItemRest = TimeSpan.FromMinutes(10);
    /// <summary>An item that worked before: the PC's clock can run ahead of the game's, the effect then looks ended while
    /// the game still has it on (2026-12-20: 1-2 minutes in the VMs; 10 minutes were lost each time). Tried on, every
    /// 20 s for about 5 minutes.</summary>
    internal static readonly TimeSpan SlotItemAgain = TimeSpan.FromSeconds(20);
    private const int SlotItemTries = 3, SlotItemKnownTries = 17;

    private void UseSlotItem(GameState state, List<BotAction> actions)
    {
        if (state.Effects is not { } effects || state.Dead)
            return;
        var now = state.Time;
        if (_slotItemAt != Never && now - _slotItemAt < SlotItemSettle)
            return;
        // What the last press brought up.
        if (_slotItemAt != Never && _slotItemUsed != 0)
        {
            // Came up = new, or its time started again (the old one can still be listed for a moment, ended).
            var came = effects.Where(e => Fresh(e, _effectsBefore)).Select(e => e.Id).ToHashSet();
            if (came.Count > 0)
            {
                _itemEffects[_slotItemUsed] = came;
                _slotItemMisses = 0;
                actions.Add(new NoteAction($"🍹 {ItemBook.NameOf(_slotItemUsed)} kullanıldı: "
                    + string.Join(", ", effects.Where(e => came.Contains(e.Id)).Select(e => e.Text))
                    + (effects.Where(e => came.Contains(e.Id)).Select(e => e.Left).Max() is TimeSpan left ? $" ({left.TotalMinutes:0} dk)" : "") + "."));
            }
            else if (++_slotItemMisses >= SlotItemTries && (_itemEffects.ContainsKey(_slotItemUsed) || _slotItemWorked == _slotItemUsed) && _slotItemMisses < SlotItemKnownTries)
            {
                _slotItemAt = now + SlotItemAgain - SlotItemSettle;
                _slotItemUsed = 0;
                return;
            }
            else if (_slotItemMisses >= SlotItemTries)
            {
                actions.Add(new NoteAction($"🍹 5. yuvadaki {ItemBook.NameOf(_slotItemUsed)} {_slotItemMisses} kez basıldı, etkisi görülmedi; 10 dk sonra yeniden denenecek."));
                _slotItemMisses = 0;
                _slotItemAt = now + SlotItemRest - SlotItemSettle;
                _slotItemUsed = 0;
                return;
            }
            _slotItemUsed = 0;
        }
        if (_slotItemAt != Never && now < _slotItemAt)
            return;
        if (state.Slot5Item is not int item || item <= 1)
            return;
        // Pressed only once it has ended: while it runs the game does not take it (2026-12-19 01:20 a press 2 s early
        // was lost, the next came 2 minutes later).
        bool on = _itemEffects.TryGetValue(item, out var known)
            ? effects.Any(e => known.Contains(e.Id) && e.Left is not { Ticks: <= 0 })
            : effects.Any(e => e.Text.Contains("EXP", StringComparison.OrdinalIgnoreCase) && e.Left is not { Ticks: <= 0 });
        if (on)
        {
            _slotItemWorked = item;
            return;
        }
        // Ended but still listed: it worked, and the game may hold it on a little longer. Seen 2027-01-02 17:36: ended within the
        // 20 s of an update, given up after three presses, 10 minutes of EXP +%60 lost.
        if (!_itemEffects.ContainsKey(item) && effects.Any(e => e.Text.Contains("EXP", StringComparison.OrdinalIgnoreCase) && e.Left is { Ticks: <= 0 }))
            _slotItemWorked = item;
        _effectsBefore = effects.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.Max(e => e.Left));
        _slotItemUsed = item;
        _slotItemAt = now;
        actions.Add(new KeyTapAction(Keys.D5));
    }

    /// <summary>An effect with time on it that was not there before the press, or whose time grew by a minute.</summary>
    internal static bool Fresh(GameEffect e, IReadOnlyDictionary<int, TimeSpan?> before) =>
        e.Left is { } left && left > TimeSpan.FromMinutes(1)
        && (!before.TryGetValue(e.Id, out var was) || was is { } w && left > w + TimeSpan.FromMinutes(1));
}
