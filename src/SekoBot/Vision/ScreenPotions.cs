using SekoBot.Capture;

namespace SekoBot.Vision;

/// <summary>An HP (red) or MP (blue) potion, or none.</summary>
internal enum PotionKind { None, Hp, Mp }

/// <summary>
/// The HP / MP potions by their picture (no memory): a red or blue bottle (or jar) in a slot — the inventory's, a quick
/// slot's (the keys 1–4 under the play), the shop's — and how many: the light blue number at the slot's bottom right
/// (none: one). An item with "+N" there is a weapon / armour (red or blue parts), never a potion. Seen on 1558 × 1000:
/// a small bottle ~11 × 21 px of red in a 58 px inventory slot, a medium one ~20 × 37, the jars ~28 × 22 in the shop.
/// </summary>
internal static class ScreenPotions
{
    /// <summary>The quick slots (keys 1–5) under the play: the first's left edge this far left of the middle, its top this
    /// high over the bottom, their size and pitch (at a 1000 px high screen).</summary>
    private const int QuickLeft = 228, QuickUp = 40, QuickSize = 32;
    private const double QuickPitch = 38.8;
    public const int QuickSlots = 5;

    /// <summary>The shop's goods: the first slot's corner (the window at its usual place), the pitch, 7 × 8 of them.</summary>
    private const int ShopLeft = 416, ShopTop = 172, ShopColumns = 7, ShopRows = 8;
    private const double ShopPitch = 38.9;

    private static bool Red(byte b, byte g, byte r) => r >= 120 && r >= 2 * g && r >= 2 * b;
    private static bool Blue(byte b, byte g, byte r) => b >= 120 && b * 10 >= 16 * r && b * 10 >= 12 * g;
    /// <summary>The light blue of the numbers (and of the "+" of weapons and armour).</summary>
    private static bool Lit(byte b, byte g, byte r) => b >= 150 && g >= 150 && g * 100 >= 85 * b && r >= 110 && r * 10 <= 9 * b;
    /// <summary>The numbers dimmer: on a new item's slot the game's shimmer darkens them (read so when not read lit).</summary>
    private static bool LitDim(byte b, byte g, byte r) => b >= 135 && g >= 125 && g * 100 >= 80 * b && r >= 95 && r * 10 <= 9 * b;
    /// <summary>The shimmer itself: a greyer light (green about as much as red), left out first.</summary>
    private static bool Grey(byte g, byte r) => g * 100 < 120 * r;

    /// <summary>A quick slot's box (0: key 1).</summary>
    public static Rectangle QuickBox(int width, int height, int slot)
    {
        double s = height / 1000.0;
        return new Rectangle(width / 2 - (int)Math.Round((QuickLeft - slot * QuickPitch) * s), height - (int)Math.Round(QuickUp * s),
            (int)Math.Round(QuickSize * s), (int)Math.Round(QuickSize * s));
    }

