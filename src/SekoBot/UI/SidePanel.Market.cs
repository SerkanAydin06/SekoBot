using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SekoBot.UI;

/// <summary>
/// The side panel in the market watch (the user 2026-12-18: "pazar modunda eşyalar ve harita ne alaka; bu kısmı çok daha
/// detaylı, şık, kullanışlı yapalım"): its tabs are Durum, Kelepir (every deal and wanted item found, with its price, the
/// market's, how much under, how many, the seller and when) and Fiyatlar (the prices falling and rising most and what the
/// items most sold go for).
/// </summary>
internal sealed partial class SidePanel
{
    private static readonly string[] MarketPages = ["Durum", "Kelepir", "Günlük", "Fiyatlar"];
    private static readonly string[] MarketPageIcons = ["grid", "spark", "list", "coin"];

    /// <summary>The market watch's tabs (not fishing, not the farm).</summary>
    private bool MarketTabs => _info.Board != null;

    private static TextFormatFlags LeftText => TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
    private static TextFormatFlags RightText => TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;

    /// <summary>A card's title strip: its icon, title, the note on the right and the line under; returns the first row's top.</summary>
    private float CardHead(Graphics g, RectangleF card, string icon, string title, string note, Font tiny)
    {
        float s = S, x = card.X + 10 * s, w = card.Width - 20 * s;
        Icons.Draw(g, icon, new RectangleF(x, card.Y + 7 * s, 13 * s, 13 * s), Theme.GoldLight, 1.7f);
        TextRenderer.DrawText(g, title, tiny, Rectangle.Round(new RectangleF(x + 18 * s, card.Y + 4 * s, w - 18 * s, 18 * s)), Theme.GoldLight, LeftText);
        TextRenderer.DrawText(g, note, tiny, Rectangle.Round(new RectangleF(x, card.Y + 4 * s, w, 18 * s)), Theme.Muted, RightText);
        using (var line = new Pen(Theme.Border))
            g.DrawLine(line, x, card.Y + 23 * s, x + w, card.Y + 23 * s);
        return card.Y + 26 * s;
    }

    /// <summary>A thin bar on the right of a list scrolled: where the rows shown are among all.</summary>
    private void ScrollThumb(Graphics g, RectangleF list, int first, int shown, int all)
    {
        if (all <= shown || shown <= 0)
            return;
        float s = S, h = Math.Max(16 * s, list.Height * shown / all), y = list.Y + (list.Height - h) * first / Math.Max(1, all - shown);
        using var b = new SolidBrush(Color.FromArgb(110, Theme.Muted));
        using var path = Theme.RoundRect(new RectangleF(list.Right - 3 * s, y, 3 * s, h), 1.5f * s);
        g.FillPath(b, path);
    }

