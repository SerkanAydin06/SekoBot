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
            return any ? all : null;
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
        if (slot < 0 || slot >= _slotPictures.Length || Icons.Picture(name) is not { } picture)
            return;
        try
        {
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

    /// <summary>
    /// A page shown: each item in it known by its picture (the ones the bot learnt) and its number read (how many of a
    /// stack): the side panel tells them, a stack picked onto is known (not with the shop open: greyed).
    /// </summary>
    private void NameSlots(int page, Frame frame)
    {
        if (page is < 0 or >= ScreenInventory.Pages || !ScreenInventory.Open(frame) || ScreenShop.Open(frame))
            return;
        for (int r = 0; r < ScreenInventory.Rows; r++)
            for (int c = 0; c < ScreenInventory.Columns; c++)
            {
                if (ScreenInventory.Empty(frame, r, c))
                    continue;
                // A potion by its red / blue bottle (never sold: not in the pictures learnt).
                string? name = ScreenPotions.Inventory(frame, r, c).Kind switch
                {
                    PotionKind.Hp => "Kırmızı İksir",
                    PotionKind.Mp => "Mavi İksir",
                    _ => Icons.Find(ScreenItemIcon.Prints(frame, r, c)),
                };
                // A two slots high item (armour…) known in a slot whose lower one is empty, or the last row: not it.
                if (name != null && ScreenPotions.Inventory(frame, r, c).Kind == PotionKind.None
                    && (SekoBot.Bot.VisionItems.Find(name + "+0") ?? SekoBot.Bot.VisionItems.Find(name)) is { } info && SekoBot.Memory.CharacterProgress.TwoSlots(info.Vnum)
                    && (r + 1 >= ScreenInventory.Rows || ScreenInventory.Empty(frame, r + 1, c)))
                    name = null;
                _bagMap.Named(page, r, c, name, ScreenPotions.Count(frame, r, c));
            }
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
