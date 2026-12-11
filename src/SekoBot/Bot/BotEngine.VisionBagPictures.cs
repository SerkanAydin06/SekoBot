using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: the bag's slots as the inventory showed them, picture by picture, for the side panel (the user: the
/// bag shown with its real items, not coloured squares). Cut from the looks at the inventory the bot makes anyway;
/// nothing of it reads the game's memory.
/// </summary>
internal sealed partial class BotEngine
{
    private const int PerBagPage = ScreenInventory.Rows * ScreenInventory.Columns;
    /// <summary>Each slot's picture at the last look (null: empty then, or not looked at).</summary>
    private readonly Bitmap?[] _slotPictures = new Bitmap?[ScreenInventory.Pages * PerBagPage];

    /// <summary>The open pages' slot pictures in the order of <see cref="VisionBagSlots"/> (null: none kept yet).</summary>
    public Bitmap?[]? VisionBagPictures
    {
        get
        {
            var open = Enumerable.Range(0, ScreenInventory.Pages).Where(p => !_pagesLocked[p]).ToList();
            var all = new Bitmap?[open.Count * PerBagPage];
            bool any = false;
            for (int k = 0; k < open.Count; k++)
                for (int i = 0; i < PerBagPage; i++)
                    any |= (all[k * PerBagPage + i] = _slotPictures[open[k] * PerBagPage + i]) != null;
            // The bot's items whose picture isn't kept yet: no cut of the inventory, the panel's colour instead (blue:
            // to sell, red: to throw; the user: "resmi yok ise atılacak ya da satılacak ne ise o şekilde … renklerle").
            if (any && _bagMap.Slots() is { } kinds && kinds.Length == all.Length)
            {
                var items = _bagMap.Items();
                // A tall item's lower slot goes with its upper one (it has no name of its own).
                var lowers = Enumerable.Range(0, items.Length).Where(i => items[i].Tall).Select(i => i + ScreenInventory.Columns).ToHashSet();
                for (int i = 0; i < all.Length && i < items.Length; i++)
                {
                    if (all[i] == null || lowers.Contains(i))
                        continue;
                    // Known by name and its picture kept: the kept picture (its "+N" written), not the inventory's cut: an
                    // item new in the bag glows there till pointed at (2026-12-09: the panel showed the glow, the kept
                    // pictures never do). A stack keeps its cut (the number on it is its own).
                    if (items[i].Name is { } known && items[i].Count <= 1 && KeptSlotPicture(known, items[i].Tall) is var (upper, under))
                    {
                        all[i] = upper;
                        if (under != null && i + ScreenInventory.Columns < all.Length)
                            all[i + ScreenInventory.Columns] = under;
                        continue;
                    }
                    if (kinds[i] is not (SlotKind.Bot or SlotKind.Sell or SlotKind.Throw))
                        continue;
                    if (items[i].Name is { } name && Icons.Picture(name) != null)
                        continue;
                    all[i] = null;
                    if (items[i].Tall && i + ScreenInventory.Columns < all.Length)
                        all[i + ScreenInventory.Columns] = null;
                }
            }
            return any ? all : null;
        }
    }

    /// <summary>The kept pictures as shown in a slot (by the item's whole name, its "+N" written), made once.</summary>
    private readonly Dictionary<string, (Bitmap Upper, Bitmap? Under)?> _keptSlotPictures = [];

    /// <summary>An item's kept picture cut for its slot (a tall one: its two halves), null: none kept.</summary>
    private (Bitmap Upper, Bitmap? Under)? KeptSlotPicture(string name, bool tall)
    {
        string key = name + (tall ? "|2" : "");
        lock (_keptSlotPictures)
        {
            if (_keptSlotPictures.TryGetValue(key, out var made))
                return made;
            (Bitmap, Bitmap?)? cut = null;
            if (Icons.Picture(name) is { } kept)
                try
                {
                    using var picture = Relabel(kept, Plus(name));
                    int w = picture.Width, h = picture.Height;
                    cut = tall && h >= 2 * w * 9 / 10
                        ? (picture.Clone(new Rectangle(0, 0, w, h / 2), picture.PixelFormat), picture.Clone(new Rectangle(0, h / 2, w, h - h / 2), picture.PixelFormat))
                        : (picture.Clone(new Rectangle(0, 0, w, Math.Min(h, w)), picture.PixelFormat), null);
                }
                catch (Exception e) when (e is ArgumentException or OutOfMemoryException or InvalidOperationException) { }
            // A picture not kept yet isn't remembered as missing (it may be learnt meanwhile).
            if (cut != null)
                _keptSlotPictures[key] = cut;
            return cut;
        }
    }

    /// <summary>
    /// The open pages' slots' items for the side panel (as <see cref="VisionBagSlots"/>): name, how many, the seller's
    /// price for one and whether that price is sure (seen at the seller) or the saved item data's guess.
    /// </summary>
    public (string? Name, int Count, long? Price, bool Sure, bool Tall)[] VisionBagItems() =>
        [.. _bagMap.Items().Select(s => s.Name is { } n && VisionPriceBook.ShopPrice(n) is var (price, sure)
            ? (s.Name, s.Count, (long?)price, sure, s.Tall) : (s.Name, s.Count, null, false, s.Tall))];

