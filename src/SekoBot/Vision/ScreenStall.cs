using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using SekoBot.Capture;
using Windows.Graphics.Imaging;

namespace SekoBot.Vision;

/// <summary>One item of a player's shop as its box tells it (the box shown with the pointer over it).</summary>
internal sealed record ShopItemRead(string Name, long Price, int Count, string Bonuses);

/// <summary>
/// A player's shop window ("Dükkan") as the game shows it (2026-12-12, the market of Yakamoz): in the middle of the
/// screen, two grids of 9 × 5 slots side by side, the owner ("Lv.51 Name") under the left one. Nothing about an item is
/// written in the window: its box (name, bonuses, "Satış Fiyatı: 124,999,999 Yang") shows only with the pointer over it,
/// found as what changed against the screen with the pointer away.
/// </summary>
internal static class ScreenStall
{
    internal const int Columns = 9, Rows = 5, Slots = 2 * Columns * Rows;
    /// <summary>The grids' top left corners from the screen's middle, at a 1000 px high screen.</summary>
    private const double LeftX = -374, RightX = 13, TopY = -128, Pitch = 38.6;
    /// <summary>The owner's "Lv.51 Name" from the screen's middle.</summary>
    private static readonly Rectangle OwnerBox = new(-324, 103, 170, 30);

    private static double Scale(int height) => height / 1000.0;

