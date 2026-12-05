using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The numbers the game writes over the HP bar ("537/876"), read from the picture: yellow digits of a small pixel
/// font (8 rows high at a 1000 px screen), orange while the screen is painted red (dead). Exact where the bar's
/// colours aren't: dead the screen's red makes the empty bar look full, the numbers still say "0/836".
/// </summary>
internal static class ScreenNumbers
{
    /// <summary>The digits as the game draws them: 8 rows, 5 columns (right aligned).</summary>
    private static readonly (char Digit, string[] Rows)[] Font =
    [
        ('0', [".####", ".#..#", "##..#", "##..#", "##..#", "##..#", ".#..#", ".####"]),
        ('1', [".###.", "..##.", "..##.", "..##.", "..##.", "..##.", "..##.", ".####"]),
        ('2', [".####", "....#", "....#", "..###", ".###.", "##...", "##...", "#####"]),
        ('3', [".####", "....#", "....#", ".####", "....#", "....#", "....#", ".####"]),
        ('4', ["..##.", "..##.", "..#..", ".##.#", ".#..#", ".#..#", "#####", "....#"]),
        ('5', ["#####", "##...", "##...", "#####", "....#", "....#", "....#", ".####"]),
        ('6', [".####", ".#...", "##...", "#####", "##..#", "##..#", ".#..#", ".####"]),
        ('7', ["#####", "....#", "....#", "...##", "...#.", "..##.", "..#..", ".##.."]),
        ('8', [".####", ".#..#", ".#..#", ".####", ".#..#", "##..#", ".#..#", ".####"]),
        ('9', [".####", ".#..#", "##..#", ".#..#", ".####", "....#", "....#", ".####"]),
    ];

    private const int Rows = 8, Cols = 5;

    /// <summary>
    /// The writing's yellow (green ~0.85 of red, seen; ~0.65 on the red screen); not the bar's red, teal or blue,
    /// nor the orange glow where its full part ends.
    /// </summary>
    private static bool Ink(byte r, byte g, byte b, bool tinted) =>
        r >= 110 && b * 2 <= g && (tinted ? g * 2 >= r : g * 4 >= r * 3);

    /// <summary>The "now/most" written over the bar in <paramref name="bar"/> (null: not read for sure).</summary>
    public static (int Now, int Most)? Read(Frame frame, Rectangle bar, bool tinted = false)
    {
        var area = Rectangle.Intersect(Rectangle.Inflate(bar, 2, 4), new Rectangle(0, 0, frame.Width, frame.Height));
        if (area.Width < 10 || area.Height < 6)
            return null;
        var data = frame.Data;
        var ink = new bool[area.Width, area.Height];
        var counts = new int[area.Height];
        for (int y = 0; y < area.Height; y++)
        {
            int row = (area.Y + y) * frame.Stride;
            for (int x = 0; x < area.Width; x++)
            {
                int i = row + (area.X + x) * 4;
                if (Ink(data[i + 2], data[i + 1], data[i], tinted))
                {
                    ink[x, y] = true;
                    counts[y]++;
                }
            }
        }
        // The digits' rows: the 8 with the most writing (a glint over the bar has a row or two of it).
        int top = -1, most8 = 0;
        for (int y = 0; y + Rows <= area.Height; y++)
        {
            int sum = 0;
            for (int k = 0; k < Rows; k++)
                sum += counts[y + k];
            if (sum > most8)
                (top, most8) = (y, sum);
        }
        if (top < 0 || most8 < 20)
            return null;
        // The glyphs: runs of columns with writing (the slash leans into the digit after it).
        var text = new System.Text.StringBuilder();
        int cx = 0;
        while (cx < area.Width)
        {
            if (!Column(ink, cx, top))
            {
                cx++;
                continue;
            }
            int start = cx;
            while (cx < area.Width && Column(ink, cx, top))
                cx++;
            int width = cx - start;
            // The slash alone goes a row below the digits (its foot, at its left).
            bool slash = top + Rows < area.Height && Enumerable.Range(start, Math.Min(2, width)).Any(x => ink[x, top + Rows]);
            if (slash)
            {
                text.Append('/');
                if (width < 8)
                    continue; // the slash alone
                start = cx - Cols; // the digit it leans into: its last columns
            }
            if (width > 6 && !slash)
                return null; // two digits run together: not read
            char? digit = Digit(ink, start, cx, top);
            if (digit == null)
                return null;
            text.Append(digit.Value);
        }
        var parts = text.ToString().Split('/');
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0
            || !int.TryParse(parts[0], out int now) || !int.TryParse(parts[1], out int most) || most <= 0 || now > most)
            return null;
        return (now, most);
    }

    private static bool Column(bool[,] ink, int x, int top)
    {
        for (int y = top; y < Math.Min(ink.GetLength(1), top + Rows); y++)
            if (ink[x, y])
                return true;
        return false;
    }

    /// <summary>The digit in columns [x0, x1) (right aligned in 5), the nearest of the font if near enough.</summary>
    private static char? Digit(bool[,] ink, int x0, int x1, int top)
    {
        int h = ink.GetLength(1);
        char best = '?';
        int bestMiss = int.MaxValue;
        foreach (var (d, rows) in Font)
        {
            int miss = 0;
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                {
                    int x = x1 - Cols + c, y = top + r;
                    bool on = x >= x0 && x < x1 && y < h && ink[x, y];
                    if (on != (rows[r][c] == '#'))
                        miss++;
                }
            if (miss < bestMiss)
                (best, bestMiss) = (d, miss);
        }
        return bestMiss <= 3 ? best : null;
    }
}
