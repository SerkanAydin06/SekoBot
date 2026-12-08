using SekoBot.Capture;
using SekoBot.Input;
using SekoBot.Native;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode: an item's picture taught by the user (the user: "2. envanter 4. satır 2. sütun diye seçicem … tanı diye
/// bi buton olacak … bot oyuna geçecek envanteri açacak ve benim söylediğim yere bakacak o itemin resmini tarayıp").
/// With the bot stopped: the game brought to the front, the inventory opened on the page, the slot's picture taken, the
/// inventory closed again if it was closed. The user then says whether it is the item (<see cref="VisionIconBook.Teach"/>).
/// </summary>
internal sealed partial class BotEngine
{
    /// <summary>A slot's picture as taken for teaching: what is shown to the user and what is learnt.</summary>
    internal sealed record TaughtSlot(Bitmap Picture, float[][] Prints, bool Empty);

    private int _teaching;

    /// <summary>The slot looked at in the game (page, row, column from 0; two slots high: a tall item). Null and why not.</summary>
    public async Task<(TaughtSlot? Slot, string? Why)> LookAtSlot(int page, int row, int column, bool tall)
    {
        if (BotRunning)
            return (null, "Önce botu durdur; eşya tanıtma bot dururken yapılır.");
        if (page is < 0 or >= ScreenInventory.Pages || row is < 0 or >= ScreenInventory.Rows || column is < 0 or >= ScreenInventory.Columns)
            return (null, "Envanter, satır ya da sütun yanlış.");
        if (tall && row + 1 >= ScreenInventory.Rows)
            return (null, "2 yer kaplayan eşya en alt satırda olamaz.");
        if (WithLatestFrame(f => (object)f) == null || !Win32.IsWindow(_window.Handle))
            return (null, "Oyun penceresi görünmüyor; önce oyuna bağlan.");
        if (Interlocked.Exchange(ref _teaching, 1) == 1)
            return (null, "Zaten bir eşyaya bakılıyor.");
        var keys = Profile.Keys;
        using var input = new InputExecutor(_window, false, _log, () => null, () => null, _ => { }, _ => { });
        try
        {
            input.HoldFront = true;
            // The game in front before the first key (PARDUS's window is in front now: the key would go to it).
            for (int i = 0; i < 20 && Win32.GetForegroundWindow() != _window.Handle; i++)
            {
                if (i == 3)
                    Win32.SetForegroundWindow(_window.Handle);
                await Task.Delay(100);
            }
            if (Win32.GetForegroundWindow() != _window.Handle)
                return (null, "Oyun öne alınamadı; oyunun penceresine bir kez tıklayıp yeniden \"Tanı\"ya bas.");
            await Task.Delay(300);
            async Task Do(BotAction action, int waitMs)
            {
                var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                input.Enqueue(action with { Completion = done });
                await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
                await Task.Delay(waitMs);
            }
            bool Open() => WithLatestFrame(ScreenInventory.Open);
            bool wasOpen = Open();
            if (!wasOpen)
            {
                await Do(new KeyTapAction(keys.Inventory), 300);
                for (int i = 0; i < 15 && !Open(); i++)
                    await Task.Delay(100);
                if (!Open())
                    return (null, $"Envanter açılmadı ({keys.Inventory} tuşu). Oyunun önde olduğundan emin ol.");
            }
            var size = WithLatestFrame(f => new Size(f.Width, f.Height));
            await Do(new ClickAction(ScreenInventory.Tab(size.Width, size.Height, page)), 900);
            var slot = WithLatestFrame(frame =>
            {
                if (!ScreenInventory.Open(frame) || frame.Width != size.Width || frame.Height != size.Height)
                    return null;
                int px = (int)Math.Round(58 * frame.Height / 1000.0);
                var corner = ScreenInventory.Corner(frame.Width, frame.Height, row, column);
                if (Cut(frame, new Rectangle(corner.X, corner.Y, px, tall ? 2 * px : px)) is not { } picture)
                    return null;
                return new TaughtSlot(picture, ScreenItemIcon.Prints(frame, row, column), ScreenInventory.Empty(frame, row, column));
            });
            // The first page shown again (the game opens the page last shown: the bot's looks expect the first).
            if (page != 0)
                await Do(new ClickAction(ScreenInventory.Tab(size.Width, size.Height, 0)), 300);
            if (!wasOpen && Open())
                await Do(new KeyTapAction(keys.Inventory), 200);
            return slot == null ? (null, "Envanterin resmi alınamadı (pencere kapandı ya da boyutu değişti).") : (slot, null);
        }
        catch (TimeoutException)
        {
            return (null, "Oyuna tuş / tıklama gönderilemedi.");
        }
        finally
        {
            input.HoldFront = false;
            Volatile.Write(ref _teaching, 0);
        }
    }
}
