using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The price in a shop item's box ("Satış Fiyatı:3,988,888 Yang", orange) read by the digits' shapes (2026-12-12:
/// Windows' text reader lost the first digit glued to "Fiyatı:" or took 9 for 8: wrong prices). The row's orange
/// split into letters (columns without orange between them); a letter as tall as the digits is matched with the
/// digits' pictures (learnt from the game's boxes, 8 × 12), a short one low on the line is the comma, two dots one
/// over the other the colon. The number is what follows the colon (else the last number in the row), its groups of
/// three checked: an unsure digit gives no price rather than a wrong one.
/// </summary>
internal static class ScreenPrice
{
    private const int TW = 8, TH = 12;
    private static readonly int[][] Digits =
    [
        [3,45,135,154,153,128,40,2,46,171,159,120,127,174,161,32,157,182,61,0,0,108,193,102,195,157,0,0,0,49,179,161,206,153,0,0,0,21,169,178,207,151,0,0,0,19,169,182,205,150,0,0,0,20,170,183,202,152,0,0,0,23,172,179,196,159,0,0,0,50,182,162,164,183,60,0,0,102,189,104,48,174,173,136,140,178,157,33,3,51,159,178,175,147,45,2],
        [127,143,172,190,197,183,142,119,107,126,163,198,225,223,186,164,11,27,65,124,194,225,195,177,6,19,52,108,180,215,193,180,5,20,53,112,183,215,193,179,5,21,58,117,186,215,191,176,5,21,57,115,184,213,190,176,5,20,56,113,179,208,186,173,5,20,53,107,169,198,177,165,6,19,51,104,168,198,178,165,7,20,52,110,179,208,183,167,6,16,40,82,133,155,135,123],
        [12,97,157,168,158,134,72,8,123,196,156,128,133,162,175,83,157,149,39,0,0,86,195,145,71,38,0,0,0,74,188,151,0,0,0,0,16,96,184,108,0,0,0,0,75,151,127,49,0,0,0,45,151,161,55,3,0,0,59,140,163,87,12,0,0,49,155,176,88,17,0,0,68,162,207,113,15,0,0,0,160,226,202,141,97,78,69,36,156,210,204,188,169,154,140,94],
        [43,159,157,158,168,138,15,0,173,194,131,108,170,196,149,17,141,91,0,0,0,163,187,103,57,0,0,0,0,143,185,112,0,0,17,49,79,181,160,39,0,0,63,147,223,222,112,0,0,0,40,81,146,209,124,7,0,0,0,0,23,133,191,106,45,0,0,0,0,80,226,187,139,69,0,0,0,138,224,165,166,178,131,116,157,185,168,28,18,128,154,167,169,134,17,0],
        [0,0,0,4,88,160,85,12,0,0,2,77,217,245,128,18,0,0,25,138,239,252,137,19,0,5,67,175,208,236,133,19,1,37,144,104,101,203,131,21,7,81,145,58,77,184,120,19,50,157,90,0,78,191,128,21,141,191,91,46,129,225,166,49,189,217,194,187,229,254,233,145,109,136,127,129,187,247,215,114,0,0,0,0,97,222,140,22,0,0,0,0,61,141,90,16],
        [117,192,209,199,171,145,109,16,168,228,157,127,117,97,75,11,173,214,34,0,0,0,0,0,180,223,75,56,56,26,3,0,184,238,186,187,190,126,56,10,158,198,132,113,149,185,164,55,66,74,14,2,34,144,213,136,4,3,0,0,0,76,212,185,50,12,0,0,0,62,207,187,135,115,17,0,0,138,222,146,132,171,109,92,123,182,183,55,13,90,120,131,142,122,36,4],
        [2,30,102,110,81,65,15,0,16,131,190,130,57,35,9,0,64,178,131,17,0,0,0,0,201,200,59,0,0,0,0,0,239,214,69,26,27,52,52,7,233,227,107,36,38,135,165,49,231,206,42,0,0,80,175,95,226,181,0,0,0,12,147,119,210,186,36,0,0,20,167,139,116,184,88,0,0,97,205,133,32,157,205,172,160,219,212,48,2,47,170,214,204,192,63,3],
        [111,166,184,181,182,229,231,134,90,110,115,114,119,203,248,128,0,0,0,0,15,158,192,27,0,0,0,9,84,146,72,7,0,0,0,53,165,114,16,0,0,0,8,103,196,68,0,0,0,0,29,126,137,35,0,0,0,0,45,139,77,6,0,0,0,7,78,150,58,0,0,0,0,22,128,169,58,0,0,0,0,25,133,151,44,0,0,0,0,25,109,75,4,0,0,0],
        [5,51,121,125,124,116,42,2,54,196,165,102,107,177,185,35,156,214,98,0,0,136,218,85,151,178,52,0,0,116,202,81,85,165,104,24,33,143,171,27,17,131,163,95,112,179,103,11,63,137,120,63,67,135,118,15,154,162,30,0,0,61,171,98,198,162,0,0,0,24,176,164,190,178,37,0,0,83,195,155,113,194,187,151,154,196,187,51,17,96,190,195,192,180,57,3],
        [11,73,164,178,173,134,51,5,91,192,168,135,145,183,161,48,196,196,47,0,1,102,206,88,218,177,0,0,0,79,202,143,215,172,0,0,0,66,192,158,186,172,14,0,0,83,215,168,85,152,78,46,52,141,242,171,7,58,72,68,63,130,227,162,0,3,14,18,13,100,217,139,0,0,0,0,11,120,210,88,7,60,89,104,140,173,148,43,10,88,138,156,155,96,25,4],
    ];
    private static readonly double[][] Norm = [.. Digits.Select(d => Normalise(d.Select(v => (double)v).ToArray()))];

    /// <summary>How orange a pixel is (0: not), as the box's price writing is.</summary>
    private static int Orange(Frame f, int x, int y)
    {
        int i = y * f.Stride + x * 4;
        int b = f.Data[i], g = f.Data[i + 1], r = f.Data[i + 2];
        return r - b >= 60 && g * 10 <= r * 9 ? Math.Clamp((r - b - 40) * 2, 0, 255) : 0;
    }

    private static double[] Normalise(double[] t)
    {
        double mean = t.Average(), norm = 0;
        var n = new double[t.Length];
        for (int i = 0; i < t.Length; i++)
        {
            n[i] = t[i] - mean;
            norm += n[i] * n[i];
        }
        norm = Math.Sqrt(norm);
        if (norm > 0)
            for (int i = 0; i < n.Length; i++)
                n[i] /= norm;
        return n;
    }

    /// <summary>The price in the row; null: not read surely.</summary>
    public static long? Read(Frame f, Rectangle row) => Number(Text(f, row));

    /// <summary>The row as the shapes say: digits, ',' ':' ' ', '?' for a digit not sure, '~' for any other letter.</summary>
    internal static string Text(Frame f, Rectangle row)
    {
        row.Intersect(new Rectangle(0, 0, f.Width, f.Height));
        int w = row.Width, h = row.Height;
        if (w < 10 || h < 6)
            return "";
        var v = new int[w, h];
        var col = new bool[w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if ((v[x, y] = Orange(f, row.X + x, row.Y + y)) >= 100)
                    col[x] = true;
        var glyphs = new List<(int L, int R, int T, int B)>();
        for (int x = 0, start = -1; x <= w; x++)
        {
            bool on = x < w && col[x];
            if (on && start < 0) start = x;
            else if (!on && start >= 0)
            {
                int t = h, b = -1;
                for (int y = 0; y < h; y++)
                    for (int xx = start; xx < x; xx++)
                        if (v[xx, y] >= 100) { t = Math.Min(t, y); b = Math.Max(b, y); }
                glyphs.Add((start, x - 1, t, b));
                start = -1;
            }
        }
        if (glyphs.Count == 0)
            return "";
        // The digits' (and capitals') height: the commonest among the tall letters.
        int tallest = glyphs.Max(g => g.B - g.T + 1);
        var tall = glyphs.Select(g => g.B - g.T + 1).Where(x => x >= tallest * 0.7).OrderBy(x => x).ToList();
        int cap = tall[tall.Count / 2];
        // The line the digits stand on: the commonest bottom of the cap-high letters.
        int baseline = glyphs.Where(g => Math.Abs(g.B - g.T + 1 - cap) <= 1).Select(g => g.B).GroupBy(b => b).MaxBy(gr => gr.Count())!.Key;
        double digitW = cap * 0.69;
        var sb = new StringBuilder();
        for (int k = 0; k < glyphs.Count; k++)
        {
            var g = glyphs[k];
            if (k > 0 && g.L - glyphs[k - 1].R - 1 >= cap * 0.4)
                sb.Append(' ');
            int gw = g.R - g.L + 1, gh = g.B - g.T + 1;
            if (gh <= cap * 0.4 && gw <= cap * 0.3 && g.B >= baseline - 1 && g.T >= baseline - cap * 0.4)
            {
                sb.Append(',');
                continue;
            }
            if (gw <= cap * 0.3 && Runs(v, g) == 2 && g.T >= baseline - cap * 0.9 && g.B <= baseline + 1)
            {
                sb.Append(':');
                continue;
            }
            if (Math.Abs(gh - cap) > Math.Max(1, cap * 0.12) || g.B > baseline + 1 || g.T < baseline - cap - 1)
            {
                sb.Append('~');
                continue;
            }
            // Two or more digits touching: split evenly.
            int parts = Math.Max(1, (int)Math.Round(gw / (digitW + 1)));
            if (gw < digitW * 0.55)
                parts = 1;
            for (int p = 0; p < parts; p++)
            {
                int l = g.L + gw * p / parts, r = g.L + gw * (p + 1) / parts - 1;
                sb.Append(Digit(v, l, r, g.T, g.B, cap));
            }
        }
        return sb.ToString();
    }

    /// <summary>Vertical runs of orange in the letter (the colon: two dots).</summary>
    private static int Runs(int[,] v, (int L, int R, int T, int B) g)
    {
        int runs = 0;
        bool was = false;
        for (int y = g.T; y <= g.B; y++)
        {
            bool on = false;
            for (int x = g.L; x <= g.R && !on; x++)
                on = v[x, y] >= 100;
            if (on && !was) runs++;
            was = on;
        }
        return runs;
    }

    /// <summary>The digit most like the letter's picture; '?' when none is like enough or two are nearly as like.
    /// A narrow letter is a 1 only (the 1 is far narrower than the other digits).</summary>
    private static char Digit(int[,] v, int l, int r, int t, int b, int cap)
    {
        int gw = r - l + 1, gh = b - t + 1;
        var pic = new double[TW * TH];
        // Bilinear: each picture cell from the letter's pixels round its place.
        for (int y = 0; y < TH; y++)
            for (int x = 0; x < TW; x++)
            {
                double sx = (x + 0.5) * gw / TW - 0.5, sy = (y + 0.5) * gh / TH - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(sx), 0, gw - 1), y0 = Math.Clamp((int)Math.Floor(sy), 0, gh - 1);
                int x1 = Math.Min(gw - 1, x0 + 1), y1 = Math.Min(gh - 1, y0 + 1);
                double fx = Math.Clamp(sx - x0, 0, 1), fy = Math.Clamp(sy - y0, 0, 1);
                pic[y * TW + x] = v[l + x0, t + y0] * (1 - fx) * (1 - fy) + v[l + x1, t + y0] * fx * (1 - fy)
                                  + v[l + x0, t + y1] * (1 - fx) * fy + v[l + x1, t + y1] * fx * fy;
            }
        var n = Normalise(pic);
        double best = -1, second = -1;
        int which = -1;
        for (int d = 0; d < 10; d++)
        {
            if (d != 1 && gw < cap * 0.45 || d == 1 && gw > cap * 0.5)
                continue;
            double s = 0;
            for (int i = 0; i < n.Length; i++)
                s += n[i] * Norm[d][i];
            if (s > best) { second = best; best = s; which = d; }
            else if (s > second) second = s;
        }
        // Sure: a close likeness, or a fair one far ahead of every other digit (a fading box's 5: 0,63 against 0,36).
        return which >= 0 && (best >= 0.72 && best - second >= 0.04 || best >= 0.6 && best - second >= 0.2) ? (char)('0' + which) : '?';
    }

    /// <summary>The price in the shapes' text: the number right after the colon (else the last number), its groups of
    /// three right ("3,988,888"); null: none or not sure.</summary>
    internal static long? Number(string text)
    {
        // A space inside the number is the 1's wide side ("1 4,444,444"), not a word's end.
        text = Regex.Replace(text, @"(?<=[\d,]) (?=[\d,])", "");
        var m = Regex.Match(text, @":(\d{1,3}(?:,\d{3})*)(?=[ ~]|$)");
        if (!m.Success)
        {
            // No colon seen (too faint, or joined to the "ı" before it): the last number standing apart, not next to
            // an unsure digit (a "?" before "2,500,000" may be the 1 of 12,500,000).
            // (The colon's lower dot alone looks like a comma: ",14,444,444".)
            var all = Regex.Matches(text, @"(?<![\d?])(?<!\d,),?(\d{1,3}(?:,\d{3})+|\d{2,3})(?=[ ~]|$)");
            if (all.Count == 0)
                return null;
            m = all[^1];
        }
        return long.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out long n) && n > 0 ? n : null;
    }
}
