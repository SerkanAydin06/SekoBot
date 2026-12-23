using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>
/// An item's picture cut out of a shop's slot: without the slot behind it and without the number the game writes over its
/// lower right corner ("+4", "+9" in red, "50" pieces). The slot is an even dark (~24) with thin lighter lines (~42 at the
/// window's edge, ~78 between slots; seen 2026-12-12, 38 px slots); the number is pale blue (+0…+6, pieces) or red
/// (+7…+9) with a black edge. What was under the number is filled from around it: mostly the empty corner.
/// </summary>
internal sealed class ItemPicture
{
    public int Width { get; }
    public int Height { get; }
    /// <summary>BGRA, straight alpha.</summary>
    public byte[] Data { get; }

    private ItemPicture(int width, int height, byte[] data) => (Width, Height, Data) = (width, height, data);

    /// <summary>Slots smaller than this (27 px on the laptop's 1076×688 window): lines and numbers thinner than a pixel, so
    /// drawn far dimmer than above. No picture was ever taken there (2026-12-23).</summary>
    private const int SmallSlot = 33;

    /// <summary>The picture in a slot; null: nothing there, or something lies over it (an item's box, darker behind).</summary>
    /// <param name="slot">The slot (one cell) on the screen.</param>
    /// <param name="cellsMost">Cells it may reach down (free below it: a sword or an armour is two or three high).</param>
    /// <param name="numbered">A number is known to stand in the corner (a stack, a "+4"): looked for harder in a small slot.</param>
    public static ItemPicture? Cut(Frame frame, Rectangle slot, int cellsMost = 1, bool numbered = false)
    {
        int size = slot.Width;
        if (size is < 20 or > 160 || slot.X < 0 || slot.Y < 0 || slot.Right > frame.Width)
            return null;
        int cells = Math.Clamp((int)Math.Round(slot.Height / (double)size), 1, 3);
        if (slot.Y + cells * size > frame.Height)
            return null;
        while (cells < Math.Min(3, cellsMost) && slot.Y + (cells + 1) * size <= frame.Height && Reaches(frame, slot, size, cells))
            cells++;
        int w = size, h = size * cells;
        if (!Uncovered(frame, new Rectangle(slot.X, slot.Y, w, h), size))
            return null;
        var data = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(frame.Data, (slot.Y + y) * frame.Stride + slot.X * 4, data, y * w * 4, w * 4);
        TakeNumberOut(data, w, h, size, numbered && size < SmallSlot);
        TakeSlotOut(data, w, h, size);
        return Trim(data, w, h);
    }

    private static (int B, int G, int R) At(byte[] d, int i) => (d[i], d[i + 1], d[i + 2]);

    /// <summary>The slot's own dark: not the black of an item's edge, not a colour.</summary>
    private static bool Dark(int b, int g, int r)
    {
        int max = Math.Max(b, Math.Max(g, r)), min = Math.Min(b, Math.Min(g, r));
        return max is >= 14 and <= 38 && max - min <= 12;
    }

    /// <summary>Something of the item lies in the next cell's upper part too.</summary>
    private static bool Reaches(Frame f, Rectangle slot, int size, int cells)
    {
        int top = slot.Y + cells * size, from = Math.Max(3, size / 9), to = size / 3, lit = 0, n = 0;
        for (int y = top + from; y < top + to; y++)
            for (int x = slot.X + from; x < slot.X + size - from; x++, n++)
            {
                int i = y * f.Stride + x * 4;
                if (Math.Max(f.Data[i], Math.Max(f.Data[i + 1], f.Data[i + 2])) >= 55)
                    lit++;
            }
        return lit * 100 >= n * 5;
    }

    /// <summary>The slot's four lines are there and as light as ever (42–80, seen); under an item's box they are dimmed
    /// (17–34), and a place that isn't a slot has none. In a small slot they fade to 28–35 on the slot's own 23–28: an item's
    /// box would dim both under 16.</summary>
    private static bool Uncovered(Frame f, Rectangle r, int size)
    {
        int lineLeast = size < SmallSlot ? 22 : 37;
        bool Line(Func<int, int, (int X, int Y)> at, int length)
        {
            int inset = Math.Max(3, size / 10), lit = 0, n = 0;
            for (int along = inset; along < length - inset; along++, n++)
                for (int d = -2; d <= 2; d++)
                {
                    var (x, y) = at(along, d);
                    if (x < 0 || y < 0 || x >= f.Width || y >= f.Height)
                        continue;
                    var (b, g, red) = f.Pixel(x, y);
                    if (Math.Max(b, Math.Max(g, red)) >= lineLeast)
                    {
                        lit++;
                        break;
                    }
                }
            return lit * 10 >= n * 8;
        }
        return Line((k, d) => (r.X + k, r.Y + d), r.Width) && Line((k, d) => (r.X + k, r.Bottom + d), r.Width)
            && Line((k, d) => (r.X + d, r.Y + k), r.Height) && Line((k, d) => (r.Right + d, r.Y + k), r.Height);
    }

