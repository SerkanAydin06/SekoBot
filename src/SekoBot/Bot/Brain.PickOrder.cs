using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Which item the pickup key takes. Not the closest one (believed until 2026-12-20): of those within about 80–90 units
/// the one first in the game's own list of drops (measured in the game, see <see cref="PickProbe"/>: 37 of 38 presses;
/// the closest one only 27). So junk right beside the wanted item does no harm when it comes later in the list, and junk
/// further off than the wanted one is taken when it comes earlier.
/// </summary>
internal sealed partial class Brain
{
    /// <summary>The key surely reaches this far, and surely not further than that (world units; seen: 77 yes, 94 no).</summary>
    internal const double PickSure = 75, PickMost = 100;
    /// <summary>A pressed item takes this long to be gone at most (seen: 320–590 ms): a press meanwhile takes the next one.</summary>
    internal const int PickTakesMs = 900;
    /// <summary>Wanted item this near (world units): the spot to pick it up from is gone for, not the item itself.</summary>
    internal const double PickPlan = 250;

    private long _pickedLast;
    private TimeSpan _pickedLastAt = Never;

    /// <summary>The item the key takes with this reach (<paramref name="gone"/>: taken by the press before, not told yet).</summary>
    internal static GroundPick? Takes(IReadOnlyList<GroundPick> items, Vec3 me, double reach, long gone = 0)
    {
        GroundPick? first = null;
        foreach (var item in items)
            if (item.Id != gone && item.At.DistanceXY(me) <= reach && (first is not { } f || item.Order < f.Order))
                first = item;
        return first;
    }

    /// <summary>The key pressed here takes something wanted, whatever its exact reach is.</summary>
    internal static bool PickIsClean(IReadOnlyList<GroundPick> items, Vec3 me, long gone = 0) =>
        Takes(items, me, PickSure, gone) is { Junk: false } && Takes(items, me, (PickSure + PickMost) / 2, gone) is { Junk: false }
        && Takes(items, me, PickMost, gone) is { Junk: false };

    /// <summary>With <paramref name="gone"/> taken already a press takes nothing unwanted (nothing at all is fine too).</summary>
    internal static bool NoJunkLeft(IReadOnlyList<GroundPick> items, Vec3 me, long gone) =>
        Takes(items, me, PickSure, gone) is not { Junk: true } && Takes(items, me, (PickSure + PickMost) / 2, gone) is not { Junk: true }
        && Takes(items, me, PickMost, gone) is not { Junk: true };

    /// <summary>Where to stand so that the key takes <paramref name="wanted"/> and no junk: the nearest such spot round it;
    /// null when there is none (junk earlier in the list lies too close to it).</summary>
    internal static Vec3? PickSpot(IReadOnlyList<GroundPick> items, Vec3 me, GroundPick wanted)
    {
        Vec3? best = null;
        double bestAway = double.MaxValue;
        for (int ring = 0; ring <= 3; ring++)
            for (int turn = 0; turn < (ring == 0 ? 1 : 16); turn++)
            {
                double angle = turn * Math.PI / 8, off = ring * 20;
                var spot = wanted.At with { X = wanted.At.X + Math.Cos(angle) * off, Y = wanted.At.Y + Math.Sin(angle) * off };
                double away = spot.DistanceXY(me);
                if (away < bestAway && PickIsClean(items, spot))
                    (best, bestAway) = (spot, away);
            }
        return best;
    }

    /// <summary>The item a press just before took and that may still be in the list.</summary>
    private long JustPicked(TimeSpan now) => _pickedLastAt != Never && now - _pickedLastAt < Ms(PickTakesMs) ? _pickedLast : 0;

    /// <summary>Nothing unwanted comes in with a press right now; null when the game's list isn't known.</summary>
    private bool? CleanNow(GameState state)
    {
        if (state.Picks is not { } items || state.Position is not Vec3 me)
            return null;
        // Both ways: the item pressed for a moment ago is gone already, or it isn't (the press got lost).
        return JustPicked(state.Time) is var gone and not 0
            ? NoJunkLeft(items, me, gone) && PickIsClean(items, me)
            : PickIsClean(items, me);
    }

    /// <summary>The key goes out just now: what it takes is remembered.</summary>
    private void NotePick(GameState live)
    {
        if (live.Picks is { } items && live.Position is Vec3 me && Takes(items, me, PickSure, JustPicked(live.Time)) is { } taken)
            (_pickedLast, _pickedLastAt) = (taken.Id, live.Time);
    }
}
