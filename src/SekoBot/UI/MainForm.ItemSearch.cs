using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>The side panel's item search: what it looks through and what its buttons do.</summary>
internal sealed partial class MainForm
{
    private ItemSearchForm? _itemSearch;

    private void OpenItemSearch()
    {
        if (_itemSearch is { IsDisposed: false } open)
        {
            open.Activate();
            return;
        }
        if (_sidePanel is not { IsDisposed: false } panel)
            return;
        var form = _itemSearch = new ItemSearchForm(ItemSearchSource)
        {
            GoThere = sale => { GoToSale(sale); return ""; },
            WantIt = WantSale,
            OpenIt = sale => { OpenMarketWindow(); _marketWindow?.ShowItem(sale.Name); },
        };
        form.ShowOver(panel);
    }

    /// <summary>The list of the market now, or the one saved last (read away from the window's thread).</summary>
    private ItemSearchForm.Source ItemSearchSource()
    {
        var engine = _engine;
        var book = engine?.CurrentMarket();
        if (book == null && BotEngine.LatestMarketMap() is string map)
            book = MarketBook.Load(BotEngine.MarketFolder, map);
        var world = engine?.World;
        bool here = book != null && world?.MapName == book.Map;
        var stats = book?.Stats().DistinctBy(s => s.Name, MarketBook.NameComparer).ToDictionary(s => s.Name, MarketBook.NameComparer) ?? [];
        var bag = (world?.Progress?.Inventory ?? []).Where(i => i.Vnum > 0).GroupBy(i => i.Vnum).ToDictionary(g => g.Key, g => g.Sum(i => Math.Max(1, i.Count)));
        string note = book == null ? "Kayıtlı pazar listesi yok." : $"{MarketServers.Current} · {book.Shops:N0} dükkân, {book.Items:N0} ürün";
        return new(book, stats, here ? world!.Player : null, vnum => bag.GetValueOrDefault(vnum), note);
    }

    private string WantSale(MarketListing sale)
    {
        long max = (long)Math.Ceiling(sale.UnitPrice);
        var want = new MarketWant
        {
            Name = sale.Name, MaxPrice = max,
            Bonuses = [.. MarketPrice.Bonuses(sale.Bonuses).Select(b => new MarketBonus { Name = b.Kind, Min = b.Value })],
        };
        if (_profile.MarketWanted.Any(want.SameAs))
            return "Arananlarda zaten var.";
        _profile.MarketWanted.Add(want);
        SaveProfile();
        WriteLog($"🎯 Arananlara eklendi: {want.Label()} · tanesi {BotEngine.MarketYang(max)} yang ya da daha ucuza (yan panelden).");
        return $"Arananlara eklendi: en çok {BotEngine.MarketYang(max)}";
    }

    /// <summary>Walks to the shop; a scan or watch going on is stopped for it first.</summary>
    private async void GoToSale(MarketListing sale)
    {
        try
        {
            if (_engine is not { } engine)
            {
                WriteLog("Dükkâna gitmek için önce oyun bağlı olmalı.");
                return;
            }
            if (engine.ScanningMarket)
            {
                WriteLog($"🚶 {sale.Owner} dükkânına gitmek için pazar taraması durduruluyor.");
                engine.StopMarketScan();
                for (int waited = 0; waited < 15_000 && engine.ScanningMarket; waited += 200)
                    await Task.Delay(200);
            }
            if (!engine.StartGoToShop(sale.ShopId, sale.Name, out string error))
                WriteLog(error);
        }
        catch (Exception e)
        {
            WriteLog("Dükkâna gidilemedi: " + e.Message);
        }
    }
}
