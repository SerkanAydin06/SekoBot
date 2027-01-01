using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>The items' pictures taken out of the shops opened anyway (no click more; see <see cref="ItemPictures"/>).</summary>
internal sealed partial class BotEngine
{
    private static readonly ItemPictures Pictures = new(Path.Combine(ProfileStore.Directory, ItemPictures.FolderName));
    /// <summary>At most this many slots of a shop looked at, and this long waited for a fresh picture of the game.</summary>
    private const int PictureSlotsMost = 40, PictureWaitMs = 500;
    private int _picturesNew, _picturesBusy, _picturesTried;
    private bool _picturesCut;
    private DateTime _picturesToldAt = DateTime.MinValue;

    /// <summary>Cuts the pictures still missing out of the open shop. Returns when the game's picture is taken (the shop
    /// may be closed then); the cutting itself goes on behind. An error here never stops the market watch.</summary>
    private async Task TakePicturesAsync(OpenShop shop, CancellationToken token)
    {
        if (Interlocked.Exchange(ref _picturesBusy, 1) == 1)
            return;
        bool handed = false;
        try
        {
            var slots = PictureSlots(shop);
            if (slots.Count == 0)
                return;
            long since = System.Diagnostics.Stopwatch.GetTimestamp();
            Frame? frame = null;
            for (int waited = 0; frame == null && waited < PictureWaitMs; waited += 40)
            {
                await Task.Delay(40, token);
                frame = WithLatestFrame(f => f.CreatedAt > since ? f.Clone() : null);
            }
            if (frame == null)
                return;
            // Still the same shop, drawn at the same place: the picture shows what memory said.
            if (ShopOpenNow()?.Id != shop.Id || !PictureSlots(shop).SequenceEqual(slots))
            {
                frame.Dispose();
                return;
            }
            handed = true;
            Background.Forget(Task.Run(() => CutPictures(frame, slots), CancellationToken.None), "Eşya resimleri");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            UI.LogFile.Append("Eşya resmi alınamadı: " + ex.Message);
        }
        finally
        {
            if (!handed)
                Interlocked.Exchange(ref _picturesBusy, 0);
        }
    }

    private readonly record struct PictureSlot(string Name, bool Stack, Rectangle At, int Cells, bool Numbered);

    private List<PictureSlot> PictureSlots(OpenShop shop)
    {
        var taken = shop.Items.Select(i => i.Slot).ToHashSet();
        var slots = new List<PictureSlot>();
        int size = 0;
        foreach (var item in shop.Items.OrderBy(i => i.Slot))
        {
            if (slots.Count >= PictureSlotsMost)
                break;
            // Every slot is as large as the first: the others' places are read only when their picture is wanted.
            string name = ItemBook.Get(item.Vnum)?.Name ?? "";
            if (name.Length == 0 || size > 0 && !Pictures.Wants(name, item.Count > 1, size))
                continue;
            Rectangle? at;
            lock (_worldGate)
                at = _world?.ShopSlotBounds(item.Slot, item.Vnum);
            if (at is not { } r)
                continue;
            size = r.Width;
            if (!Pictures.Wants(name, item.Count > 1, r.Width))
                continue;
            slots.Add(new PictureSlot(name, item.Count > 1, r, FreeBelow(item.Slot, taken), item.Count > 1 || BonusBook.BaseName(name) != name));
        }
        return slots;
    }

    /// <summary>The cells an item may reach down over: its own and the empty ones under it in the same grid (9 × 5).</summary>
    internal static int FreeBelow(int slot, IReadOnlySet<int> taken)
    {
        const int columns = 9;
        int row = (slot - 1) % GameWorldReader.ShopGridSlots / columns, cells = 1;
        while (cells < 3 && row + cells < GameWorldReader.ShopGridSlots / columns && !taken.Contains(slot + cells * columns))
            cells++;
        return cells;
    }

    private void CutPictures(Frame frame, List<PictureSlot> slots)
    {
        try
        {
            using (frame)
                foreach (var s in slots)
                {
                    _picturesTried++;
                    if (ItemPicture.Cut(frame, s.At, s.Cells, s.Numbered) is not { } picture)
                        continue;
                    _picturesCut = true;
                    if (Pictures.Take(s.Name, s.Stack, picture))
                        _picturesNew++;
                }
            // Never one: told once, not silently nothing (a small window's slots weren't known, 2026-12-23).
            if (!_picturesCut && _picturesTried is >= 300 and < 1_000_000)
            {
                _log($"🖼 {_picturesTried} yuvaya bakıldı, hiçbirinden eşya resmi alınamadı (yuva {slots[0].At.Width} px).");
                _picturesTried = 1_000_000;
            }
            if (_picturesNew > 0 && DateTime.Now - _picturesToldAt > TimeSpan.FromMinutes(10))
            {
                _log($"🖼 {_picturesNew} yeni eşya resmi alındı.");
                (_picturesNew, _picturesToldAt) = (0, DateTime.Now);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException or IndexOutOfRangeException)
        {
            UI.LogFile.Append("Eşya resmi yazılamadı: " + ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _picturesBusy, 0);
        }
    }
}
