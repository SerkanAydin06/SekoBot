using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>What the bars on screen show (0..1); null: the bar wasn't found.</summary>
/// <param name="Target">The selected mob's HP; 0 when no mob is selected (its bar isn't shown).</param>
/// <param name="HpNow">The HP written over the bar ("2/1196": 2), when read; <paramref name="HpMost"/> the most.</param>
internal readonly record struct BarReading(double? Hp, double? Mp, double Target, Rectangle? HpArea, Rectangle? MpArea, Rectangle? TargetArea,
    int? HpNow = null, int? HpMost = null);

/// <summary>
/// Reads the character's HP and MP and the selected mob's HP from the picture alone (no memory): the game's bars are
/// found by their colours wherever they sit, at any window size.
/// <list type="bullet">
/// <item>HP (bottom left): red is the HP the character has; teal after it the part a potion is still filling over
/// time (the user: "turkuaz olan pot kullanıldıktan sonra zamanla dolan kısım"), not HP yet; then the empty part,
/// dark maroon.</item>
/// <item>Orange right after the red: HP just lost (it slides down a moment later); not HP either.</item>
/// <item>MP (under it): blue, the empty part dark navy.</item>
/// <item>The selected mob (top middle): red, the empty part dark maroon; not shown with nothing selected.</item>
/// </list>
/// The bar is found by all its colours together; how full it is, by where its full colour (red / blue) ends. The
/// numbers written over it ("304/836") aren't the full colour, but never stand past its end either.
/// </summary>
internal static class ScreenBars
{
    /// <summary><see cref="Kind.MpOnly"/>: MP's own colours only (not the HP bar's maroon / orange / teal), to find
    /// where the bars are.</summary>
    private enum Kind { Hp, Mp, Target, MpOnly }

    public static BarReading Read(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return new(null, null, 0, null, null, null);
        // Only the game's bottom panel (the bars at ~958–992 of 1000): the ground over it is never looked at (on a
        // bridge the water's blue was taken for the MP bar, the HP looked for over it: read 0).
        var own = new Rectangle(0, (int)(h * 0.945), (int)(w * 0.40), h - (int)(h * 0.945));
        var top = new Rectangle((int)(w * 0.25), 0, (int)(w * 0.50), (int)(h * 0.20));
        // HP lies right over MP: looked for there first (a red banner over the bars, "HAPPY HOUR", was taken for the
        // HP bar: full all the time, no potion drunk); MP not found: anywhere in the corner.
        var mpFirst = Find(frame, own, Kind.MpOnly);
        // (Over MP by its own height and a bit: MP found a few rows short once, HP only half in the strip, the banner taken.)
        int over = Math.Max(h / 25, 3 * (mpFirst?.Area.Height ?? 0));
        var hp = mpFirst is { Area: var m }
            ? Find(frame, Rectangle.FromLTRB(Math.Max(own.Left, m.Left - h / 50), Math.Max(own.Top, m.Top - over), own.Right, Math.Min(own.Bottom, m.Top + 2)), Kind.Hp)
            : Find(frame, own, Kind.Hp);
        // MP lies right under HP, as wide (the blue ring of the badge left of them is no part of it).
        var mp = Find(frame, hp is { Area: var a } ? Rectangle.FromLTRB(Math.Max(0, a.Left - 2), a.Bottom, Math.Min(w, a.Right + 2), own.Bottom) : own, Kind.Mp);
        var target = Find(frame, top, Kind.Target);
        // The numbers written over the bar, where read: exact ("537/876"; dead "0/836" though the bar looks full).
        // Else dead by the screen painted red (the bar's empty part red too): its HP is none.
        int? hpNow = null, hpMost = null;
        if (hp is { } bar)
        {
            bool tinted = ScreenDeath.Tinted(frame);
            if (ScreenNumbers.Read(frame, bar.Area, tinted) is var (now, most))
            {
                hp = bar with { Fill = (double)now / most };
                (hpNow, hpMost) = (now, most);
            }
            else if (tinted)
                hp = bar with { Fill = 0 };
        }
        return new(hp?.Fill, mp?.Fill, target?.Fill ?? 0, hp?.Area, mp?.Area, target?.Area, hpNow, hpMost);
    }

