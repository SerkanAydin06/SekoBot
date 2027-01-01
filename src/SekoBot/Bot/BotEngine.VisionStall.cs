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
        Background.Forget(Task.Run(async () =>
        {
            string message;
            try { message = await ReadStallAsync(cts.Token); }
            catch (OperationCanceledException) { message = "🛒 Pazar okuma durduruldu (okunanlar kaydedildi)."; }
            catch (TimeoutException) { message = "🛒 Oyuna fare hareketi gönderilemedi; dükkân okunamadı."; }
            catch (Exception ex) { message = "🛒 Dükkân okunamadı: " + ex.Message; }
            _stallStatus = message;
            Volatile.Write(ref _stallReading, 0);
            _log(message);
            StallReadFinished?.Invoke(message);
        }), "Dükkân okuma");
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

    /// <summary>The shop open now read (when one is open), else the stalls on the screen one by one, the nearest first:
    /// clicked (the character walks there), its shop read when it opens, closed with its X; a stall that doesn't open in
    /// 6 s left. Ends when no stall is left on the screen (an opened one turns pale: not found again).</summary>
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
            async Task Send(BotAction action, int waitMs)
            {
                var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                input.Enqueue(action with { Completion = done });
                await done.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
                await Task.Delay(waitMs, token);
            }
            var size = WithLatestFrame(f => new Size(f.Width, f.Height));
            double s = size.Height / 1000.0;
            var close = new Point(size.Width / 2 + (int)Math.Round(394 * s), size.Height / 2 - (int)Math.Round(164 * s));
            bool OpenNow() => WithLatestFrame(ScreenStall.Open);
            if (OpenNow())
                return (await ReadOpenShop(Send, size, token)).Message;

            var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var failed = new List<Point>();
            int shops = 0, items = 0, misses = 0, closes = 0;
            string Summary(string why) => shops == 0
                ? "🛒 Hiçbir tezgâh okunamadı: " + why
                : $"🛒 Pazar: {shops} dükkân, {items} eşya okundu. {why}";
            while (true)
            {
                token.ThrowIfCancellationRequested();
                using var look = await FrameAfter(Stopwatch.GetTimestamp(), token);
                if (look == null)
                    return Summary("Oyunun resmi alınamadı.");
                if (ScreenStall.Open(look))
                {
                    if (++closes > 3)
                        return Summary("Dükkân penceresi kapatılamadı.");
                    await Send(new ClickAction(close), 500);
                    continue;
                }
                closes = 0;
                var stalls = ScreenStalls.Find(look).Where(p => !failed.Any(f => Math.Abs(f.X - p.X) < 30 * s && Math.Abs(f.Y - p.Y) < 30 * s)).ToList();
                if (stalls.Count == 0)
                    return Summary("Ekranda okunmamış tezgâh kalmadı.");
                if (misses >= 8)
                    return Summary("Üst üste 8 tezgâh açılamadı; durdu.");
                var stall = stalls[0];
                _stallStatus = $"🛒 Pazar: {shops} dükkân okundu · sıradaki tezgâha gidiliyor ({stalls.Count} tezgâh görünüyor)";
                await Send(new ClickAction(stall), 0);
                bool opened = false;
                for (int i = 0; i < 30 && !opened; i++)
                {
                    await Task.Delay(200, token);
                    opened = OpenNow();
                }
                if (!opened)
                {
                    failed.Add(stall);
                    misses++;
                    continue;
                }
                await Task.Delay(300, token);
                var shop = await ReadOpenShop(Send, size, token, owners);
                if (shop.Message.Length > 0)
                    _log(shop.Message);
                if (shop.Owner is { Length: > 0 } who)
                    owners.Add(who);
                if (shop.Items > 0)
                {
                    shops++;
                    items += shop.Items;
                    misses = 0;
                    // The character walked: the stalls left before are elsewhere on the screen now.
                    failed.Clear();
                }
                else
                {
                    failed.Add(stall);
                    misses++;
                }
                if (OpenNow())
                    await Send(new ClickAction(close), 600);
            }
        }
        finally
        {
            input.HoldFront = false;
        }
    }

    /// <summary>The shop open now read: every filled slot hovered, its box read. A shop of an owner in
    /// <paramref name="skip"/> (read already in this round: a pale stall clicked again) is not read again.</summary>
    private async Task<(string Message, string? Owner, int Items)> ReadOpenShop(Func<BotAction, int, Task> send, Size size, CancellationToken token,
        IReadOnlySet<string>? skip = null)
    {
        // The pointer on the window's title: no box shown (the screen every slot's is compared with).
        var title = new Point(size.Width / 2, size.Height / 2 - (int)Math.Round(162 * size.Height / 1000.0));
        await send(new HoverAction(title), 400);
        using var bare = await FrameAfter(Stopwatch.GetTimestamp(), token);
        if (bare == null || !ScreenStall.Open(bare) || bare.Width != size.Width || bare.Height != size.Height)
            return ("🛒 Dükkân penceresi kapandı; okunamadı.", null, 0);
        var owner = ScreenStall.Owner(await ScreenStall.Lines(ScreenStall.CutOwner(bare)));
        if (owner is { } known && skip?.Contains(known.Name) == true)
            return ("", known.Name, 0);
        var filled = Enumerable.Range(0, ScreenStall.Slots).Where(i => ScreenStall.Filled(bare, i)).ToList();
        _stallStatus = $"🛒 {owner?.Name ?? "Dükkân"}: {filled.Count} eşya okunuyor…";
        var items = new List<StallItem>();
        int missed = 0;
        foreach (int slot in filled)
        {
            token.ThrowIfCancellationRequested();
            var r = ScreenStall.Slot(size.Width, size.Height, slot);
            ShopItemRead? read = null;
            await send(new HoverAction(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)), 250);
            // The box comes in ~0,3 s (fading in: its digits not sure yet). The price taken when two pictures in a row
            // say the same (by the digits' shapes: the text reader lost or changed digits); the rest by the reader.
            long? last = null;
            Frame? lastShown = null;
            Rectangle lastBox = default;
            var until = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
            try
            {
                while (read == null && Stopwatch.GetTimestamp() < until)
                {
                    var shown = await FrameAfter(Stopwatch.GetTimestamp(), token);
                    if (shown == null)
                        break;
                    var box = ScreenStall.Box(bare, shown);
                    if (box == null && !ScreenStall.Open(shown))
                    {
                        shown.Dispose();
                        return Finish(owner, items, " (dükkân penceresi yarıda kapandı)");
                    }
                    long? price = box is { } b && ScreenStall.PriceRow(shown, b) is { } row ? ScreenPrice.Read(shown, row) : null;
                    lastShown?.Dispose();
                    (lastShown, lastBox) = (shown, box ?? default);
                    if (price != null && price == last)
                        read = ScreenStall.Parse(await ScreenStall.Lines(ScreenStall.Cut(shown, box!.Value)), price);
                    last = price;
                    await Task.Delay(120, token);
                }
                if (read == null && lastShown != null && _stallMissesSaved++ < 12)
                    SaveStallMiss(lastShown, lastBox, slot);
            }
            finally
            {
                lastShown?.Dispose();
            }
            if (read == null)
                missed++;
            else if (!ScreenStall.LowerHalf(items, slot, read))
                items.Add(new StallItem(slot, read.Name, read.Price, read.Count, read.Bonuses));
            _stallStatus = $"🛒 {owner?.Name ?? "Dükkân"}: {items.Count + missed}/{filled.Count} eşyaya bakıldı.";
        }
        await send(new HoverAction(title), 0);
        var done = Finish(owner, items, missed > 0 ? $" ({missed} eşyanın fiyatı okunamadı)" : "");
        _stallStatus = done.Message;
        return done;
    }

    private static int _stallMissesSaved;

    /// <summary>A box not read kept as a picture (ekran-uyumsuz\\pazar-okunamadi-*.png, a dozen at most a run of PARDUS):
    /// what went wrong can be seen.</summary>
    private static void SaveStallMiss(Frame shown, Rectangle box, int slot)
    {
        try
        {
            var at = box.Width > 0 ? Rectangle.Inflate(box, 10, 10) : new Rectangle(0, 0, shown.Width, shown.Height);
            RoadMap.SavePicture(shown, at, Path.Combine(WrongFolder, $"pazar-okunamadi-{DateTime.Now:HHmmss}-{slot}.png"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException) { }
    }

    private static (string Message, string? Owner, int Items) Finish((int Level, string Name)? owner, List<StallItem> items, string note)
    {
        if (items.Count == 0)
            return ("🛒 Dükkândaki hiçbir eşyanın fiyatı okunamadı." + note, owner?.Name, 0);
        var shop = new StallRead(owner?.Name ?? "", owner?.Level ?? 0, DateTime.Now, items);
        StallBook.Shared.Add(shop);
        string dearest = string.Join(", ", items.OrderByDescending(i => i.Price).Take(3).Select(i => $"{i.Name} {MarketBook.Yang(i.Price)}"));
        return ($"🛒 {(shop.Owner.Length > 0 ? shop.Owner : "Dükkân")}: {items.Count} eşyanın fiyatı okundu{note}. En pahalılar: {dearest}.", owner?.Name, items.Count);
    }
}
