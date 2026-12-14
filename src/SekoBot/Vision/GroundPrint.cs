using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// The white writing of an item's name on the ground, as a picture (the user, 2026-12-14: "yerdeki itemleri daha iyi
/// okuyabilmenin bi yolu var mı … en pro en verimli şekilde ne gerekiyorsa yap"): the game writes the same name the same
/// way each time, so a name once read can be known again by its picture at once, without the text reader (slow; "+0"
/// read as "+O", a name half read). The pixels of the writing (light, grey-white) cut to the writing itself.
/// </summary>
internal sealed class GroundPrint
{
    public int Width { get; }
    public int Height { get; }
    /// <summary>The writing's pixels, row by row.</summary>
    public bool[] On { get; }
    /// <summary>How many pixels are writing.</summary>
    public int Ink { get; }

    public GroundPrint(int width, int height, bool[] on)
    {
        (Width, Height, On) = (width, height, on);
        Ink = on.Count(b => b);
    }

    /// <summary>Light enough (and grey-white enough) to be the writing.</summary>
    private const int Least = 150, Grey = 50, Dark = 70, Edge = 2;

    /// <summary>The writing in a name's box; null: too little of it (nothing written there, or under something).</summary>
    public static GroundPrint? Of(Frame frame, Rectangle label)
    {
        int x0 = Math.Max(0, label.X), y0 = Math.Max(0, label.Y);
        int x1 = Math.Min(frame.Width, label.Right), y1 = Math.Min(frame.Height, label.Bottom);
        if (x1 - x0 < 4 || y1 - y0 < 4)
            return null;
        var data = frame.Data;
        int left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
        int Most(int x, int y)
        {
            int i = y * frame.Stride + x * 4;
            return Math.Max(data[i + 2], Math.Max(data[i + 1], data[i]));
        }
        // The writing: light grey-white with the black edge the game draws round each letter right by it (the light
        // stones of the ground seen through the box have none).
        bool Lit(int x, int y)
        {
            int i = y * frame.Stride + x * 4;
            int b = data[i], g = data[i + 1], r = data[i + 2];
            int most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b));
            if (most < Least || most - least > Grey)
                return false;
            for (int dy = -Edge; dy <= Edge; dy++)
                for (int dx = -Edge; dx <= Edge; dx++)
                {
                    int ex = x + dx, ey = y + dy;
                    if (ex >= x0 && ey >= y0 && ex < x1 && ey < y1 && Most(ex, ey) <= Dark)
                        return true;
                }
            return false;
        }
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (Lit(x, y))
                    (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
        if (right < 0 || right - left < 4 || bottom - top < 3)
            return null;
        int w = right - left + 1, h = bottom - top + 1;
        var on = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                on[y * w + x] = Lit(left + x, top + y);
        var print = new GroundPrint(w, h, on);
        return print.Ink >= 12 ? print : null;
    }

    private bool At(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && On[y * Width + x];

    /// <summary>
    /// How unlike another print this one is, at the best of a few small shifts: the share of pixels that differ
    /// (0 the same), and the most differing pixels in any stretch about a letter wide (one letter or digit apart:
    /// "+0" / "+1"). Null: not the same size (not the same name).
    /// </summary>
    public (double Share, int Letter)? Unlike(GroundPrint other, int sizeSlack = 2)
    {
        if (Math.Abs(Width - other.Width) > sizeSlack || Math.Abs(Height - other.Height) > 1)
            return null;
        int w = Math.Max(Width, other.Width), h = Math.Max(Height, other.Height);
        int span = Math.Max(3, h * 2 / 3);
        (double Share, int Letter)? best = null;
        var columns = new int[w + 2];
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                int differ = 0;
                Array.Clear(columns);
                for (int y = -1; y <= h; y++)
                    for (int x = -2; x <= w; x++)
                        if (At(x, y) != other.At(x + dx, y + dy))
                        {
                            differ++;
                            columns[Math.Clamp(x + 1, 0, w + 1)]++;
                        }
                int letter = 0, run = 0;
                for (int x = 0; x < columns.Length; x++)
                {
                    run += columns[x] - (x >= span ? columns[x - span] : 0);
                    letter = Math.Max(letter, run);
                }
                double share = differ / (double)Math.Max(1, Math.Max(Ink, other.Ink));
                if (best is not { } b || share < b.Share)
                    best = (share, letter);
            }
        return best;
    }

    /// <summary>
    /// Whether this writing is a name's whole writing <paramref name="whole"/> with part of it hidden (the user,
    /// 2026-12-14: "yarısı örtülü adı tanıma"; seen: an owner's green name over the lower half of "Geniş kılıç+1", never
    /// read): as wide (the ends seen: no shorter name taken for a longer one), at a place where it adds next to nothing
    /// (a hiding thing takes pixels away, adds none), something hidden, every letter's stretch still partly seen (a
    /// hidden "+0" not taken for "+1"), no stretch with more than a few pixels of its own (another digit). The pixels
    /// hidden (share of the whole's in the rows seen); null: not so.
    /// </summary>
    public double? PartOf(GroundPrint whole)
    {
        if (Math.Abs(Width - whole.Width) > 2 || Height > whole.Height + 1 || Height * 2 < whole.Height || Ink * 100 < whole.Ink * 40)
            return null;
        int span = Math.Max(3, whole.Height * 2 / 3);
        double? best = null;
        int w = whole.Width;
        var extra = new int[w + 6];
        var have = new int[w + 6];
        var seen = new int[w + 6];
        for (int dy = -1; dy <= whole.Height - Height + 1; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                Array.Clear(extra);
                Array.Clear(have);
                Array.Clear(seen);
                int added = 0, hidden = 0, rowsInk = 0;
                // My pixels on the whole: none where it has none.
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++)
                        if (On[y * Width + x] && !whole.At(x + dx, y + dy))
                        {
                            added++;
                            extra[Math.Clamp(x + dx + 2, 0, w + 5)]++;
                        }
                // The whole's pixels in the rows I cover: how many hidden, letter by letter.
                for (int y = Math.Max(0, dy); y < Math.Min(whole.Height, dy + Height); y++)
                    for (int x = 0; x < w; x++)
                        if (whole.On[y * w + x])
                        {
                            rowsInk++;
                            have[x + 2]++;
                            if (At(x - dx, y - dy))
                                seen[x + 2]++;
                            else
                                hidden++;
                        }
                if (rowsInk == 0 || added > Ink * 0.06)
                    continue;
                double hiddenShare = hidden / (double)rowsInk + (whole.Ink - rowsInk) / (double)whole.Ink;
                if (hiddenShare < 0.12)
                    continue;
                bool fine = true;
                int runExtra = 0, runHave = 0, runSeen = 0;
                for (int x = 0; x < extra.Length && fine; x++)
                {
                    runExtra += extra[x] - (x >= span ? extra[x - span] : 0);
                    runHave += have[x] - (x >= span ? have[x - span] : 0);
                    runSeen += seen[x] - (x >= span ? seen[x - span] : 0);
                    // A stretch a letter wide: of its own at most a few pixels; of the whole's, a part seen.
                    fine = runExtra <= 3 && (runHave < 4 || runSeen * 10 >= runHave * 3);
                }
                if (fine && (best is not { } b || hiddenShare < b))
                    best = hiddenShare;
            }
        return best;
    }

    /// <summary>The pixels written as text (kept in a file).</summary>
    public string Bits()
    {
        var bytes = new byte[(On.Length + 7) / 8];
        for (int i = 0; i < On.Length; i++)
            if (On[i])
                bytes[i / 8] |= (byte)(1 << (i % 8));
        return Convert.ToBase64String(bytes);
    }

    public static GroundPrint? FromBits(int width, int height, string bits)
    {
        try
        {
            var bytes = Convert.FromBase64String(bits);
            if (width <= 0 || height <= 0 || bytes.Length * 8 < width * height)
                return null;
            var on = new bool[width * height];
            for (int i = 0; i < on.Length; i++)
                on[i] = (bytes[i / 8] & (1 << (i % 8))) != 0;
            return new GroundPrint(width, height, on);
        }
        catch (FormatException) { return null; }
    }
}