    /// <summary>1: the bar's full colour; 2: its other colours (being filled, empty); 0: neither (text, frame, ground).</summary>
    private static int Classify(Kind kind, byte r, byte g, byte b) => kind switch
    {
        Kind.Hp => Red(r, g, b) ? 1 : Teal(r, g, b) || Maroon(r, g, b) || Orange(r, g, b) ? 2 : 0,
        Kind.Mp => b >= 90 && r * 100 <= b * 15 && g * 100 >= b * 30 && g * 100 <= b * 90 ? 1
            : r is >= 8 and <= 40 && b <= 75 && b >= r + 15 && g >= r && g < b || Maroon(r, g, b) || Orange(r, g, b)
              || r is >= 40 and <= 140 && g >= 150 && b >= 160 ? 2 : 0, // the last: its numbers (light blue)
        Kind.MpOnly => b >= 90 && r * 100 <= b * 15 && g * 100 >= b * 30 && g * 100 <= b * 90 ? 1
            : r is >= 8 and <= 40 && b <= 75 && b >= r + 15 && g >= r && g < b
              || r is >= 40 and <= 140 && g >= 150 && b >= 160 ? 2 : 0,
        _ => Red(r, g, b) ? 1 : Maroon(r, g, b) || Orange(r, g, b) ? 2 : 0,
    };

    /// <summary>Just lost (and the numbers written over the bar, yellow): part of the bar, not of the fill.</summary>
    private static bool Orange(byte r, byte g, byte b) => r >= 100 && g * 4 >= r && g * 100 <= r * 95 && b * 3 < g;

    private static bool Red(byte r, byte g, byte b) => r >= 45 && g * 5 < r && b * 5 < r;

    /// <summary>HP a potion is still filling.</summary>
    private static bool Teal(byte r, byte g, byte b) => r <= 12 && g >= 40 && b * 10 >= g * 6 && b <= g + 4;

    /// <summary>A bar's empty part (dark maroon).</summary>
    private static bool Maroon(byte r, byte g, byte b) =>
        r is >= 35 and <= 80 && g >= 10 && r * 10 >= g * 15 && r * 10 >= b * 15 && Math.Abs(g - b) <= 14;

