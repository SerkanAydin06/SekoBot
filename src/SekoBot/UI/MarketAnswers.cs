using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>The market asked about from Telegram: "/ara dolunay +8" (who sells it, the cheapest first) and "/fiyat kutsama"
/// (its price over the days, as a picture). Read from the saved list: the game needn't be open.</summary>
internal static class MarketAnswers
{
    internal const int Most = 8;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    internal const string SearchUse = "🔎 Ne arayayım? Örnekler:\n/ara dolunay +8\n/ara küpe max hp\n/ara kutsama <5m";
    internal const string PriceUse = "📈 Hangi eşya? Örnek:\n/fiyat kutsama";

    /// <summary>The words behind the command.</summary>
    internal static string Words(string text) => string.Join(' ', text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1));

    public static string Search(ItemSearch search, IReadOnlyDictionary<string, ItemStats> stats, string typed, DateTime now)
    {
        if (ItemSearch.Read(typed).Words.Length == 0)
            return SearchUse;
        var (found, all) = search.Find(typed, Most);
        if (all == 0)
            return $"🔎 \"{typed}\": okunan dükkânlarda satan yok.";
        var text = new StringBuilder($"🔎 {typed} · {all.ToString("N0", Tr)} satış" + (all > found.Count ? $", en ucuz {found.Count} tanesi" : "") + "\n");
        foreach (var s in found)
        {
            text.Append($"\n{s.Name} — {BotEngine.MarketYang(s.UnitPrice)}{(s.Count > 1 ? $" (tanesi, {s.Count.ToString("N0", Tr)} adet)" : "")}");
            var usual = stats.GetValueOrDefault(MarketPrice.Key(s.Name, s.Bonuses));
            if (usual is { Agreed: true, Average: > 0 } u && 1 - s.UnitPrice / u.Average is var off && Math.Abs(off) >= 0.05)
                text.Append(off > 0 ? $" · %{off * 100:0} ucuz" : $" · %{-off * 100:0} pahalı");
            if (s.Bonuses.Length > 0)
                text.Append($"\n   {s.Bonuses}");
            text.Append($"\n   {s.Owner} · {Before(now - s.Seen)} okundu\n");
        }
        return text.ToString().TrimEnd();
    }

    internal static string Before(TimeSpan t) => t.TotalMinutes < 1 ? "şimdi" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} dk önce" : t.TotalHours < 48 ? $"{(int)t.TotalHours} sa önce" : $"{(int)t.TotalDays} gün önce";

    /// <summary>Which item "/fiyat" is about: of those found, the kind most often for sale (one without bonuses first).</summary>
    internal static string? Pick(ItemSearch search, string typed)
    {
        var (found, _) = search.Find(typed, int.MaxValue);
        string first = ItemSearch.Read(typed).Words.FirstOrDefault() ?? "";
        return found.GroupBy(s => MarketPrice.Key(s.Name, s.Bonuses), MarketBook.NameComparer)
            .OrderBy(g => g.First().Bonuses.Length > 0).ThenByDescending(g => g.Count()).FirstOrDefault()?.Key;
    }

    private const int W = 1080, H = 940, Pad = 44;

    /// <summary>The picture (JPEG).</summary>
    /// <param name="days">Days read, oldest first, with today's.</param>
    public static byte[] Picture(string key, IReadOnlyList<DayPrice> days, ItemStats? stats, MarketSales.SoldItem? sold, DateTime now)
    {
        string name = MarketPrice.NameOf(key), bonuses = key.Length > name.Length ? key[(name.Length + MarketPrice.BonusMark.Length)..] : "";
        using var picture = new Bitmap(W, H);
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);
            using var title = Px(44, true);
            using var sub = Px(27);
            using var tiny = Px(20, true);
            using var big = Px(38, true);
            using var axis = Px(22);
            Cells.Line(g, name, title, new Rectangle(Pad, 28, W - 2 * Pad, 56), Theme.Text);
            Cells.Line(g, (bonuses.Length > 0 ? bonuses + " · " : "") + $"{MarketServers.Current} pazarı · {now.ToString("d MMMM HH:mm", Tr)}", sub, new Rectangle(Pad, 84, W - 2 * Pad, 36), Theme.Muted);

            (string, string, string, Color)[] tiles =
            [
                ("PİYASA", stats is { Agreed: true, Average: > 0 } ? InsightForm.Short(stats.Average) : "belirsiz", stats != null ? $"{(stats.Sellers > 0 ? stats.Sellers : stats.Shops)} satıcı" : "", Theme.GoldLight),
                ("EN UCUZ", stats != null ? InsightForm.Short(stats.Min) : "—", stats?.MinSeller ?? "", Theme.Text),
                ("SATILDIĞI", sold != null ? InsightForm.Short(sold.Price) : "—", sold != null ? $"7 günde {sold.Sales.ToString("N0", Tr)} satış" : "satış kaydı yok", Theme.Green),
            ];
            float tw = (W - 2 * Pad - 2 * 18) / 3f;
            for (int i = 0; i < tiles.Length; i++)
            {
                var box = new RectangleF(Pad + i * (tw + 18), 144, tw, 150);
                Box(g, box);
                Cells.Line(g, tiles[i].Item1, tiny, new Rectangle((int)box.X + 22, (int)box.Y + 16, (int)tw - 36, 28), Theme.Faint);
                Cells.Line(g, tiles[i].Item2, big, new Rectangle((int)box.X + 22, (int)box.Y + 46, (int)tw - 36, 52), tiles[i].Item4);
                Cells.Line(g, tiles[i].Item3, axis, new Rectangle((int)box.X + 22, (int)box.Y + 104, (int)tw - 36, 32), Theme.Muted);
            }

            var card = new RectangleF(Pad, 320, W - 2 * Pad, H - 320 - 34);
            Box(g, card);
            Cells.Line(g, "GÜN GÜN", tiny, new Rectangle(Pad + 22, 336, 300, 30), Theme.Gold);
            int right = W - Pad - 22;
            Mark(g, tiny, ref right, "En ucuz ilan", Theme.Blue);
            Mark(g, tiny, ref right, "Piyasa fiyatı", Theme.Gold);
            var plot = new RectangleF(Pad + 130, 392, W - 2 * Pad - 160, H - 392 - 100);
            if (days.Count < 2)
                Cells.Line(g, "Çizgi için en az iki günlük kayıt gerekiyor.", sub, new Rectangle(Pad + 22, (int)plot.Y + 130, W - 2 * Pad - 44, 40), Theme.Muted);
            else
            {
                // A single silly price doesn't flatten the rest: up to three times the middle one.
                double middle = MarketPrice.Median([.. days.Select(d => d.Average).Order()]);
                double top = GrowthChart.Round(days.SelectMany(d => new[] { d.Average, d.Min }).Where(v => v <= middle * 3).DefaultIfEmpty(middle).Max() * 1.05);
                var first = Day(days[0]);
                double span = Math.Max(1, (Day(days[^1]) - first).TotalDays);
                float X(DayPrice d) => plot.X + (float)((Day(d) - first).TotalDays / span * plot.Width);
                float Y(double v) => plot.Bottom - (float)(Math.Min(v, top) / top * plot.Height);
                using (var line = new Pen(Theme.Border))
                    for (int i = 0; i <= 4; i++)
                    {
                        float y = plot.Bottom - plot.Height * i / 4;
                        g.DrawLine(line, plot.X, y, plot.Right, y);
                        Cells.Line(g, InsightForm.Short(top * i / 4), axis, new Rectangle(Pad + 10, (int)y - 16, 108, 32), Theme.Faint, right: true);
                    }
                int labels = Math.Min(6, days.Count);
                for (int i = 0; i < labels; i++)
                {
                    var d = days[(int)Math.Round(i * (days.Count - 1) / (double)Math.Max(1, labels - 1))];
                    TextRenderer.DrawText(g, Day(d).ToString("d MMM", Tr), axis, new Rectangle(Math.Min((int)X(d) - 70, W - Pad - 142), (int)plot.Bottom + 14, 140, 34), Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
                }
                Draw(d => d.Min, Theme.Blue, 3);
                Draw(d => d.Average, Theme.Gold, 5);

                void Draw(Func<DayPrice, double> of, Color color, float wide)
                {
                    PointF[] at = [.. days.Select(d => new PointF(X(d), Y(of(d))))];
                    using var pen = new Pen(color, wide) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawLines(pen, at);
                    using var fill = new SolidBrush(color);
                    foreach (var p in at.Length <= 31 ? at : at[^1..])
                        g.FillEllipse(fill, p.X - wide - 1, p.Y - wide - 1, 2 * wide + 2, 2 * wide + 2);
                }
            }
        }
        using var file = new MemoryStream();
        using var quality = new EncoderParameters(1);
        quality.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
        picture.Save(file, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), quality);
        return file.ToArray();
    }

    private static DateTime Day(DayPrice d) => DateTime.ParseExact(d.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Mark(Graphics g, Font font, ref int right, string text, Color color)
    {
        int w = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding).Width + 4;
        Cells.Line(g, text, font, new Rectangle(right - w, 336, w, 30), Theme.Muted);
        using var fill = new SolidBrush(color);
        g.FillEllipse(fill, right - w - 24, 344, 14, 14);
        right -= w + 48;
    }

    private static Font Px(float px, bool bold = false) => new("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    private static void Box(Graphics g, RectangleF r)
    {
        using var path = Theme.RoundRect(r, 18);
        using (var fill = new SolidBrush(Color.FromArgb(16, 20, 28)))
            g.FillPath(fill, path);
        using var pen = new Pen(Theme.Border, 1.5f);
        g.DrawPath(pen, path);
    }
}