    private static bool Blue(int b, int g, int r) => g > 125 && b > 125 && g - r is > 18 and < 90 && Math.Abs(g - b) < 16;
    private static bool Red(int b, int g, int r) => r > 135 && r - g > 65 && r - b > 85 && g < 95;
    /// <summary>The same two in a small slot, thinned (seen 6e8484, 72838a, cfe0e7).</summary>
    private static bool FaintBlue(int b, int g, int r) => g > 70 && b > 70 && g - r is > 7 and < 90 && Math.Abs(g - b) < 20;
    private static bool FaintRed(int b, int g, int r) => r > 80 && r - g > 40 && r - b > 40 && g < 95;

    /// <summary>The number in the lower right corner: its writing found by its two colours, taken out with its black edge
    /// and the hole filled from around it.</summary>
    private static void TakeNumberOut(byte[] d, int w, int h, int size, bool faint)
    {
        int top = h - size, x0 = (int)(size * 0.30), x1 = (int)(size * 0.97), y0 = top + (int)(size * 0.55), y1 = Math.Min(h, top + (int)(size * 0.95));
        List<Point> blue = [], red = [];
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var (b, g, r) = At(d, (y * w + x) * 4);
                if (faint ? FaintBlue(b, g, r) : Blue(b, g, r))
                    blue.Add(new Point(x, y));
                else if (faint ? FaintRed(b, g, r) : Red(b, g, r))
                    red.Add(new Point(x, y));
            }
        // One colour writes the number: the one reaching the right end; a few lone pixels are the item's.
        bool Writes(List<Point> dots) => dots.Count >= size / 4 && dots.Max(p => p.X) >= size * 0.78 && (faint || dots.Count(p => EdgeBy(d, w, h, p, size)) * 2 >= dots.Count);
        var number = Writes(blue) ? blue : Writes(red) ? red : null;
        if (number == null)
            return;
        var hole = new bool[w * h];
        int reach = Math.Max(2, (int)Math.Round(size / 15.0));
        foreach (var p in number)
            for (int dy = -reach; dy <= reach; dy++)
                for (int dx = -reach; dx <= reach; dx++)
                    if (p.X + dx is >= 0 and var x && x < w && p.Y + dy is >= 0 and var y && y < h)
                        hole[y * w + x] = true;
        Fill(d, hole, w, h);
    }

    /// <summary>A black edge near the pixel, as the number has all round.</summary>
    private static bool EdgeBy(byte[] d, int w, int h, Point p, int size)
    {
        int reach = Math.Max(2, size / 12);
        for (int dx = -reach; dx <= reach; dx++)
            if (p.X + dx is >= 0 and var x && x < w)
            {
                var (b, g, r) = At(d, (p.Y * w + x) * 4);
                if (Math.Max(b, g) <= 16 && r <= 80)
                    return true;
            }
        return false;
    }

    /// <summary>A hole closed from its edge inward, each pixel the mean of the known ones beside it.</summary>
    private static void Fill(byte[] d, bool[] hole, int w, int h)
    {
        for (int round = 0; round < w; round++)
        {
            List<(int At, byte B, byte G, byte R)> found = [];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!hole[y * w + x])
                        continue;
                    int n = 0, b = 0, g = 0, r = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || hole[ny * w + nx])
                                continue;
                            int i = (ny * w + nx) * 4;
                            (n, b, g, r) = (n + 1, b + d[i], g + d[i + 1], r + d[i + 2]);
                        }
                    if (n >= 2)
                        found.Add((y * w + x, (byte)(b / n), (byte)(g / n), (byte)(r / n)));
                }
            if (found.Count == 0)
                return;
            foreach (var (at, b, g, r) in found)
            {
                (d[at * 4], d[at * 4 + 1], d[at * 4 + 2]) = (b, g, r);
                hole[at] = false;
            }
        }
    }

    /// <summary>The slot made transparent: its dark and its lines, reached from the picture's edge.</summary>
    private static void TakeSlotOut(byte[] d, int w, int h, int size)
    {
        int near = Math.Max(3, size / 9);
        bool Line(int x, int y, int b, int g, int r)
        {
            int inCell = y % size;
            if (x >= near && x < w - near && inCell >= near && inCell < size - near)
                return false;
            int max = Math.Max(b, Math.Max(g, r)), min = Math.Min(b, Math.Min(g, r));
            return max <= 95 && max - min <= 16;
        }
        var gone = new bool[w * h];
        var next = new Stack<(int X, int Y)>();
        void Try(int x, int y)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || gone[y * w + x])
                return;
            var (b, g, r) = At(d, (y * w + x) * 4);
            if (!Dark(b, g, r) && !Line(x, y, b, g, r))
                return;
            gone[y * w + x] = true;
            next.Push((x, y));
        }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (x < near || x >= w - near || y < near || y >= h - near)
                    Try(x, y);
        while (next.Count > 0)
        {
            var (x, y) = next.Pop();
            Try(x - 1, y); Try(x + 1, y); Try(x, y - 1); Try(x, y + 1);
        }
        for (int i = 0; i < gone.Length; i++)
            d[i * 4 + 3] = gone[i] ? (byte)0 : (byte)255;
        TakeCrumbsOut(d, w, h);
    }

    /// <summary>Only the item's own pieces stay: bits of the slot's lines and grain left standing are small or thin.</summary>
    private static void TakeCrumbsOut(byte[] d, int w, int h)
    {
        var seen = new bool[w * h];
        var pieces = new List<List<int>>();
        for (int start = 0; start < seen.Length; start++)
        {
            if (seen[start] || d[start * 4 + 3] == 0)
                continue;
            var piece = new List<int> { start };
            seen[start] = true;
            for (int k = 0; k < piece.Count; k++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = piece[k] % w + dx, y = piece[k] / w + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h || seen[y * w + x] || d[(y * w + x) * 4 + 3] == 0)
                            continue;
                        seen[y * w + x] = true;
                        piece.Add(y * w + x);
                    }
            pieces.Add(piece);
        }
        if (pieces.Count == 0)
            return;
        int most = pieces.Max(p => p.Count);
        foreach (var piece in pieces)
        {
            int wide = piece.Max(i => i % w) - piece.Min(i => i % w) + 1, high = piece.Max(i => i / w) - piece.Min(i => i / w) + 1;
            if (piece.Count * 100 < most * 12 || wide <= 3 || high <= 3)
                foreach (int i in piece)
                    d[i * 4 + 3] = 0;
        }
    }

    /// <summary>Cut to what is left; null when that is next to nothing.</summary>
    private static ItemPicture? Trim(byte[] d, int w, int h)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1, n = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (d[(y * w + x) * 4 + 3] != 0)
                {
                    n++;
                    (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
                }
        if (n * 100 < w * w * 5)
            return null;
        int tw = x1 - x0 + 1, th = y1 - y0 + 1;
        var cut = new byte[tw * th * 4];
        for (int y = 0; y < th; y++)
            Buffer.BlockCopy(d, ((y0 + y) * w + x0) * 4, cut, y * tw * 4, tw * 4);
        return new ItemPicture(tw, th, cut);
    }

    /// <summary>The same item twice (two shops, or read again later): nothing passing lay over it.</summary>
    public bool Same(ItemPicture other)
    {
        if (Math.Abs(Width / (double)Height - other.Width / (double)other.Height) > 0.25 * Width / Height)
            return false;
        const int n = 12;
        var (a, b) = (Small(n), other.Small(n));
        double apart = 0;
        for (int i = 0; i < a.Length; i++)
            apart += Math.Abs(a[i] - b[i]);
        return apart / a.Length <= 16;
    }

    private double[] Small(int n)
    {
        var sum = new double[n * n * 3];
        var count = new int[n * n];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int cell = y * n / Height * n + x * n / Width, i = (y * Width + x) * 4;
                count[cell]++;
                if (Data[i + 3] != 0)
                    for (int c = 0; c < 3; c++)
                        sum[cell * 3 + c] += Data[i + c];
            }
        for (int i = 0; i < sum.Length; i++)
            sum[i] /= Math.Max(1, count[i / 3]);
        return sum;
    }

    public byte[] Png()
    {
        using var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        var bits = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < Height; y++)
            Marshal.Copy(Data, y * Width * 4, bits.Scan0 + y * bits.Stride, Width * 4);
        bitmap.UnlockBits(bits);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
}