    public static Point QuickMiddle(int width, int height, int slot)
    {
        var box = QuickBox(width, height, slot);
        return new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    /// <summary>The potion on a quick slot (None: empty or something else).</summary>
    public static PotionKind Quick(Frame frame, int slot) => Look(frame, QuickBox(frame.Width, frame.Height, slot)).Kind;

    /// <summary>
    /// The potion in a box: its kind and its bottle's width as a share of the box (small ~0.25, medium ~0.4, jar
    /// ~0.8). A potion's colour fills its bottle well (weapons and armour with red / blue parts are spread out).
    /// </summary>
    public static (PotionKind Kind, double Wide) Look(Frame frame, Rectangle box, double mostSparse = 0.15)
    {
        int x0 = Math.Max(0, box.X), y0 = Math.Max(0, box.Y), x1 = Math.Min(frame.Width, box.Right), y1 = Math.Min(frame.Height, box.Bottom);
        if (x1 - x0 < 8 || y1 - y0 < 8)
            return (PotionKind.None, 0);
        int red = 0, blue = 0;
        int rx0 = int.MaxValue, rx1 = -1, ry0 = int.MaxValue, ry1 = -1, bx0 = int.MaxValue, bx1 = -1, by0 = int.MaxValue, by1 = -1;
        var d = frame.Data;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = y * frame.Stride + x * 4;
                byte b = d[i], g = d[i + 1], r = d[i + 2];
                if (Red(b, g, r))
                {
                    red++;
                    (rx0, rx1, ry0, ry1) = (Math.Min(rx0, x), Math.Max(rx1, x), Math.Min(ry0, y), Math.Max(ry1, y));
                }
                else if (Blue(b, g, r))
                {
                    blue++;
                    (bx0, bx1, by0, by1) = (Math.Min(bx0, x), Math.Max(bx1, x), Math.Min(by0, y), Math.Max(by1, y));
                }
            }
        int area = (x1 - x0) * (y1 - y0);
        var kind = red >= blue ? PotionKind.Hp : PotionKind.Mp;
        int n = Math.Max(red, blue), other = Math.Min(red, blue);
        int w = kind == PotionKind.Hp ? rx1 - rx0 + 1 : bx1 - bx0 + 1, h = kind == PotionKind.Hp ? ry1 - ry0 + 1 : by1 - by0 + 1;
        if (n < area * 0.025 || other > n / 4 || w <= 0 || h <= 0)
            return (PotionKind.None, 0);
        double dense = (double)n / (w * h);
        if (dense < mostSparse || h < (y1 - y0) * 0.35)
            return (PotionKind.None, 0);
        // A bottle stands in the middle of its slot, its cap over the colour (weapons and armour with red / blue parts
        // are off the middle, or reach the slot's top: the part of a tall one in the slot over).
        int left = kind == PotionKind.Hp ? rx0 : bx0, right = kind == PotionKind.Hp ? rx1 : bx1;
        double off = Math.Abs((left + right) / 2.0 - (x0 + x1 - 1) / 2.0) / (x1 - x0);
        if (off > 0.07 || TopRow(frame, x0, x1, y0, y1, kind) - y0 < (y1 - y0) * 0.1)
            return (PotionKind.None, 0);
        return (kind, (double)w / (x1 - x0));
    }

    /// <summary>The first row of the box with two pixels of the colour at least.</summary>
    private static int TopRow(Frame frame, int x0, int x1, int y0, int y1, PotionKind kind)
    {
        var d = frame.Data;
        for (int y = y0; y < y1; y++)
        {
            int n = 0;
            for (int x = x0; x < x1; x++)
            {
                int i = y * frame.Stride + x * 4;
                if (kind == PotionKind.Hp ? Red(d[i], d[i + 1], d[i + 2]) : Blue(d[i], d[i + 1], d[i + 2]))
                    n++;
            }
            if (n >= 2)
                return y;
        }
        return y1;
    }

    /// <summary>The bottle's size by its width (0 small "K", 1 medium "O", 2 big "B": the shop's sizes).</summary>
    public static int Size(double wide) => wide <= 0.3 ? 0 : wide <= 0.55 ? 1 : 2;

    /// <summary>
    /// A slot of the inventory's page shown: the potion in it and how many (null count: the number not read for sure).
    /// None when the slot holds something else (a "+N" written on it: a weapon or armour).
    /// </summary>
    public static (PotionKind Kind, int? Count) Inventory(Frame frame, int row, int column)
    {
        double s = frame.Height / 1000.0;
        var corner = ScreenInventory.Corner(frame.Width, frame.Height, row, column);
        int pad = (int)Math.Round(4 * s), size = (int)Math.Round(58 * s);
        // In the bag a bottle's colour fills it (~0.4 and more); a round thing with red strokes over its whole slot (seen
        // 2026-12-08: a red-orange orb at 0.16, counted as one HP potion: the bot went to buy with 186 in the bag) is none.
        var (kind, _) = Look(frame, new Rectangle(corner.X + pad, corner.Y + pad, size - 2 * pad, size - 2 * pad), mostSparse: 0.25);
        if (kind == PotionKind.None)
            return (kind, null);
        var (count, plus) = Number(frame, new Rectangle(corner.X + (int)Math.Round(14 * s), corner.Y + (int)Math.Round(30 * s),
            (int)Math.Round(43 * s), (int)Math.Round(27 * s)), BigFont, s);
        if (plus)
            return (PotionKind.None, null);
        return (kind, count);
    }

