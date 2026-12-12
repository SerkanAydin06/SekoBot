using System.Diagnostics;
using SekoBot.Capture;
using SekoBot.Input;
using SekoBot.Native;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode, the market (the user, 2026-12-12: "pazarı tek tek kontrol edip tüm ürünlerin fiyatlarını alıcaz"),
/// its first step: the shop the user opened in the game read. With the farm stopped: the pointer taken over every
/// filled slot in turn; the item's box (shown only then) found as what turned dark against the screen with the pointer
/// on the window's title, and read with Windows' text reader: name, bonuses, "Satış Fiyatı". The shop kept in
/// <see cref="StallBook"/> (by its owner, the newest reading replacing the older).
/// </summary>
internal sealed partial class BotEngine
{
    private int _stallReading;
    private CancellationTokenSource? _stallCts;
    private string _stallStatus = "";

    public bool ReadingStall => Volatile.Read(ref _stallReading) == 1;
    public string StallStatus => _stallStatus;

    /// <summary>A shop reading done (its message: how it went).</summary>
    public event Action<string>? StallReadFinished;

    public void StopStallRead() => _stallCts?.Cancel();

    /// <summary>Starts reading the shop open in the game. False and why not when it can't start.</summary>
    public bool StartStallRead(out string error)
    {
        error = BotRunning ? "Önce farm botunu durdur."
            : GameMinimized ? "Oyun simge durumunda; önce oyunu aç."
            : WithLatestFrame(f => (object)f) == null || !Win32.IsWindow(_window.Handle) ? "Oyun penceresi görünmüyor; önce oyuna bağlan."
            : WithLatestFrame(ScreenStall.Open) != true ? "Oyunda açık bir dükkân görünmüyor; önce bir dükkâna tıklayıp aç."
            : "";
        if (error.Length > 0)
            return false;
        if (Interlocked.Exchange(ref _stallReading, 1) == 1)
        {
            error = "Dükkân zaten okunuyor.";
            return false;
        }
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _stallCts = cts;
        _ = Task.Run(async () =>
        {
            string message;
            try { message = await ReadStallAsync(cts.Token); }
            catch (OperationCanceledException) { message = "🛒 Dükkân okuma durduruldu."; }
            catch (TimeoutException) { message = "🛒 Oyuna fare hareketi gönderilemedi; dükkân okunamadı."; }
            catch (Exception ex) { message = "🛒 Dükkân okunamadı: " + ex.Message; }
            _stallStatus = message;
            Volatile.Write(ref _stallReading, 0);
            _log(message);
            StallReadFinished?.Invoke(message);
        });
        return true;
    }

    /// <summary>The newest frame taken after <paramref name="since"/> (a Stopwatch time), copied; null: none came in 3 s.</summary>
    private async Task<Frame?> FrameAfter(long since, CancellationToken token)
    {
        for (int i = 0; i < 60; i++)
        {
            if (WithLatestFrame(f => f.CreatedAt > since ? f.Clone() : null) is { } frame)
                return frame;
            await Task.Delay(50, token);
        }
        return null;
    }

    private async Task<string> ReadStallAsync(CancellationToken token)
    {
        using var input = new InputExecutor(_window, false, _log, () => null, () => null, _ => { }, _ => { });
        try
        {
            input.HoldFront = true;
            for (int i = 0; i < 20 && Win32.GetForegroundWindow() != _window.Handle; i++)
            {
                if (i == 3)
                    Win32.SetForegroundWindow(_window.Handle);
                await Task.Delay(100, token);
            }
            if (Win32.GetForegroundWindow() != _window.Handle)
                return "🛒 Oyun öne alınamadı; oyunun penceresine bir kez tıklayıp yeniden dene.";
            async Task Hover(Point at, int waitMs)
            {
                var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                input.Enqueue(new HoverAction(at) { Completion = done });
                await done.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
                await Task.Delay(waitMs, token);
            }
            var size = WithLatestFrame(f => new Size(f.Width, f.Height));
            // The pointer on the window's title: no box shown (the screen every slot's is compared with).
            var title = new Point(size.Width / 2, size.Height / 2 - (int)Math.Round(162 * size.Height / 1000.0));
            await Hover(title, 400);
            using var bare = await FrameAfter(Stopwatch.GetTimestamp(), token);
            if (bare == null || !ScreenStall.Open(bare) || bare.Width != size.Width || bare.Height != size.Height)
                return "🛒 Dükkân penceresi kapandı; okunamadı.";
            var owner = ScreenStall.Owner(await ScreenStall.Lines(ScreenStall.CutOwner(bare)));
            var filled = Enumerable.Range(0, ScreenStall.Slots).Where(i => ScreenStall.Filled(bare, i)).ToList();
            _stallStatus = $"🛒 {owner?.Name ?? "Dükkân"}: {filled.Count} eşya okunuyor…";
            _log(_stallStatus);
            var items = new List<StallItem>();
            int missed = 0;
            foreach (int slot in filled)
            {
                token.ThrowIfCancellationRequested();
                var r = ScreenStall.Slot(size.Width, size.Height, slot);
                ShopItemRead? read = null;
                // Twice at most: the box may come late (seen ~0,3 s).
                for (int attempt = 0; attempt < 2 && read == null; attempt++)
                {
                    await Hover(new Point(r.X + r.Width / 2, r.Y + r.Height / 2), attempt == 0 ? 350 : 700);
                    using var shown = await FrameAfter(Stopwatch.GetTimestamp(), token);
                    if (shown == null || !ScreenStall.Open(shown) && ScreenStall.Box(bare, shown) == null)
                        return Finish(owner, items, " (dükkân penceresi yarıda kapandı)");
                    if (ScreenStall.Box(bare, shown) is { } box)
                        read = ScreenStall.Parse(await ScreenStall.Lines(ScreenStall.Cut(shown, box)));
                }
                if (read == null)
                    missed++;
                else if (!ScreenStall.LowerHalf(items, slot, read))
                    items.Add(new StallItem(slot, read.Name, read.Price, read.Count, read.Bonuses));
                _stallStatus = $"🛒 {owner?.Name ?? "Dükkân"}: {items.Count + missed}/{filled.Count} eşyaya bakıldı.";
            }
            await Hover(title, 0);
            return Finish(owner, items, missed > 0 ? $" ({missed} eşyanın fiyatı okunamadı)" : "");
        }
        finally
        {
            input.HoldFront = false;
        }
    }

    private static string Finish((int Level, string Name)? owner, List<StallItem> items, string note)
    {
        if (items.Count == 0)
            return "🛒 Dükkândaki hiçbir eşyanın fiyatı okunamadı." + note;
        var shop = new StallRead(owner?.Name ?? "", owner?.Level ?? 0, DateTime.Now, items);
        StallBook.Shared.Add(shop);
        string cheapest = string.Join(", ", items.OrderByDescending(i => i.Price).Take(3).Select(i => $"{i.Name} {MarketBook.Yang(i.Price)}"));
        return $"🛒 {(shop.Owner.Length > 0 ? shop.Owner : "Dükkân")}: {items.Count} eşyanın fiyatı okundu{note}. En pahalılar: {cheapest}.";
    }
}
