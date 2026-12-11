using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Metin stones (the setting "Metin taşları"; the user, 2026-12-10: "metin taşına öncelik ver; onu bulunca kırana kadar
/// onu kessin"). "Önce onlara git": a stone seen in the farm area is gone to before any mob, no group gathered meanwhile,
/// and hit till it breaks (mobs hitting meanwhile don't take the bot off it). "Atla": never gone to. "Normal mob gibi":
/// as any mob.
/// </summary>
internal sealed partial class VisionBrain
{
    /// <summary>The stone to break now (the nearest one to go to), null: none.</summary>
    private Point? _metin;
    /// <summary>The mob gone to now is a Metin stone.</summary>
    private bool _goalMetin;
    /// <summary>A stone's bar is given up only after this long without going down (it has much HP).</summary>
    internal static readonly TimeSpan MetinGiveUp = TimeSpan.FromSeconds(20);
    /// <summary>A stone is walked to this long before it is left a while (the way to it longer than to a mob, mobs round).</summary>
    internal static readonly TimeSpan MetinReachMost = TimeSpan.FromSeconds(30);

    /// <summary>Breaking a Metin stone now (no group gathered meanwhile).</summary>
    private bool OnMetin => _metin != null || _goalMetin && _goal != null;

    /// <summary>"Atla": the stones taken out of what is seen (never gone to, never counted as mobs).</summary>
    private static VisionView WithoutMetins(VisionView view, BotProfile p) =>
        p.Metins == MetinMode.Skip && view.Mobs.Any(m => m.Metin) ? view with { Mobs = [.. view.Mobs.Where(m => !m.Metin)] } : view;

    /// <summary>The stone to go to: in the farm area (or at hand), not given up lately, not past a spot kept off.</summary>
    private Point? FirstMetin(VisionView view, BotProfile p, bool hit)
    {
        if (p.Metins != MetinMode.Prefer || _trip != null || _returning)
            return null;
        int h = view.State.Height;
        var me = Feet(view.State);
        return view.Mobs.Where(m => m.Metin).Select(m => m.Body)
            .Where(b => !_triedMobs.Any(t => Distance(t.Spot, b) <= h * 0.05)
                        && (hit && Distance(b, me) <= h * 0.25 || InArea(b, view, p) && !TowardsBad(b, view)))
            .OrderBy(b => Distance(b, me)).Cast<Point?>().FirstOrDefault();
    }

    private TimeSpan _metinWhyAt = TimeSpan.FromDays(-1);

    /// <summary>A stone seen but not gone to: why, in the log (a minute apart; 2026-12-11 07:34 seen thrice, the reason unknown).</summary>
    private void WhyNoMetin(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (p.Metins != MetinMode.Prefer || now - _metinWhyAt < TimeSpan.FromMinutes(1)
            || view.Mobs.Where(m => m.Metin).Select(m => m.Body).Cast<Point?>().FirstOrDefault() is not { } b)
            return;
        _metinWhyAt = now;
        int h = view.State.Height;
        string why = _trip != null ? "yoldayken" : _returning ? "farm alanına dönerken"
            : _triedMobs.Any(t => Distance(t.Spot, b) <= h * 0.05) ? "az önce bırakılmıştı"
            : !InArea(b, view, p) ? "farm alanının dışında"
            : TowardsBad(b, view) ? "takılma noktası yönünde" : "başka sebeple";
        actions.Add(new NoteAction($"🪨 Metin taşına gidilmiyor: {why}."));
    }

    /// <summary>A stone seen: gathering stopped (the mobs round the character are fought where they are).</summary>
    private void MetinFirst(VisionView view, TimeSpan now, BotProfile p, bool hit, List<BotAction> actions)
    {
        _metin = FirstMetin(view, p, hit);
        if (_metin == null)
        {
            WhyNoMetin(view, now, p, actions);
            return;
        }
        if (_pull == PullState.Pulling)
        {
            _pull = PullState.Off;
            _goal = null;
            _nearSince = null;
        }
    }
}