    /// <summary>The bar of this kind in the area, and how full it is.</summary>
    private static (Rectangle Area, double Fill)? Find(Frame frame, Rectangle area, Kind kind)
    {
        int w = frame.Width;
        int minRun = Math.Max(40, w / 22);          // a bar is long (1558 wide: 70 px)
        // Small gaps only (the numbers' dark outlines): the numbers themselves count as the bar's, and the badge or
        // the orb beside a bar lies further off.
        int gapMost = Math.Max(5, frame.Height / 125);
        var data = frame.Data;
        // Each row: the longest stretch of the bar's two colours (small gaps allowed).
        var rows = new List<(int Y, int Left, int Right)>();
        for (int y = area.Top; y < area.Bottom; y++)
        {
            int row = y * frame.Stride, bestL = 0, bestR = -1;
            int start = -1, last = -1, hits = 0;
            for (int x = area.Left; x < area.Right; x++)
            {
                int i = row + x * 4;
                if (Classify(kind, data[i + 2], data[i + 1], data[i]) != 0)
                {
                    if (start < 0 || x - last > gapMost)
                    {
                        start = x;
                        hits = 0;
                    }
                    last = x;
                    hits++;
                    if (last - start > bestR - bestL && hits * 10 >= (last - start + 1) * 6)
                        (bestL, bestR) = (start, last);
                }
            }
            if (bestR - bestL + 1 >= minRun)
                rows.Add((y, bestL, bestR));
        }
        if (rows.Count == 0)
            return null;
        // The bar: the heaviest band of such rows lying over each other (a bar is a few px to ~20 px tall). A row or
        // two cut short by the numbers written over it ("1623/1623": their dark outlines) don't split it; a band too
        // thin or too tall to be a bar (the chat box's lower edge, 3 rows over the bars) is never taken for it.
        int fewest = Math.Max(4, frame.Height / 220), most = Math.Max(30, frame.Height / 30);
        bool Fits(List<(int Y, int Left, int Right)> b) =>
            b.Count >= fewest && b[^1].Y - b[0].Y + 1 <= most;
        List<(int Y, int Left, int Right)> best = [], band = [];
        foreach (var r in rows)
        {
            if (band.Count > 0 && (r.Y > band[^1].Y + 3 || Math.Abs(r.Left - band[^1].Left) > gapMost * 2 && Math.Abs(r.Right - band[^1].Right) > gapMost * 2))
            {
                if (Fits(band) && Weight(band) > Weight(best))
                    best = band;
                band = [];
            }
            band.Add(r);
        }
        if (Fits(band) && Weight(band) > Weight(best))
            best = band;
        // At least 4 rows (1000 tall): the thin EXP line over the skill bar is no bar to read.
        if (best.Count == 0)
            return null;
        // The rows' middle ends (a rounded end or the frame's shading cuts a row or two short).
        int left = best.Select(r => r.Left).OrderBy(v => v).ElementAt(best.Count / 2);
        int right = best.Select(r => r.Right).OrderBy(v => v).ElementAt(best.Count / 2);
        if (right - left + 1 < minRun)
            return null;
        var rect = Rectangle.FromLTRB(left, best[0].Y, right + 1, best[^1].Y + 1);
        // How full: where the full colour ends (the last column with it in a third of the rows).
        int width = rect.Width, need = Math.Max(1, rect.Height / 3), end = 0;
        for (int x = width - 1; x >= 0 && end == 0; x--)
        {
            int full = 0;
            for (int y = rect.Top; y < rect.Bottom; y++)
            {
                int i = y * frame.Stride + (rect.Left + x) * 4;
                if (Classify(kind, data[i + 2], data[i + 1], data[i]) == 1)
                    full++;
            }
            if (full >= need)
                end = x + 1;
        }
        return (rect, (double)end / width);
    }

    private static int Weight(List<(int Y, int Left, int Right)> band) => band.Sum(r => r.Right - r.Left + 1);

    /// <summary>
    /// The screen blurred and darkened by a window of the game (the throw question, a shop, the Esc menu): the bars'
    /// corner then reads as an empty or low bar (taken for being hit, even for dead). Its writing and edges are sharp
    /// on a clear screen (seen: ~47 of change between neighbouring pixels), all but gone under the blur (~2).
    /// </summary>
    public static bool Blurred(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 200 || h < 150)
            return false;
        int x1 = (int)(w * 0.24), y0 = (int)(h * 0.955), y1 = h - 1;
        var d = frame.Data;
        double sum = 0;
        int n = 0;
        for (int y = y0; y < y1; y++)
        {
            int row = y * frame.Stride;
            for (int x = 0; x < x1 - 1; x++)
            {
                int i = row + x * 4;
                int g = d[i] + d[i + 1] + d[i + 2];
                int right = d[i + 4] + d[i + 5] + d[i + 6];
                int below = d[i + frame.Stride] + d[i + frame.Stride + 1] + d[i + frame.Stride + 2];
                sum += Math.Abs(g - right) + Math.Abs(g - below);
                n++;
            }
        }
        return n > 0 && sum / n / 3 < BlurSharp;
    }

    /// <summary>Under this much change between neighbouring pixels the bars' corner is blurred.</summary>
    internal const double BlurSharp = 10;
}