    /// <summary>
    /// KELEPİR: every find of the watch, newest first, two lines each — the item (its bonuses under it, smaller) with how
    /// much under the market on the right; then its price, the market's, how many pieces, the seller and the time.
    /// </summary>
    private void DrawDeals(Graphics g, RectangleF area, MarketBoard b, Font bold, Font small, Font tiny)
    {
        float s = S;
        var deals = b.Finds.Select(f => (f, d: MarketBoard.DealOf(f.Text))).ToList();
        string note = b.DealsOn ? $"en az %{b.DealPercent} ucuz · {b.Deals} kelepir · {b.WantedHits} aranan" : $"{b.WantedHits} aranan · kelepir kapalı";
        Card(g, area);
        float top = CardHead(g, area, "spark", "KELEPİRLER", note, tiny);
        var list = new RectangleF(area.X + 10 * s, top + 2 * s, area.Width - 20 * s, area.Bottom - top - 8 * s);
        if (deals.Count == 0)
        {
            string empty = b.DealsOn
                ? $"Henüz kelepir çıkmadı.\n\nPiyasa fiyatından en az %{b.DealPercent} ucuz satılan eşya\nve aranan eşyalar burada listelenir."
                : "Kelepir bulma kapalı.\n\nPazar penceresinde \"Kelepirleri bildir\" açılınca\npiyasadan ucuz satılan eşyalar burada listelenir.\nAranan eşyalar yine gösterilir.";
            TextRenderer.DrawText(g, empty, small, Rectangle.Round(list), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        float rowH = 40 * s;
        int fit = Math.Max(1, (int)(list.Height / rowH));
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, deals.Count - fit));
        var clip = g.Clip;
        g.SetClip(list);
        for (int k = 0; k < fit && _scroll + k < deals.Count; k++)
        {
            var (find, d) = deals[_scroll + k];
            var row = new RectangleF(list.X, list.Y + k * rowH, list.Width - 6 * s, rowH);
            if (k % 2 == 1)
                using (var zebra = new SolidBrush(Color.FromArgb(14, Color.White)))
                    g.FillRectangle(zebra, row.X - 4 * s, row.Y, row.Width + 8 * s, row.Height);
            var top1 = new RectangleF(row.X, row.Y + 3 * s, row.Width, 17 * s);
            var top2 = new RectangleF(row.X, row.Y + 20 * s, row.Width, 17 * s);
            if (d == null)
            {
                TextRenderer.DrawText(g, MarketBoard.FindShort(find.Text), small, Rectangle.Round(top1), Theme.Text, LeftText);
                TextRenderer.DrawText(g, find.At.ToString("HH:mm"), small, Rectangle.Round(top2), Theme.Muted, RightText);
                continue;
            }
            Cells.Small(g, new RectangleF(row.X - 2 * s, row.Y + 6 * s, 28 * s, 28 * s), d.Name);
            CardClick(row, d.Name);
            top1 = top1 with { X = top1.X + 32 * s, Width = top1.Width - 32 * s };
            top2 = top2 with { X = top2.X + 32 * s, Width = top2.Width - 32 * s };
            // Line 1: the discount (or "aranan") as a badge on the right, the name (with its bonuses) on the left.
            string badge = d.Wanted ? "🎯 aranan" : d.Off;
            var badgeSize = TextRenderer.MeasureText(badge, bold);
            var badgeBox = new RectangleF(top1.Right - badgeSize.Width - 8 * s, top1.Y, badgeSize.Width + 8 * s, top1.Height);
            using (var path = Theme.RoundRect(badgeBox, 5 * s))
            using (var fill = new SolidBrush(Color.FromArgb(46, d.Wanted ? Theme.Green : Theme.Gold)))
                g.FillPath(fill, path);
            TextRenderer.DrawText(g, badge, bold, Rectangle.Round(badgeBox), d.Wanted ? Theme.Green : Theme.GoldLight,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            string name = d.Bonuses.Length > 0 ? $"{d.Name}  ✦ {d.Bonuses}" : d.Name;
            TextRenderer.DrawText(g, name, bold, Rectangle.Round(top1 with { Width = top1.Width - badgeBox.Width - 6 * s }), Theme.Text, LeftText);
            // Line 2: price against the market, pieces; seller and time on the right.
            string when = $"{d.Seller} · {find.At:HH:mm}";
            var whenSize = TextRenderer.MeasureText(when, small);
            string price = $"{d.Price} yang" + (d.Usual.Length > 0 ? $" · {(d.Poorer ? "zayıfı" : "piyasa")} {d.Usual}" : "") + (d.Count.Length > 0 ? $" · {d.Count} adet" : "");
            TextRenderer.DrawText(g, price, small, Rectangle.Round(top2 with { Width = top2.Width - whenSize.Width - 6 * s }), Theme.GoldLight, LeftText);
            TextRenderer.DrawText(g, when, small, Rectangle.Round(top2), Theme.Muted, RightText);
        }
        g.Clip = clip;
        ScrollThumb(g, list, _scroll, fit, deals.Count);
    }

    /// <summary>FİYATLAR' four views (the user: "hepsini yapalım"): the moves, the real sales, the bag's worth, the sellers.</summary>
    private static readonly string[] PriceViews = ["Hareket", "Satışlar", "Çantam", "Satıcılar"];
    private int _priceView;
    private readonly List<(RectangleF Area, int View)> _priceTabs = [];

    /// <summary>A click on one of FİYATLAR' view buttons: that view (true: the click was taken).</summary>
    private bool PriceTabClick(Point p)
    {
        if (_page != PageMap || !MarketTabs || _priceTabs.FirstOrDefault(t => t.Area.Contains(p)) is not { Area.Width: > 0 } hit)
            return false;
        if (_priceView != hit.View)
        {
            _priceView = hit.View;
            _scroll = 0;
            Invalidate();
        }
        return true;
    }

    private bool OverPriceTab(Point p) => _page == PageMap && MarketTabs && _priceTabs.Any(t => t.Area.Contains(p));

    /// <summary>FİYATLAR: the view buttons on top, then the view chosen.</summary>
    private void DrawPrices(Graphics g, RectangleF area, MarketBoard b, Font bold, Font small, Font tiny)
    {
        float s = S, barH = 26 * s, gap = 8 * s;
        _priceTabs.Clear();
        float w = (area.Width - 3 * 4 * s) / PriceViews.Length;
        for (int i = 0; i < PriceViews.Length; i++)
        {
            var r = new RectangleF(area.X + i * (w + 4 * s), area.Y, w, barH);
            bool on = i == _priceView;
            using (var path = Theme.RoundRect(r, 7 * s))
            {
                using var fill = new SolidBrush(on ? Color.FromArgb(60, Theme.Gold) : Color.FromArgb(120, Theme.Secondary));
                g.FillPath(fill, path);
                using var pen = new Pen(on ? Color.FromArgb(170, Theme.Gold) : Theme.Border);
                g.DrawPath(pen, path);
            }
            TextRenderer.DrawText(g, PriceViews[i], tiny, Rectangle.Round(r), on ? Theme.GoldLight : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            _priceTabs.Add((r, i));
        }
        var rest = new RectangleF(area.X, area.Y + barH + gap, area.Width, area.Height - barH - gap);
        switch (_priceView)
        {
            case 1: DrawSales(g, rest, b, bold, small, tiny); break;
            case 2: DrawBag(g, rest, b, bold, small, tiny); break;
            case 3: DrawSellers(g, rest, b, bold, small, tiny); break;
            default: DrawMoves(g, rest, b, bold, small, tiny); break;
        }
    }

    /// <summary>A card filling <paramref name="card"/> with a list in it: its title, then the rows that fit from
    /// <see cref="_scroll"/> on (each drawn by <paramref name="row"/>), a scroll bar, or <paramref name="empty"/>.</summary>
    private void ListCard(Graphics g, RectangleF card, string icon, string title, string note, int count, float rowH, string empty,
        Font small, Font tiny, Action<int, RectangleF> row, bool scrolls = true)
    {
        float s = S;
        Card(g, card);
        float top = CardHead(g, card, icon, title, note, tiny);
        var list = new RectangleF(card.X + 10 * s, top + 2 * s, card.Width - 20 * s, card.Bottom - top - 8 * s);
        if (count == 0)
        {
            TextRenderer.DrawText(g, empty, small, Rectangle.Round(list), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        int fit = Math.Max(1, (int)(list.Height / rowH));
        int first = 0;
        if (scrolls)
            first = _scroll = Math.Clamp(_scroll, 0, Math.Max(0, count - fit));
        var clip = g.Clip;
        g.SetClip(list);
        for (int k = 0; k < fit && first + k < count; k++)
        {
            var r = new RectangleF(list.X, list.Y + k * rowH, list.Width - 6 * s, rowH);
            if (k % 2 == 1)
                using (var zebra = new SolidBrush(Color.FromArgb(12, Color.White)))
                    g.FillRectangle(zebra, r.X - 4 * s, r.Y, r.Width + 8 * s, r.Height);
            row(first + k, r);
        }
        g.Clip = clip;
        if (scrolls)
            ScrollThumb(g, list, first, fit, count);
    }

    /// <summary>Right-aligned columns from the right edge of <paramref name="r"/>: each (text, width, colour, font);
    /// the name in what is left.</summary>
    private void ItemColumns(Graphics g, RectangleF r, string item, string name, Font font, Color color, params (string Text, float Width, Color Color, Font Font)[] cols)
    {
        float s = S, art = Math.Min(r.Height - 2 * s, 21 * s);
        Cells.Small(g, new RectangleF(r.X - 2 * s, r.Y + (r.Height - art) / 2, art, art), item);
        CardClick(r, item);
        Columns(g, r with { X = r.X + art + 3 * s, Width = r.Width - art - 3 * s }, name, font, color, cols);
    }

    /// <summary>Without a picture.</summary>
    private static void Columns(Graphics g, RectangleF r, string name, Font font, Color color, params (string Text, float Width, Color Color, Font Font)[] cols)
    {
        float right = r.Right;
        foreach (var (text, width, c, f) in cols)
        {
            TextRenderer.DrawText(g, text, f, Rectangle.Round(new RectangleF(right - width, r.Y, width, r.Height)), c, RightText);
            right -= width;
        }
        TextRenderer.DrawText(g, name, font, Rectangle.Round(new RectangleF(r.X, r.Y, right - r.X - 4, r.Height)), color, LeftText);
    }

    /// <summary>HAREKET: falling and rising most over about a week, then the items most sellers have.</summary>
    private void DrawMoves(Graphics g, RectangleF area, MarketBoard b, Font bold, Font small, Font tiny)
    {
        float s = S, gap = 8 * s, head = 26 * s, padY = 6 * s, rowH = 22 * s;
        var down = b.Down.Select(m => (m.Name, $"▼ %{-m.Change * 100:0}", MarketBoard.Short(m.Price), Theme.Green, m.Curve)).ToList();
        var up = b.Up.Select(m => (m.Name, $"▲ %{m.Change * 100:0}", MarketBoard.Short(m.Price), Tones.Of(Tone.Amber), m.Curve)).ToList();
        var hot = b.Popular ?? [];
        int downRows = Math.Clamp(down.Count, 1, 6), upRows = Math.Clamp(up.Count, 1, 6);
        float hotRoom = area.Height - 3 * (head + padY) - 2 * gap - (downRows + upRows) * rowH;
        while (hotRoom < 3 * rowH && (downRows > 1 || upRows > 1))
        {
            if (downRows >= upRows && downRows > 1) downRows--; else upRows--;
            hotRoom += rowH;
        }
        float y = area.Y;
        void Moving(string title, string icon, List<(string Name, string Change, string Price, Color Color, double[]? Curve)> rows, int count)
        {
            var card = new RectangleF(area.X, y, area.Width, head + count * rowH + padY);
            Card(g, card);
            float top = CardHead(g, card, icon, title, rows.Count > 0 ? "~7 gün · şimdiki fiyat" : "", tiny);
            float x = card.X + 10 * s, w = card.Width - 20 * s;
            if (rows.Count == 0)
                TextRenderer.DrawText(g, "Fiyat geçmişi birkaç gün sonra burada görünür", small, Rectangle.Round(new RectangleF(x, top, w, rowH)), Theme.Faint, LeftText);
            for (int k = 0; k < count && k < rows.Count; k++)
            {
                var (name, change, price, color, curve) = rows[k];
                ItemColumns(g, new RectangleF(x, top + k * rowH, w, rowH), name, name, small, Theme.Text, (price, 52 * s, Theme.Text, small), (change, 56 * s, color, small), ("", 50 * s, color, small));
                Cells.Curve(g, new RectangleF(x + w - 156 * s, top + (k + 0.32f) * rowH, 40 * s, rowH * 0.4f), curve, 1.3f * s);
            }
            y = card.Bottom + gap;
        }
        Moving("EN ÇOK DÜŞENLER", "down", down, downRows);
        Moving("EN ÇOK YÜKSELENLER", "bolt", up, upRows);
        ListCard(g, new RectangleF(area.X, y, area.Width, Math.Max(head + rowH + padY, area.Bottom - y)), "cart", "EN ÇOK SATIŞTA OLANLAR",
            hot.Count > 0 ? "satıcı · piyasa fiyatı" : "", hot.Count, rowH, "Pazar listesi dolunca burada", small, tiny,
            (i, r) =>
            {
                ItemColumns(g, r, hot[i].Name, hot[i].Name, small, Theme.Text, (MarketBoard.Short(hot[i].Price), 52 * s, Theme.GoldLight, bold), ($"{hot[i].Sellers}", 34 * s, Theme.Muted, small), ("", 50 * s, Theme.Muted, small));
                Cells.Curve(g, new RectangleF(r.Right - 134 * s, r.Y + 0.32f * r.Height, 40 * s, r.Height * 0.4f), hot[i].Curve, 1.3f * s);
            });
    }

    /// <summary>SATIŞLAR: what things really sold at over the week (against the asking price now), then the day's
    /// changes one by one (sold, price cut, price raised).</summary>
    private void DrawSales(Graphics g, RectangleF area, MarketBoard b, Font bold, Font small, Font tiny)
    {
        float s = S, gap = 8 * s, rowH = 22 * s;
        var sold = b.Sold ?? [];
        var changes = b.Changes ?? [];
        string waiting = "Satışlar, bir dükkân ikinci kez okununca anlaşılır:\nilk tur bitince (~1,5 saat) burada görünür.\n\nKaybolan ürün satıldı sayılır\n(satıcı geri çekmiş de olabilir).";
        var top = new RectangleF(area.X, area.Y, area.Width, (float)Math.Floor((area.Height - gap) * 0.58f));
        ListCard(g, top, "coin", "GERÇEK SATIŞ FİYATLARI", sold.Count > 0 ? "7 gün · satış · ilan · kez" : "", sold.Count, rowH, waiting, small, tiny, (i, r) =>
        {
            var x = sold[i];
            Color vs = x.Asked > 0 && x.Real < x.Asked * 0.85 ? Theme.Green : x.Asked > 0 && x.Real > x.Asked * 1.15 ? Tones.Of(Tone.Amber) : Theme.GoldLight;
            ItemColumns(g, r, x.Name, x.Name, small, Theme.Text, ($"{x.Sales}×", 30 * s, Theme.Muted, small),
                (x.Asked > 0 ? MarketBoard.Short(x.Asked) : "—", 48 * s, Theme.Muted, small), (MarketBoard.Short(x.Real), 52 * s, vs, bold));
        });
        var bottom = new RectangleF(area.X, top.Bottom + gap, area.Width, area.Bottom - top.Bottom - gap);
        ListCard(g, bottom, "list", "SON DEĞİŞİKLİKLER", changes.Count > 0 ? "24 saat" : "", changes.Count, rowH,
            "Satış ya da fiyat değişikliği görülmedi", small, tiny, (i, r) =>
            {
                var c = changes[i];
                (string mark, Color color, string right) = c.Kind switch
                {
                    SekoBot.Bot.MarketSale.Sold => ("✓", Theme.GoldLight, $"{MarketBoard.Short(c.Price)}{(c.Count > 1 ? $" ×{c.Count}" : "")}"),
                    SekoBot.Bot.MarketSale.Down => ("▼", Theme.Green, $"{MarketBoard.Short(c.Old)} → {MarketBoard.Short(c.Price)}"),
                    _ => ("▲", Tones.Of(Tone.Amber), $"{MarketBoard.Short(c.Old)} → {MarketBoard.Short(c.Price)}"),
                };
                TextRenderer.DrawText(g, mark, small, Rectangle.Round(r with { X = r.X - 3 * s, Width = 20 * s }), color, LeftText);
                ItemColumns(g, r with { X = r.X + 18 * s, Width = r.Width - 18 * s }, c.Name, $"{c.Name} · {c.Seller}", small, Theme.Text,
                    ($"{c.At:HH:mm}", 38 * s, Theme.Faint, small), (right, 92 * s, color, small));
            }, scrolls: false);
    }

    /// <summary>ÇANTAM: what the bag is worth at the market, then each kind of item: how many and their worth; under it
    /// the market price a piece, the cheapest for sale and a price to put it up at (a yang under the cheapest).</summary>
    private void DrawBag(Graphics g, RectangleF area, MarketBoard b, Font bold, Font small, Font tiny)
    {
        float s = S, gap = 8 * s;
        var bag = b.Bag ?? [];
        int priced = bag.Count(x => x.Price != null);
        var sum = new RectangleF(area.X, area.Y, area.Width, 56 * s);
        Card(g, sum);
        float top = CardHead(g, sum, "bag", "ÇANTANIN PAZAR DEĞERİ", bag.Count > 0 ? $"{bag.Count} çeşit · {bag.Count - priced} fiyatsız" : "", tiny);
        var value = new RectangleF(sum.X + 10 * s, top, sum.Width - 20 * s, sum.Bottom - top - 4 * s);
        using (var big = PanelFont(11f, FontStyle.Bold))
            TextRenderer.DrawText(g, bag.Count > 0 ? $"≈ {SekoBot.Bot.MarketBook.Yang(bag.Sum(x => x.Worth))} yang" : "—", big, Rectangle.Round(value), Theme.GoldLight, LeftText);
        TextRenderer.DrawText(g, "en ucuz ilanın fiyatıyla", small, Rectangle.Round(value), Theme.Faint, RightText);
        var list = new RectangleF(area.X, sum.Bottom + gap, area.Width, area.Bottom - sum.Bottom - gap);
        ListCard(g, list, "coin", "EŞYALARIN", bag.Count > 0 ? "değer · öneri: en ucuzdan 1 yang az" : "", bag.Count, 38 * s,
            "Çanta okunamadı (oyun açık ve karakter girişte olmalı)", small, tiny, (i, r) =>
            {
                var x = bag[i];
                Cells.Small(g, new RectangleF(r.X - 2 * s, r.Y + 5 * s, 28 * s, 28 * s), x.Name);
                CardClick(r, x.Name);
                r = r with { X = r.X + 32 * s, Width = r.Width - 32 * s };
                var r1 = r with { Y = r.Y + 2 * s, Height = 17 * s };
                var r2 = r with { Y = r.Y + 19 * s, Height = 17 * s };
                Columns(g, r1, x.Count > 1 ? $"{x.Name}  ×{x.Count}" : x.Name, bold, Theme.Text,
                    (x.Price != null ? (x.Estimated ? "≈" : "") + MarketBoard.Short(x.Worth) : "fiyatsız", 70 * s, x.Price != null ? Theme.GoldLight : Theme.Faint, bold));
                string line = x.Price is double p ? $"piyasa {(x.Estimated ? "≈" : "")}{MarketBoard.Short(p)}" : "pazarda fiyatı yok";
                if (x.Cheapest is double c)
                    line += $" · en ucuz {MarketBoard.Short(c)} ({x.CheapSeller})";
                Columns(g, r2, line, small, Theme.Muted, (x.Suggest is double sg ? $"öneri {SekoBot.Bot.MarketBook.Yang(sg)}" : "", 96 * s, Theme.Green, small));
            });
    }

    /// <summary>SATICILAR: who sells cheapest (items at least 20 % under the market price, and by how much on average)
    /// and who cut prices in the last day.</summary>
    private void DrawSellers(Graphics g, RectangleF area, MarketBoard b, Font bold, Font small, Font tiny)
    {
        float s = S;
        var sellers = b.Sellers ?? [];
        ListCard(g, area, "user", "UCUZ SATANLAR", sellers.Count > 0 ? "ucuz · ortalama · ▼ 24 sa" : "", sellers.Count, 19 * s,
            "Piyasadan %20+ ucuz satan ya da fiyat düşüren satıcı yok", small, tiny, (i, r) =>
            {
                var x = sellers[i];
                Columns(g, r, $"{x.Owner} · Sv {x.Level}", small, Theme.Text,
                    (x.Downs > 0 ? $"{x.Downs}▼" : "", 34 * s, Theme.Green, small),
                    (x.Cheap > 0 ? $"%{x.Off * 100:0}" : "", 40 * s, Theme.GoldLight, small),
                    (x.Cheap > 0 ? $"{x.Cheap}/{x.Items}" : "", 48 * s, Theme.Text, bold));
            });
    }
}
