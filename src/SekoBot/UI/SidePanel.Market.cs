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

    /// <summary>
    /// FİYATLAR: the prices falling most and rising most over about a week, then what the items most sold go for now
    /// (the market price, the usual range, how many sellers). The rising and falling cards take what they have (up to 8
    /// rows), the most sold the rest; the wheel scrolls the most sold.
    /// </summary>
    private void DrawPrices(Graphics g, RectangleF area, MarketBoard b, Font bold, Font small, Font tiny)
    {
        float s = S, gap = 8 * s, head = 26 * s, padY = 6 * s, rowH = 19 * s;
        var down = b.Down.Select(m => (m.Name, $"▼ %{-m.Change * 100:0}", MarketBoard.Short(m.Price), Theme.Green)).ToList();
        var up = b.Up.Select(m => (m.Name, $"▲ %{m.Change * 100:0}", MarketBoard.Short(m.Price), Tones.Of(Tone.Amber))).ToList();
        var hot = b.Popular ?? [];
        int downRows = Math.Clamp(down.Count, 1, 8), upRows = Math.Clamp(up.Count, 1, 8);
        float hotRoom = area.Height - 3 * (head + padY) - 2 * gap - (downRows + upRows) * rowH;
        // A small screen: the moving cards give rows to the most sold first (three of those at least).
        while (hotRoom < 3 * rowH && (downRows > 1 || upRows > 1))
        {
            if (downRows >= upRows && downRows > 1) downRows--; else upRows--;
            hotRoom += rowH;
        }
        float y = area.Y;
        void Moving(string title, string icon, List<(string Name, string Change, string Price, Color Color)> rows, int count)
        {
            var card = new RectangleF(area.X, y, area.Width, head + count * rowH + padY);
            Card(g, card);
            float top = CardHead(g, card, icon, title, rows.Count > 0 ? "~7 gün · şimdiki fiyat" : "", tiny);
            float x = card.X + 10 * s, w = card.Width - 20 * s;
            if (rows.Count == 0)
                TextRenderer.DrawText(g, "Fiyat geçmişi birkaç gün sonra burada görünür", small, Rectangle.Round(new RectangleF(x, top, w, rowH)), Theme.Faint, LeftText);
            for (int k = 0; k < count && k < rows.Count; k++)
            {
                var (name, change, price, color) = rows[k];
                var row = new RectangleF(x, top + k * rowH, w, rowH);
                float priceW = 52 * s, changeW = 62 * s;
                TextRenderer.DrawText(g, price, small, Rectangle.Round(row), Theme.Text, RightText);
                TextRenderer.DrawText(g, change, small, Rectangle.Round(row with { Width = row.Width - priceW }), color, RightText);
                TextRenderer.DrawText(g, name, small, Rectangle.Round(row with { Width = row.Width - priceW - changeW }), Theme.Text, LeftText);
            }
            y = card.Bottom + gap;
        }
        Moving("EN ÇOK DÜŞENLER", "down", down, downRows);
        Moving("EN ÇOK YÜKSELENLER", "bolt", up, upRows);

        // The most sold: name, sellers, the usual range and the market price.
        var hotCard = new RectangleF(area.X, y, area.Width, Math.Max(head + rowH + padY, area.Bottom - y));
        Card(g, hotCard);
        float hotTop = CardHead(g, hotCard, "cart", "EN ÇOK SATILANLAR", hot.Count > 0 ? "satıcı · piyasa fiyatı" : "", tiny);
        float hx = hotCard.X + 10 * s, hw = hotCard.Width - 20 * s;
        var list = new RectangleF(hx, hotTop, hw, hotCard.Bottom - hotTop - padY);
        if (hot.Count == 0)
        {
            TextRenderer.DrawText(g, "Pazar listesi dolunca en çok satılan eşyalar burada", small, Rectangle.Round(new RectangleF(hx, hotTop, hw, rowH)), Theme.Faint, LeftText);
            return;
        }
        int fit = Math.Max(1, (int)(list.Height / rowH));
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, hot.Count - fit));
        for (int k = 0; k < fit && _scroll + k < hot.Count; k++)
        {
            var h = hot[_scroll + k];
            var row = new RectangleF(hx, hotTop + k * rowH, hw - 6 * s, rowH);
            float priceW = 52 * s, sellersW = 34 * s;
            TextRenderer.DrawText(g, MarketBoard.Short(h.Price), bold, Rectangle.Round(row), Theme.GoldLight, RightText);
            TextRenderer.DrawText(g, $"{h.Sellers}", small, Rectangle.Round(row with { Width = row.Width - priceW }), Theme.Muted, RightText);
            TextRenderer.DrawText(g, h.Name, small, Rectangle.Round(row with { Width = row.Width - priceW - sellersW }), Theme.Text, LeftText);
        }
        ScrollThumb(g, list, _scroll, fit, hot.Count);
    }
}