    /// <summary>A slot (0..89: the left grid's rows first, then the right one's) on the screen.</summary>
    internal static Rectangle Slot(int width, int height, int index)
    {
        double s = Scale(height);
        int grid = index / (Columns * Rows), at = index % (Columns * Rows), row = at / Columns, column = at % Columns;
        double x = width / 2.0 + ((grid == 0 ? LeftX : RightX) + column * Pitch) * s, y = height / 2.0 + (TopY + row * Pitch) * s;
        return new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(Pitch * s), (int)Math.Round(Pitch * s));
    }

    private static int Light(Frame f, int x, int y)
    {
        int i = y * f.Stride + x * 4;
        return Math.Max(f.Data[i], Math.Max(f.Data[i + 1], f.Data[i + 2]));
    }

    /// <summary>The share (0–1) of the window's own dark just above both grids: near 1 with the window open, whatever its size.</summary>
    public static double Dark(Frame f)
    {
        double s = Scale(f.Height);
        int y = (int)Math.Round(f.Height / 2.0 + TopY * s) - 4, dark = 0, n = 0;
        if (f.Width < 400 || y < 0)
            return 0;
        foreach (double gx in new[] { LeftX, RightX })
        {
            int x0 = Math.Max(0, (int)Math.Round(f.Width / 2.0 + gx * s)), x1 = Math.Min(f.Width, (int)Math.Round(f.Width / 2.0 + (gx + Columns * Pitch) * s));
            for (int x = x0; x < x1; x++, n++)
                if (Light(f, x, y) <= 40)
                    dark++;
        }
        return n == 0 ? 0 : (double)dark / n;
    }

    /// <summary>The window seen before is no longer drawn. Not seen for sure before (a dark place, another look): not told.</summary>
    internal static bool Gone(double before, double now) => before >= 0.8 && now <= 0.4;

    /// <summary>The shop window is open: both grids' top edges are thin light lines on the window's dark (seen ~41 on ~24).</summary>
    public static bool Open(Frame f)
    {
        if (f.Width < 400 || f.Height < 300)
            return false;
        double s = Scale(f.Height);
        foreach (double gx in new[] { LeftX, RightX })
        {
            int x0 = (int)Math.Round(f.Width / 2.0 + gx * s), x1 = (int)Math.Round(f.Width / 2.0 + (gx + Columns * Pitch) * s);
            int y = (int)Math.Round(f.Height / 2.0 + TopY * s);
            if (x0 < 0 || x1 >= f.Width || y < 6 || y + 2 >= f.Height)
                return false;
            int line = 0, dark = 0, n = 0;
            for (int x = x0 + 3; x < x1 - 3; x++, n++)
            {
                if (Enumerable.Range(0, 3).Select(d => Light(f, x, y + d)).Max() is >= 33 and <= 80)
                    line++;
                if (Light(f, x, y - 4) <= 34)
                    dark++;
            }
            if (line < n * 8 / 10 || dark < n * 8 / 10)
                return false;
        }
        return true;
    }

    /// <summary>Something lies in the slot: its middle not the slot's even dark.</summary>
    public static bool Filled(Frame f, int index)
    {
        var r = Slot(f.Width, f.Height, index);
        int inset = Math.Max(3, r.Width / 6), lit = 0, n = 0;
        for (int y = r.Top + inset; y < r.Bottom - inset; y++)
            for (int x = r.Left + inset; x < r.Right - inset; x++, n++)
                if (Light(f, x, y) >= 60)
                    lit++;
        return n > 0 && lit * 100 >= n * 6;
    }

    /// <summary>The item box: where the screen with the pointer over a slot differs from the one with the pointer away
    /// (the biggest cluster of changed rows, then of columns in it; only what turned dark is counted (the box is dark; the
    /// world behind moves); where the box lies over the shop window, dark too, short gaps are bridged). Null: no box.</summary>
    public static Rectangle? Box(Frame before, Frame after)
    {
        if (before.Width != after.Width || before.Height != after.Height)
            return null;
        int w = after.Width, h = after.Height;
        var rows = new int[h];
        var changed = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * after.Stride + x * 4;
                int d = Math.Abs(after.Data[i] - before.Data[i]) + Math.Abs(after.Data[i + 1] - before.Data[i + 1]) + Math.Abs(after.Data[i + 2] - before.Data[i + 2]);
                // Turned dark: the box's own dark (the world behind moves too: only what it covers counts).
                if (d >= 60 && Math.Max(after.Data[i], Math.Max(after.Data[i + 1], after.Data[i + 2])) <= 45)
                {
                    changed[y * w + x] = true;
                    rows[y]++;
                }
            }
        int gap = Math.Max(8, h / 25), least = Math.Max(4, h / 125);
        if (Cluster(rows, least, gap) is not var (top, bottom) || bottom - top < h / 20)
            return null;
        var cols = new int[w];
        for (int y = top; y <= bottom; y++)
            for (int x = 0; x < w; x++)
                if (changed[y * w + x])
                    cols[x]++;
        if (Cluster(cols, least, gap) is not var (left, right) || right - left < w / 20)
            return null;
        // The top again, in the box's columns only: what moved elsewhere in the world on the rows over it (2026-12-12:
        // the box taken 70 px higher, at the shop grid's top; the grid's items read as the item's name, "CJCJCJŞO").
        // (Not the whole height: over the shop's dark window the box's own rows change little.)
        var inside = new int[h];
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
                if (changed[y * w + x])
                    inside[y]++;
        int start = top;
        for (int run = 0; start < bottom; start++)
        {
            run = 0;
            for (int y = start; y < Math.Min(bottom + 1, start + gap); y++)
                run += inside[y];
            if (run >= least)
                break;
        }
        while (start < bottom && inside[start] == 0)
            start++;
        if (bottom - start < h / 20)
            return null;
        return Rectangle.FromLTRB(left, start, right + 1, bottom + 1);
    }

    /// <summary>The run of counts of at least <paramref name="least"/> (gaps up to <paramref name="gap"/> bridged)
    /// holding the most: its first and last place. Null: none.</summary>
    internal static (int First, int Last)? Cluster(int[] counts, int least, int gap)
    {
        (int First, int Last)? best = null;
        long bestSum = 0, sum = 0;
        int first = -1, last = -1;
        for (int i = 0; i <= counts.Length; i++)
        {
            bool on = i < counts.Length && counts[i] >= least;
            if (on)
            {
                if (first < 0) first = i;
                last = i;
                sum += counts[i];
                continue;
            }
            if (first >= 0 && (i - last > gap || i == counts.Length))
            {
                if (sum > bestSum)
                    (best, bestSum) = ((first, last), sum);
                first = last = -1;
                sum = 0;
            }
        }
        return best;
    }

    /// <summary>A piece of the screen made ready for the text reader: light writing dark on white, twice as big.</summary>
    public static Piece Cut(Frame f, Rectangle at, int scale = 2, int least = 90)
    {
        at.Intersect(new Rectangle(0, 0, f.Width, f.Height));
        int m = 8, cw = at.Width * scale, ch = at.Height * scale, pw = cw + 2 * m, ph = ch + 2 * m;
        var data = new byte[pw * ph * 4];
        Array.Fill(data, (byte)255);
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
            {
                int l = Light(f, at.X + x / scale, at.Y + y / scale), d = ((y + m) * pw + x + m) * 4;
                byte v = l >= least ? (byte)Math.Max(0, 255 - l) : (byte)255;
                data[d] = data[d + 1] = data[d + 2] = v;
            }
        return new Piece(data, pw, ph);
    }

    /// <summary>The orange "Satış Fiyatı: … Yang" line of the box (its rows with the most orange), across the box; null:
    /// none. Read on its own, bigger: read with the rest of the box its digits were often lost ("satış Yang").</summary>
    public static Rectangle? PriceRow(Frame f, Rectangle box)
    {
        box.Intersect(new Rectangle(0, 0, f.Width, f.Height));
        var rows = new int[box.Height];
        for (int y = 0; y < box.Height; y++)
            for (int x = box.Left; x < box.Right; x++)
            {
                int i = (box.Top + y) * f.Stride + x * 4;
                int b = f.Data[i], g = f.Data[i + 1], r = f.Data[i + 2];
                if (r >= 160 && r - g >= 45 && g >= 60 && g - b >= 25)
                    rows[y]++;
            }
        int least = Math.Max(3, box.Width / 60);
        if (Cluster(rows, least, 2) is not var (top, bottom) || bottom - top < 4)
            return null;
        int pad = Math.Max(3, (bottom - top) / 3);
        return Rectangle.FromLTRB(box.Left, Math.Max(box.Top, box.Top + top - pad), box.Right, Math.Min(box.Bottom, box.Top + bottom + pad + 1));
    }

    /// <summary>The owner's piece ("Lv.51 Name").</summary>
    public static Piece CutOwner(Frame f)
    {
        double s = Scale(f.Height);
        var r = new Rectangle((int)Math.Round(f.Width / 2.0 + OwnerBox.X * s), (int)Math.Round(f.Height / 2.0 + OwnerBox.Y * s),
            (int)Math.Round(OwnerBox.Width * s), (int)Math.Round(OwnerBox.Height * s));
        return Cut(f, r, 3, 70);
    }

    /// <summary>The lines the text reader finds in a piece, top to bottom.</summary>
    public static async Task<List<string>> Lines(Piece piece)
    {
        var engine = ChatText.Engine;
        if (engine == null)
            return [];
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(piece.Data.AsBuffer(), BitmapPixelFormat.Bgra8, piece.Width, piece.Height, BitmapAlphaMode.Premultiplied);
        var result = await ChatText.Recognize(engine, bitmap);
        return result.Lines.Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList();
    }

    private static readonly Regex PriceLine = new(@"Fiyat[^\d\s:;]*\s*[:;.]?\s*(?<n>[0-9OoIl][0-9OoIl.,\s]*)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex OwnerLine = new(@"L\s*[vV]\s*[.,]?\s*(?<lv>\d{1,3})\s+(?<name>\S+)", RegexOptions.CultureInvariant);
    private static readonly Regex CountLine = new(@"(?:Adet|Miktar)\S*\s*[:;]?\s*(?<n>\d+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The box's lines read: the name (its first line), the price ("Satış Fiyatı: 124,999,999 Yang"), the
    /// bonuses (lines with a % in them). Null: no price read (not a shop item's box, or misread).</summary>
    /// <param name="price">The price as read by its digits' shapes (<see cref="ScreenPrice"/>; the text reader's own digits
    /// were often wrong): null, no item.</param>
    internal static ShopItemRead? Parse(IReadOnlyList<string> lines, long? price)
    {
        if (lines.Count < 2 || price is not > 0)
            return null;
        int priceAt = lines.Count;
        for (int i = 0; i < lines.Count; i++)
            if (PriceLine.IsMatch(lines[i]) || Regex.IsMatch(lines[i], @"^\s*Sat[ıi]ş\b|Yang\s*$", RegexOptions.IgnoreCase))
            {
                priceAt = i;
                break;
            }
        // The name: the first line with a word in it (a dimmed item under the see-through box may be read as "7", "oo").
        int at = 0;
        while (at < priceAt && Regex.Matches(lines[at], @"\p{L}").Count < 3)
            at++;
        if (at >= priceAt)
            return null;
        string name = Regex.Replace(lines[at], @"\s+", " ").Trim();
        name = Regex.Replace(name, @"\s*\+\s*(\d+)$", "+$1");
        if (name.Length < 2)
            return null;
        int count = 1;
        foreach (var line in lines)
            if (CountLine.Match(line) is { Success: true } c && int.TryParse(c.Groups["n"].Value, out int k) && k > 1)
                count = k;
        var bonuses = lines.Take(priceAt).Skip(at + 1).Where(l => l.Contains('%')).Select(l => Regex.Replace(l, @"\s+", " ").Trim());
        return new ShopItemRead(name, price.Value, count, string.Join("; ", bonuses));
    }

    /// <summary>The lower half of a two slots high item (a spear, an armour): the slot right above it, in the same grid,
    /// gave the same item.</summary>
    internal static bool LowerHalf(IEnumerable<StallItem> items, int slot, ShopItemRead read) =>
        slot % (Columns * Rows) >= Columns &&
        items.Any(i => i.Slot == slot - Columns && i.Name == read.Name && i.Price == read.Price);

    /// <summary>"Lv.51 Spiderx" → (51, "Spiderx"); null: not read.</summary>
    internal static (int Level, string Name)? Owner(IEnumerable<string> lines)
    {
        foreach (var line in lines)
            if (OwnerLine.Match(line) is { Success: true } m && int.TryParse(m.Groups["lv"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int lv))
                return (lv, m.Groups["name"].Value.Trim());
        return null;
    }
}