    /// <summary>
    /// How many of an item a slot holds by the number at its bottom right (1: none written; null: not read for sure).
    /// A "+N" there is a weapon's / armour's upgrade: one.
    /// </summary>
    public static int? Count(Frame frame, int row, int column)
    {
        double s = frame.Height / 1000.0;
        var corner = ScreenInventory.Corner(frame.Width, frame.Height, row, column);
        var (count, plus) = Number(frame, new Rectangle(corner.X + (int)Math.Round(14 * s), corner.Y + (int)Math.Round(30 * s),
            (int)Math.Round(43 * s), (int)Math.Round(27 * s)), BigFont, s);
        return plus ? 1 : count;
    }

    /// <summary>The potions of a page shown (the inventory open): HP and MP summed (null: a number not read for sure).</summary>
    public static (int? Hp, int? Mp) InventoryPage(Frame frame, bool[,]? empty = null) => InventoryPage(frame, empty, false);

    /// <summary>The potions of a page; <paramref name="least"/>: a stack whose number isn't read counted as none (what is
    /// at least there) instead of the page's count not known.</summary>
    public static (int? Hp, int? Mp) InventoryPage(Frame frame, bool[,]? empty, bool least)
    {
        int? hp = 0, mp = 0;
        for (int r = 0; r < ScreenInventory.Rows; r++)
            for (int c = 0; c < ScreenInventory.Columns; c++)
            {
                if (empty != null && empty[r, c])
                    continue;
                var (kind, count) = Inventory(frame, r, c);
                if (least)
                    count ??= 0;
                if (kind == PotionKind.Hp)
                    hp = hp + count;
                else if (kind == PotionKind.Mp)
                    mp = mp + count;
            }
        return (hp, mp);
    }

    /// <summary>The first slot of the page shown holding a potion of this kind (null: none).</summary>
    public static (int Row, int Column)? FindInInventory(Frame frame, PotionKind kind)
    {
        for (int r = 0; r < ScreenInventory.Rows; r++)
            for (int c = 0; c < ScreenInventory.Columns; c++)
                if (Inventory(frame, r, c).Kind == kind)
                    return (r, c);
        return null;
    }

    /// <summary>A pack in the shop: its potion, size (0–2), how many it gives (null: not read), where it is clicked.</summary>
    internal readonly record struct Pack(PotionKind Kind, int Size, int? Count, Point Middle);

    /// <summary>The potion packs the open shop sells.</summary>
    public static List<Pack> Shop(Frame frame)
    {
        var packs = new List<Pack>();
        double s = frame.Height / 1000.0;
        var (dx, dy) = ScreenShop.Offset(frame);
        int box = (int)Math.Round(34 * s);
        for (int r = 0; r < ShopRows; r++)
            for (int c = 0; c < ShopColumns; c++)
            {
                int x = (int)Math.Round((ShopLeft + c * ShopPitch) * s) + dx, y = (int)Math.Round((ShopTop + r * ShopPitch) * s) + dy;
                var (kind, wide) = Look(frame, new Rectangle(x + (int)Math.Round(2 * s), y + (int)Math.Round(2 * s), box, box));
                if (kind == PotionKind.None)
                    continue;
                var (count, plus) = Number(frame, new Rectangle(x, y + (int)Math.Round(22 * s), (int)Math.Round(37 * s), (int)Math.Round(15 * s)), SmallFont, s);
                if (plus)
                    continue;
                int half = (int)Math.Round(ShopPitch * s / 2);
                packs.Add(new Pack(kind, Size(wide), count, new Point(x + half, y + half)));
            }
        return packs;
    }

