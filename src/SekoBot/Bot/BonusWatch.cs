using System.Text.RegularExpressions;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>The bonuses on now: the EXP bonus the game shows, the item on key 5 that gives one, how many are left, how long the last lasts.</summary>
internal sealed record BonusNow(int Exp, string Item, int Count, TimeSpan? Left)
{
    /// <summary>"EXP +%60".</summary>
    public string Value => $"EXP +%{Exp}";
    /// <summary>"Punç 24 dk · 3 tane".</summary>
    public string Note => Item.Length == 0 ? "" : Count == 0 && Left == null ? $"{Item} bitti"
        : $"{Item}{(Left is { } left ? $" {Math.Max(1, left.TotalMinutes):0} dk" : "")} · {(Count == 0 ? "sonuncusu" : $"{Count} tane")}";
}

/// <summary>
/// Watches the EXP bonus (the effects at the top left) and the stock of the item on quick slot 5. 2026-12-24: every bot's Punç ran
/// out in the evening and nobody was told, they farmed the night without it; and the bonus shown is far higher on some evenings
/// (+%60 on 22-23 December, +%10 the day after).
/// </summary>
internal sealed partial class BonusWatch
{
    /// <summary>So many left: told while there is time to get more.</summary>
    internal const int Few = 2;
    /// <summary>A change smaller than this is the item's own coming and going.</summary>
    internal const int Step = 20;
    /// <summary>Gone from the bag this long: not one bad reading.</summary>
    internal static readonly TimeSpan GoneFor = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan UpFor = TimeSpan.FromMinutes(1);
    /// <summary>Longer for a drop: the item can take minutes to be used again (the clocks, <see cref="Brain.SlotItemAgain"/>).</summary>
    internal static readonly TimeSpan DownFor = TimeSpan.FromMinutes(7);

    private int _item, _count = -1;
    private bool _outTold;
    private TimeSpan? _goneSince, _changeSince;
    private int? _told;
    private HashSet<int> _known = [];

    public BonusNow? Now { get; private set; }

    [GeneratedRegex(@"EXP \+%(\d+)")]
    private static partial Regex ExpText();

    /// <summary>The EXP bonus among the effects (percent; 0: none).</summary>
    internal static int ExpOf(IEnumerable<GameEffect> effects) =>
        effects.Where(e => e.Left is not { Ticks: <= 0 }).Select(e => ExpText().Match(e.Text)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();

    /// <param name="slotItem">What lies on key 5 (null: nothing).</param>
    /// <param name="count">How many of an item the bag holds.</param>
    /// <returns>What to tell.</returns>
    public List<string> Tick(TimeSpan now, IReadOnlyList<GameEffect>? effects, int? slotItem, Func<int, int> count, Func<int, string> name)
    {
        var tell = new List<string>();
        if (effects == null)
            return tell;
        int exp = ExpOf(effects);
        // The item on key 5 counts as one that gives a bonus once effects with an end are on beside it.
        var timed = effects.Where(e => e.Left is { Ticks: > 0 }).ToList();
        if (slotItem is int item and > 1 && item != _item && timed.Any(e => ExpText().IsMatch(e.Text)))
        {
            (_item, _count, _outTold, _goneSince) = (item, count(item), false, null);
            _known = [.. timed.Select(e => e.Id)];
        }
        TimeSpan? left = timed.Where(e => _known.Contains(e.Id)).Select(e => e.Left).Min();
        if (_item != 0)
        {
            int have = count(_item);
            if (have > 0)
            {
                _goneSince = null;
                if (have <= Few && _count > Few)
                    tell.Add($"🍹 {name(_item)} azaldı: {have} tane kaldı. Bitince bonusu da biter.");
                (_count, _outTold) = (have, false);
            }
            else if (!_outTold && now - (_goneSince ??= now) >= GoneFor)
            {
                (_count, _outTold) = (0, true);
                tell.Add($"🍹 {name(_item)} bitti" + (left is { } last ? $"; sonuncusunun etkisi {Math.Max(1, last.TotalMinutes):0} dk daha sürer." : "; bonusu artık yok."));
            }
        }
        Now = new BonusNow(exp, _item == 0 ? "" : name(_item), Math.Max(0, _count), left);

        _told ??= exp;
        if (Math.Abs(exp - _told.Value) < Step)
            _changeSince = null;
        else if (now - (_changeSince ??= now) >= (exp > _told ? UpFor : DownFor))
        {
            tell.Add($"🍹 EXP bonusu {(exp > _told ? "yükseldi" : "düştü")}: %{_told} → %{exp}.");
            (_told, _changeSince) = (exp, null);
        }
        return tell;
    }
}