    /// <summary>A page shown: its slots' pictures kept (not with the shop open: the game greys the items then).</summary>
    private void KeepSlotPictures(int page, Frame frame)
    {
        if (page is < 0 or >= ScreenInventory.Pages || !ScreenInventory.Open(frame) || ScreenShop.Open(frame))
            return;
        // The whole slot (a tall item's two halves join without a seam).
        int size = (int)Math.Round(58 * frame.Height / 1000.0);
        for (int r = 0; r < ScreenInventory.Rows; r++)
            for (int c = 0; c < ScreenInventory.Columns; c++)
            {
                var corner = ScreenInventory.Corner(frame.Width, frame.Height, r, c);
                // The old picture is left to the collector (the panel may be drawing it now).
                _slotPictures[page * PerBagPage + r * ScreenInventory.Columns + c] = ScreenInventory.Empty(frame, r, c) ? null
                    : Cut(frame, new Rectangle(corner.X, corner.Y, size, size));
            }
    }

    /// <summary>
    /// An item picked up (by the chat): its kept picture shown in the slot it went to at once (a tall one in its two
    /// slots), till the next look at the inventory shows the slot itself.
    /// </summary>
    private void ShowPicked(int slot, string name, bool tall)
    {
        if (slot < 0 || slot >= _slotPictures.Length || Icons.Picture(name) is not { } kept)
            return;
        try
        {
            // The kept picture is of another one of it (its "+0" written in the corner): this one's own "+N" written over.
            using var picture = Relabel(kept, Plus(name));
            // A tall item's picture is two slots high: its upper half in its slot, the lower in the one under it.
            int w = picture.Width, h = picture.Height;
            if (tall && h >= 2 * w * 9 / 10 && slot + ScreenInventory.Columns < _slotPictures.Length)
            {
                _slotPictures[slot] = picture.Clone(new Rectangle(0, 0, w, h / 2), picture.PixelFormat);
                _slotPictures[slot + ScreenInventory.Columns] = picture.Clone(new Rectangle(0, h / 2, w, h - h / 2), picture.PixelFormat);
            }
            else
                _slotPictures[slot] = picture.Clone(new Rectangle(0, 0, w, Math.Min(h, w)), picture.PixelFormat);
        }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException) { }
    }

    /// <summary>The "+N" at the end of an item's name ("" without one).</summary>
    internal static string Plus(string name)
    {
        int i = name.LastIndexOf('+');
        return i > 0 && i + 1 < name.Length && name[(i + 1)..].All(char.IsDigit) ? name[i..] : "";
    }

    /// <summary>
    /// A kept picture with its bottom right corner (where the game writes the "+N" or the count) covered and
    /// <paramref name="plus"/> written there instead, as the game writes it (light, a dark edge). A new picture.
    /// </summary>
    internal static Bitmap Relabel(Bitmap picture, string plus)
    {
        var copy = new Bitmap(picture.Width, picture.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(copy);
        g.DrawImage(picture, 0, 0, picture.Width, picture.Height);
        int w = picture.Width, h = picture.Height;
        // The corner's writing (light blue-white, a dark edge): only its pixels painted over with the slot's dark colour,
        // the item's own picture there left as it is.
        var corner = new Rectangle(w * 35 / 100, h - w * 46 / 100, w - w * 35 / 100 - w * 3 / 100, w * 43 / 100);
        int dr = 0, dg = 0, db = 0, dn = 0;
        for (int y = corner.Top; y < corner.Bottom; y++)
            for (int x = corner.Left; x < corner.Right; x++)
            {
                var p = copy.GetPixel(x, y);
                if (p.R + p.G + p.B < 90)
                    (dr, dg, db, dn) = (dr + p.R, dg + p.G, db + p.B, dn + 1);
            }
        var dark = dn > 0 ? Color.FromArgb(dr / dn, dg / dn, db / dn) : Color.FromArgb(20, 20, 22);
        var writing = new List<Point>();
        for (int y = corner.Top; y < corner.Bottom; y++)
            for (int x = corner.Left; x < corner.Right; x++)
            {
                var p = copy.GetPixel(x, y);
                if (p.B >= 120 && p.G >= 120 && p.B >= p.R + 20)
                    writing.Add(new Point(x, y));
            }
        // The writing and a pixel round it (its soft edge).
        var cover = new HashSet<Point>();
        foreach (var pt in writing)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (corner.Contains(pt.X + dx, pt.Y + dy))
                        cover.Add(new Point(pt.X + dx, pt.Y + dy));
        foreach (var pt in cover)
            copy.SetPixel(pt.X, pt.Y, dark);
        if (plus.Length == 0)
            return copy;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe UI", Math.Max(7f, w * 0.27f), FontStyle.Bold, GraphicsUnit.Pixel);
        var format = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Far };
        var box = new RectangleF(0, 0, w - w * 0.07f, h - w * 0.04f);
        using (var edge = new SolidBrush(Color.FromArgb(10, 10, 10)))
            foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1), (-1, 1), (1, -1) })
                g.DrawString(plus, font, edge, box with { X = box.X + dx, Y = box.Y + dy }, format);
        using (var text = new SolidBrush(Color.FromArgb(175, 232, 250)))
            g.DrawString(plus, font, text, box, format);
        return copy;
    }

    /// <summary>
    /// A page shown: each item in it known by its picture (the ones the bot learnt) and its number read (how many of a
    /// stack): the side panel tells them, a stack picked onto is known (not with the shop open: greyed).
    /// </summary>
    private void NameSlots(int page, Frame frame)
    {
        if (page is < 0 or >= ScreenInventory.Pages || !ScreenInventory.Open(frame) || ScreenShop.Open(frame))
            return;
        // Every slot where the map has it: the items picked up lie where the map put them; their pictures learnt by the
        // names the chat gave (a second look with the same picture makes it sure).
        bool sure = _bagMap.Agrees(page, (r, c) => ScreenInventory.Empty(frame, r, c));
        for (int r = 0; r < ScreenInventory.Rows; r++)
            for (int c = 0; c < ScreenInventory.Columns; c++)
            {
                if (ScreenInventory.Empty(frame, r, c))
                    continue;
                // A potion by its red / blue bottle (never sold: not in the pictures learnt).
                bool glowing = false;
                string? name = ScreenPotions.Inventory(frame, r, c).Kind switch
                {
                    PotionKind.Hp => "Kırmızı İksir",
                    PotionKind.Mp => "Mavi İksir",
                    _ => Icons.Find(ScreenItemIcon.Prints(frame, r, c), out glowing),
                };
                // Known only through a new item's glow (less sure: seen taking an axe for a bow): the name the chat gave
                // when the bot picked it up (kept over restarts) is kept instead.
                if (glowing && name != null && _bagMap.NameAt(page, r, c) is { } had && VisionIconBook.Base(had) != name)
                    name = null;
                // An item the bot picked up here: its picture learnt by the chat's name (once known, not again).
                if (_bagMap.PlacedName(page, r, c) is { } placed)
                {
                    if (name != null)
                        _bagMap.Learnt(page, r, c);
                    else if (sure && ScreenPotions.Inventory(frame, r, c).Kind == PotionKind.None)
                    {
                        var prints = ScreenItemIcon.Prints(frame, r, c);
                        if (Icons.Learn(placed, prints))
                        {
                            _bagMap.Learnt(page, r, c);
                            _log($"🖼 {VisionIconBook.Base(placed)} artık resminden tanınıyor (toplandığı yerden öğrenildi).");
                        }
                        name = Icons.Find(prints);
                    }
                }
                // A two slots high item (armour…) known in a slot whose lower one is empty, or the last row: not it.
                if (name != null && ScreenPotions.Inventory(frame, r, c).Kind == PotionKind.None
                    && (SekoBot.Bot.VisionItems.Find(name + "+0") ?? SekoBot.Bot.VisionItems.Find(name)) is { } info && SekoBot.Memory.CharacterProgress.TwoSlots(info.Vnum)
                    && (r + 1 >= ScreenInventory.Rows || ScreenInventory.Empty(frame, r + 1, c)))
                    name = null;
                _bagMap.Named(page, r, c, name, ScreenPotions.Count(frame, r, c));
                // The bot's item known by its picture: shown as what will be done with it at once (it showed "to sell"
                // till the bag was emptied: the user taught a spear and a bell worth little, both shown blue). Only when
                // every upgrade of it is judged alike (the picture doesn't tell its "+N"); one to keep is left to the bag.
                if (name != null && ScreenPotions.Inventory(frame, r, c).Kind == PotionKind.None && _bagMap.IsBot(page, r, c)
                    && !_bagMap.LowerHalf(page, r, c)
                    && SekoBot.Bot.VisionItems.JudgeBase(VisionIconBook.Base(name), Profile, VisionMarket) is { Stay: false } verdict)
                    _bagMap.Judged(page, r, c, verdict.Throw);
            }
        // The bot's slots now known judged again: one to keep ("Tut") or a potion is the user's from now on (2026-12-11:
        // a kept armour and two potions known by their pictures stayed the bot's, shown "satılacak").
        _bagMap.Rejudge(name => SekoBot.Bot.VisionItems.BagVerdict(name, Profile, VisionMarket));
    }

    /// <summary>A part of the frame as a picture of its own.</summary>
    internal static Bitmap? Cut(Frame frame, Rectangle box)
    {
        box.Intersect(new Rectangle(0, 0, frame.Width, frame.Height));
        if (box.Width <= 0 || box.Height <= 0)
            return null;
        var bmp = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, box.Width, box.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[box.Width * 4];
            for (int y = 0; y < box.Height; y++)
            {
                Buffer.BlockCopy(frame.Data, (box.Y + y) * frame.Stride + box.X * 4, row, 0, row.Length);
                for (int i = 3; i < row.Length; i += 4)
                    row[i] = 255;
                System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }
}