    /// <summary>The digits as the game writes the counts in the inventory (11 rows; "+": a weapon's / armour's level).</summary>
    private static readonly (char Digit, string[] Rows)[] BigFont =
    [
        ('0', [".#####.", "#######", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "#######", ".#####."]),
        ('1', [".###...", ".###...", "...#...", "...#...", "...#...", "...#...", "...#...", "...#...", "...#...", ".#####.", "#######"]),
        ('2', [".#####.", ".######", ".....##", ".....##", "....###", ".#####.", "##.....", "##.....", "##.....", "######.", "#######"]),
        ('3', [".#####.", ".######", ".....##", ".....##", ".#####.", ".#####.", ".....##", ".....##", ".....##", "#######", "######."]),
        ('4', ["...##..", "...#...", "..##...", "..#....", ".##..##", ".##..##", "##...##", "#######", "#######", ".....##", ".....##"]),
        ('5', ["######.", "######.", "##.....", "##.....", "#####..", "######.", ".....##", ".....##", ".....##", "#######", "######."]),
        ('6', [".#####.", "######.", "##.....", "##.....", "#####..", "######.", "##...##", "##...##", "##...##", "#######", ".#####."]),
        ('7', ["#######", "#######", ".....##", ".....#.", "....##.", "....##.", "...##..", "...##..", "..##...", "..##...", ".##...."]),
        ('8', [".#####.", "#######", "##...##", "##...##", "######.", ".#####.", "##...##", "##...##", "##...##", "#######", ".#####."]),
        ('9', [".#####.", "#######", "##...##", "##...##", "##...##", "#######", "..#####", ".....##", ".....##", ".#####.", ".####.."]),
        ('+', [".......", ".......", "...#...", "...#...", "...#...", "#######", "..##...", "...#...", "...#...", ".......", "......."]),
    ];

    /// <summary>The shop's smaller digits (8 rows): only the pack sizes (5, 20, 200) and "+".</summary>
    private static readonly (char Digit, string[] Rows)[] SmallFont =
    [
        ('0', ["####", "#..#", "#..#", "#..#", "#..#", "#..#", "#..#", "####"]),
        ('2', ["####", "...#", "...#", "..##", "##..", "#...", "#...", "####"]),
        ('5', ["####", "#...", "#...", "####", "...#", "...#", "...#", "####"]),
    ];

    /// <summary>
    /// The number in a slot's corner (null: none written, one; or a digit not known for sure — then null too) and whether
    /// a "+" is there. The digits are told apart one by one, each pattern of lit columns matched with the font.
    /// </summary>
    private static (int? Count, bool Plus) Number(Frame frame, Rectangle at, (char Digit, string[] Rows)[] font, double s)
    {
        // Lit, else dimmer without the shimmer's grey, else dimmer with it.
        for (int pass = 0; pass < 3; pass++)
        {
            var (count, isPlus, _) = Number(frame, at, font, s, pass);
            if (count != null || isPlus)
                return (count, isPlus);
        }
        return (null, false);
    }

