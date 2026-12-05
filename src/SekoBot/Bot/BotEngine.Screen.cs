using SekoBot.Capture;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>Reading the game from the picture alone (being built): checked against memory first.</summary>
internal sealed partial class BotEngine
{
    /// <summary>How often the screen's bars are written beside memory's.</summary>
    private static readonly TimeSpan CompareEvery = TimeSpan.FromSeconds(15);
    /// <summary>Within this (5 %) a bar read off the screen counts as right.</summary>
    internal const double ScreenRight = 0.05;

    private TimeSpan _comparedAt = TimeSpan.FromDays(-1);
    private int _compared, _comparedRight;

    /// <summary>
    /// Every 15 s: the HP / MP / target bars read off the screen, written beside memory's (the user's test before the
    /// bot plays from the picture alone), with how many readings so far were right.
    /// </summary>
    private void CompareScreen(Frame frame, WorldSnapshot? world, TimeSpan now)
    {
        if (now - _comparedAt < CompareEvery || world?.Stats is not { MaxHp: > 0 } stats)
            return;
        _comparedAt = now;
        var bars = ScreenBars.Read(frame);
        double hp = stats.HpFraction, mp = stats.MaxMp > 0 ? (double)stats.Mp / stats.MaxMp : 0, target = world.TargetHp;
        bool right = Near(bars.Hp, hp) && Near(bars.Mp, mp) && Near(bars.Target, target);
        _compared++;
        if (right)
            _comparedRight++;
        _log($"👁 Ekrandan: can {Pct(bars.Hp)} (bellek {Pct(hp)}) · mana {Pct(bars.Mp)} (bellek {Pct(mp)}) · hedef {Pct(bars.Target)} (bellek {Pct(target)}) " +
             $"{(right ? "✓" : "⚠")} — şimdiye kadar {_comparedRight}/{_compared} doğru.");
    }

    private static bool Near(double? screen, double memory) => screen is double s && Math.Abs(s - memory) <= ScreenRight;

    private static string Pct(double? v) => v is double d ? $"%{d * 100:0}" : "bulunamadı";
}
