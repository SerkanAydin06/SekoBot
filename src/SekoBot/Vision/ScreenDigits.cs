using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The white numbers of the game's windows (the character window's "9  22,779  15,237"): a small pixel font, 11 rows
/// high at a 1000 px screen, the digits 7 columns wide (the 1: 4), a comma between thousands. Read by the shapes of
/// the digits (Windows' text reader leaves a lone digit out).
/// </summary>
internal static class ScreenDigits
{
    private static readonly (char Digit, string[] Rows)[] Font =
    [
        ('0', ["..###..", ".#...#.", "##...##", "#.....#", "#.....#", "#.....#", "#.....#", "#.....#", "##...##", ".#...#.", "..###.."]),
        ('1', ["..##", ".###", "#.##", "..##", "..##", "..##", "..##", "..##", "..##", "..##", "..##"]),
        ('2', [".####..", "##..##.", ".....#.", ".....#.", ".....#.", "....#..", "...#...", "..#....", ".#.....", "##.....", "#######"]),
        ('3', [".####..", "....##.", ".....#.", ".....#.", "....##.", "..###..", "....##.", ".....##", ".....##", "#....#.", "#####.."]),
        ('4', ["....##.", "...###.", "..##.#.", "..#..#.", ".#...#.", ".#...#.", "#....#.", "#######", ".....#.", ".....#.", ".....#."]),
        ('5', [".#####.", ".#.....", ".#.....", ".#.....", ".####..", "....##.", ".....##", ".....##", ".....##", "....##.", "#####.."]),
        ('6', ["...###.", "..##...", ".##....", ".#.....", "######.", "##...##", "##....#", "##....#", "##....#", ".##..##", "..####."]),
        ('7', ["#######", ".....##", ".....#.", "....#..", "....#..", "...#...", "...#...", "..##...", "..#....", "..#....", "..#...."]),
        ('8', ["..####.", ".#...#.", "##...##", "##...##", ".##..#.", ".####..", "##...##", "#.....#", "#.....#", "##...##", ".#####."]),
        ('9', [".####..", ".#..##.", "#....##", "#....##", "#.....#", "##...##", ".######", ".....#.", "....##.", "...##..", "####..."]),
    ];
    private const int GlyphRows = 11;

    /// <summary>The numbers written in a piece of the screen (at a 1000 px screen), left to right.</summary>
    public static List<long> Read(Frame frame, Rectangle at, int least = 110)
    {
        double s = frame.Height / 1000.0;
        int x0 = (int)Math.Round(at.X * s), y0 = (int)Math.Round(at.Y * s);
        int w = Math.Min(frame.Width - x0, (int)Math.Round(at.Width * s)), h = Math.Min(frame.Height - y0, (int)Math.Round(at.Height * s));
        var numbers = new List<long>();
        if (w <= 0 || h <= 0)
            return numbers;
        var lit = new bool[h, w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y0 + y) * frame.Stride + (x0 + x) * 4;
                lit[y, x] = Math.Max(frame.Data[i], Math.Max(frame.Data[i + 1], frame.Data[i + 2])) >= least;
            }
        int tall = (int)Math.Round(GlyphRows * s), gap = Math.Max(5, (int)Math.Round(8 * s));
        string digits = "";
        int lastEnd = -1000;
        bool comma = false;
        for (int x = 0; x < w;)
        {
            if (!Column(lit, x, h))
            {
                x++;
                continue;
            }
            int start = x;
            while (x < w && Column(lit, x, h))
                x++;
            int top = h, bottom = -1;
            for (int y = 0; y < h; y++)
                for (int c = start; c < x; c++)
                    if (lit[y, c])
                    {
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                    }
            if (bottom - top + 1 < tall * 0.7)
            {
                comma = digits.Length > 0; // a comma
                continue;
            }
            // A comma between: the same number, the gap wider after a narrow 1 ("1,198,015" read as 1 and 198015,
            // 2026-12-12: the character window not read at all once the EXP needed passed a million).
            if (start - lastEnd > gap && digits.Length > 0 && !(comma && start - lastEnd <= gap * 2))
            {
                numbers.Add(long.Parse(digits));
                digits = "";
            }
            comma = false;
            lastEnd = x;
            if (Match(lit, start, x, top, bottom) is char d)
                digits += d;
        }
        if (digits.Length > 0 && digits.Length < 16)
            numbers.Add(long.Parse(digits));
        return numbers;
    }

    private static bool Column(bool[,] lit, int x, int h)
    {
        for (int y = 0; y < h; y++)
            if (lit[y, x])
                return true;
        return false;
    }

    private static char? Match(bool[,] lit, int x0, int x1, int top, int bottom)
    {
        int gw = x1 - x0, gh = bottom - top + 1;
        char? best = null;
        double bestMiss = double.MaxValue;
        foreach (var (digit, rows) in Font)
        {
            int tw = rows[0].Length;
            // The 1 is narrow, the others wide: not compared across.
            if (tw <= 4 != gw <= gh * 0.45)
                continue;
            int miss = 0;
            for (int r = 0; r < GlyphRows; r++)
                for (int c = 0; c < tw; c++)
                {
                    int y = top + r * gh / GlyphRows, x = x0 + c * gw / tw;
                    if (lit[y, x] != (rows[r][c] == '#'))
                        miss++;
                }
            double share = miss / (double)(tw * GlyphRows);
            if (share < bestMiss)
                (best, bestMiss) = (digit, share);
        }
        return bestMiss <= 0.2 ? best : null;
    }
}