    private static (int? Count, bool Plus, int Digits) Number(Frame frame, Rectangle at, (char Digit, string[] Rows)[] font, double s, int pass)
    {
        int x0 = Math.Max(0, at.X), y0 = Math.Max(0, at.Y), x1 = Math.Min(frame.Width, at.Right), y1 = Math.Min(frame.Height, at.Bottom);
        int w = x1 - x0, h = y1 - y0;
        if (w <= 0 || h <= 0)
            return (1, false, 0);
        var lit = new bool[h, w];
        var d = frame.Data;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y0 + y) * frame.Stride + (x0 + x) * 4;
                byte b = d[i], g = d[i + 1], r = d[i + 2];
                lit[y, x] = pass == 0 ? Lit(b, g, r) : LitDim(b, g, r) && (pass == 2 || !Grey(g, r));
            }
        int rows = font[0].Rows.Length, tall = Math.Max(rows - 1, (int)Math.Round(rows * s));
        // The band of rows the number fills: from the lowest lit row up, the first read for sure (a new item's
        // shimmer lights pixels under the number: the bands over them tried then).
        // A "+" read in one band, a number in another: the number (seen 2026-12-08: a shining stack of 186 potions,
        // the shimmer's light under the number read as a "+": the stack taken for no potion, the bot went to buy).
        // The band reading the most digits wins (seen 2026-12-08: the shimmer's light under "186" read alone as no
        // number — one potion — first, the bot went to buy; the band of the digits themselves reads all three).
        (int? Count, bool Plus, int Digits)? first = null, plus = null, best = null;
        int most = 0;
        for (int y = h - 1; y >= 0; y--)
        {
            if (!AnyRow(lit, y, w))
                continue;
            var (count, isPlus, digits) = Band(lit, w, Math.Max(0, y - tall + 1), y, font, s, rows);
            if (count != null && !isPlus && digits > most)
                (best, most) = ((count, false, digits), digits);
            if (isPlus)
                plus ??= (count, true, 0);
            first ??= (count, isPlus, digits);
        }
        return best ?? plus ?? first ?? (1, false, 0);
    }

    private static bool AnyRow(bool[,] lit, int y, int w)
    {
        for (int x = 0; x < w; x++)
            if (lit[y, x])
                return true;
        return false;
    }

    /// <summary>The number read in a band of rows (null count: a digit not known for sure).</summary>
    private static (int? Count, bool Plus, int Digits) Band(bool[,] lit, int w, int top, int bottom, (char Digit, string[] Rows)[] font, double s, int rows)
    {
        // Columns with something lit in the band: groups of them are the digits.
        string digits = "";
        bool plus = false, unsure = false;
        for (int x = 0; x < w;)
        {
            if (!Any(lit, x, top, bottom))
            {
                x++;
                continue;
            }
            int start = x;
            while (x < w && Any(lit, x, top, bottom))
                x++;
            int best = int.MaxValue;
            char which = '?';
            foreach (var (digit, pattern) in font)
            {
                int width = pattern[0].Length, miss = 0;
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < width; c++)
                    {
                        int sy = top + (int)Math.Round(r * (bottom - top + 1.0) / rows), sx = start + (int)Math.Round(c * s);
                        bool on = sy <= bottom && sx < x && lit[sy, sx];
                        if (on != (pattern[r][c] == '#'))
                            miss++;
                    }
                // A narrower group than the pattern (the digit's columns): the pattern's missing columns count.
                int span = x - start;
                if (Math.Abs(span - width * s) > 2 * s + 1)
                    miss += rows;
                if (miss < best)
                    (best, which) = (miss, digit);
            }
            int cells = rows * font[0].Rows[0].Length;
            // After the digits a narrow speck (a "+" only comes before them): the shimmer's sparkle at the slot's corner,
            // not read (seen 2026-12-08: the sparkle right of "186" read as a "+", the stack of potions taken for none).
            if (digits.Length > 0 && x - start < font[0].Rows[0].Length * 0.7 * s)
                break;
            if (best > cells / 6)
                unsure = true;
            else if (which == '+')
                plus = true;
            else
                digits += which;
        }
        // A "+" always has its upgrade's digit after it; alone it is a shimmer's sparkle (not read).
        if (plus)
            return digits.Length > 0 ? (null, true, 0) : (null, false, 0);
        if (unsure || digits.Length == 0 || !int.TryParse(digits, out int n))
            return (digits.Length == 0 && !unsure ? 1 : null, false, 0);
        return (n, false, digits.Length);
    }

    private static bool Any(bool[,] lit, int x, int top, int bottom)
    {
        for (int y = top; y <= bottom; y++)
            if (lit[y, x])
                return true;
        return false;
    }
}
