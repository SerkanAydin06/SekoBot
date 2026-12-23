using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The main window's PAZAR page in BELLEK mode: what the watch does and found; without a game (or before anything was found)
/// what the saved list holds and its best deals, so the page is never empty.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>A line of the finds: a deal or a wanted item found, or one of the list's best deals.</summary>
    private sealed record FindLine(string Name, string Under, int Vnum, bool Bonused, string Price, string Verdict, Color Color, string Tip);

    private List<FindLine> _mFindRows = [];
    private (MarketBook Book, string Server, DateTime At, List<MarketForm.SaleRow> Best)? _mSaved;
    private bool _mReading;
    private DateTime _mReadAgainAt;

    /// <summary>The page's numbers (every 2 s at most).</summary>
    private void UpdateMarketDash()
    {
        if (DateTime.Now - _marketDashAt < TimeSpan.FromSeconds(2))
            return;
        _marketDashAt = DateTime.Now;
        var engine = _engine;
        bool scanning = engine?.ScanningMarket == true;
        bool watching = scanning && engine!.MarketWatching;
        var finds = engine?.MarketFindsNow().SelectMany(f => MarketBoard.EachFind(f.Text).Select(t => (f.At, Text: t))).Take(60).ToList() ?? [];
        ReadSavedMarket(engine, bestToo: finds.Count == 0);
        string server = MarketServers.Current;
        var saved = _mSaved is { } s && s.Server == server ? _mSaved : null;
        var book = engine?.CurrentMarket() ?? saved?.Book;
        _mState.Text = scanning ? engine!.MarketStatus
            : engine == null ? book == null ? "Oyun bağlı değil." : "Oyun bağlı değil · son okunan liste gösteriliyor"
            : $"Takip kapalı. Karakter pazar haritasındayken \"Sürekli takip\"e bas ({StartKey}).";
        _mState.ForeColor = watching ? Theme.Green : scanning ? Theme.Yellow : Theme.Muted;
        _mCard.CaptionRight = server + " sunucusu";

        var counts = engine?.MarketCounts ?? default;
        _mWatch.Show(
            new("refresh", "TUR", watching ? counts.Round.ToString() : "—", watching ? "sürüyor" : "takip kapalı", Theme.Blue),
            new("eye", "OKUNAN", counts.Read.ToString("N0"), "dükkân, bu takipte", Theme.Text),
            new("tag", "KELEPİR", counts.Deals.ToString("N0"), "bu takipte bulundu", Theme.Green),
            new("target", "ARANAN", counts.Wanted.ToString("N0"), _profile.MarketWanted.Count is > 0 and var n ? $"{n} ürün aranıyor" : "liste boş", Theme.Gold));
        var (onMap, never) = book?.Coverage() ?? (0, 0);
        var oldest = book?.OldestRead();
        _mList.Show(
            new("store", "DÜKKÂN", book == null ? "—" : (onMap > 0 ? onMap : book.Shops).ToString("N0"), "pazar listesinde", Theme.Blue),
            new("bag", "ÜRÜN", book == null ? "—" : book.Items.ToString("N0"), "satışta", Theme.Text),
            new("clock", "EN ESKİ BİLGİ", oldest is DateTime old ? Ago(old).Replace(" önce", "") : "—", "önce okundu", oldest is DateTime o && DateTime.Now - o > TimeSpan.FromHours(6) ? Theme.Yellow : Theme.Violet),
            new("search", "OKUNMAMIŞ", onMap > 0 ? never.ToString("N0") : "—", "dükkân", never > 0 ? Theme.Yellow : Theme.Muted));

        List<FindLine> rows;
        if (finds.Count > 0)
            rows = [.. finds.Select(f => LineOf(f.At, f.Text))];
        else
            rows = [.. (saved?.Best ?? []).Select(r => new FindLine(r.Sale.Name, r.Sale.Owner, r.Sale.Vnum, r.Sale.Bonuses.Length > 0, MarketForm.Each(r.Sale.UnitPrice),
                r.Off is double off ? MarketForm.Verdict(off, r.Guess).Text : "", Theme.Green, $"kâr {BotEngine.MarketYang(MarketForm.Gain(r))} yang · çift tıkla: bütün satışları"))];
        _mFindsCard.Caption = finds.Count > 0 || rows.Count == 0 ? "SON BULUNANLAR" : "LİSTEDEKİ EN KÂRLI KELEPİRLER";
        _mFindsCard.CaptionRight = rows.Count > 0 ? "çift tıkla: satışları" : "";
        if (_mFindRows.SequenceEqual(rows))
            return;
        _mFindRows = rows;
        _mFinds.SetCount(rows.Count);
        _mFinds.Invalidate();
    }

    private static FindLine LineOf(DateTime at, string text)
    {
        string time = at.ToString("HH:mm");
        if (MarketBoard.DealOf(text) is not { } d)
            return new FindLine(text, time, 0, false, "", "", Theme.Muted, text);
        return new FindLine(d.Name, $"{time} · {d.Seller}", 0, d.Bonuses.Length > 0, d.Price, d.Wanted ? "aranan" : d.Off + " ucuz", d.Wanted ? Theme.Gold : Theme.Green, text);
    }

    private void DrawMarketFind(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _mFindRows.Count)
            return;
        var f = _mFindRows[row];
        var family = _mFinds.Font.FontFamily;
        float size = _mFinds.Font.Size;
        using var name = new Font(family, size * 0.95f, FontStyle.Bold);
        using var small = new Font(family, size * 0.84f);
        using var pill = new Font(family, size * 0.82f, FontStyle.Bold);
        if (column == 0)
        {
            int icon = r.Height * 7 / 10, gap = Math.Max(4, r.Height / 6);
            if (f.Name.Length > 0)
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + (r.Height - icon) / 2f, icon, icon), f.Name, f.Vnum, f.Bonused);
            Cells.Two(g, new Rectangle(r.X + icon + gap, r.Y, r.Width - icon - gap, r.Height), f.Name, name, Theme.Text, f.Under, small, Theme.Muted);
            return;
        }
        if (f.Verdict.Length == 0)
        {
            Cells.Line(g, f.Price, name, r, Theme.GoldLight, right: true);
            return;
        }
        int h = pill.Height * 14 / 10, top = r.Y + (r.Height - h - name.Height) / 2;
        Cells.Line(g, f.Price, name, new Rectangle(r.X, top, r.Width, name.Height), Theme.GoldLight, right: true);
        Cells.Pill(g, f.Verdict, pill, new Rectangle(r.X, top + name.Height, r.Width, h), f.Color, right: true);
    }

    /// <summary>The saved list (no game) and its best deals, read on a worker: once, then every ten minutes at most.</summary>
    private void ReadSavedMarket(BotEngine? engine, bool bestToo)
    {
        string server = MarketServers.Current;
        if (_mReading || DateTime.Now < _mReadAgainAt || !bestToo && engine != null || _mSaved is { } s && s.Server == server && DateTime.Now - s.At < TimeSpan.FromMinutes(10))
            return;
        _mReading = true;
        var profile = _profile;
        Task.Run(() =>
        {
            MarketBook? book = engine?.CurrentMarket();
            var history = engine?.CurrentHistory();
            if (book == null && BotEngine.LatestMarketMap() is string map)
                (book, history) = (MarketBook.Load(BotEngine.MarketFolder, map), MarketHistory.Load(BotEngine.MarketFolder, map));
            if (book == null)
                return ((MarketBook, List<MarketForm.SaleRow>)?)null;
            var stats = book.Stats().DistinctBy(x => x.Name, MarketBook.NameComparer).ToDictionary(x => x.Name, MarketBook.NameComparer);
            return (book, MarketForm.BestDeals(book, stats, history, profile, 40));
        }).ContinueWith(task => PostUi(() =>
        {
            _mReading = false;
            if (task.IsCompletedSuccessfully && task.Result is { } read)
                _mSaved = (read.Item1, server, DateTime.Now, read.Item2);
            else
                _mReadAgainAt = DateTime.Now.AddMinutes(1);
            if (task.IsFaulted)
                WriteLog("Kayıtlı pazar listesi okunamadı: " + task.Exception?.InnerException?.Message);
        }), TaskScheduler.Default);
    }
}
