using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using SekoBot.Bot;
using SekoBot.Update;

namespace SekoBot.UI;

/// <summary>
/// The bots' day as one picture for the phone ("/rapor" on Telegram, and by itself in the morning): what all of them earned,
/// hour by hour, and each one's line. Made on the computer that keeps every bot's history (<see cref="Growth"/>).
/// </summary>
internal static class ReportPicture
{
    internal const int W = 1080, Pad = 44;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>"dün", "hafta", "ay", "toplam" behind the command; else today.</summary>
    internal static Growth.Span SpanOf(string words) => words.Trim().ToLower(Tr) switch
    {
        "dün" or "dun" => Growth.Span.Yesterday, "hafta" or "haftalık" or "haftalik" or "7" or "7 gün" => Growth.Span.Week, "ay" or "aylık" or "aylik" or "30" or "30 gün" => Growth.Span.Month,
        "toplam" or "tüm" or "tum" or "tümü" or "tumu" or "hepsi" or "genel" => Growth.Span.All, _ => Growth.Span.Today,
    };

    internal static string TitleOf(Growth.Span span, DateTime now) => span switch
    {
        Growth.Span.Today => now.ToString("d MMMM dddd", Tr) + " · şu ana kadar", Growth.Span.Yesterday => now.AddDays(-1).ToString("d MMMM dddd", Tr),
        Growth.Span.Week => "Son 7 gün", Growth.Span.All => "Toplam · kayıtların başından beri", _ => "Son 30 gün",
    };

    /// <summary>Under the picture on Telegram: the other spans.</summary>
    internal static readonly TelegramButton[][] Buttons =
        [[new("Bugün", "rapor bugün"), new("Dün", "rapor dün"), new("Hafta", "rapor hafta")], [new("Ay", "rapor ay"), new("Toplam", "rapor toplam")]];

    /// <summary>Where the bars begin (and the last one ends), and how their row is called: an hour or a day each; the whole time by
    /// days, weeks or months, whichever still fits.</summary>
    internal static (DateTime[] Edges, string Head, string Format) Bars(Growth.Span span, DateTime now, DateTime first)
    {
        var (from, to, hourly) = Growth.Range(span, now);
        if (hourly)
            return ([.. Enumerable.Range(0, 25).Select(i => from.AddHours(i))], "SAAT SAAT", "HH");
        if (span == Growth.Span.All)
            from = first.Date < to ? first.Date : now.Date;
        int days = (int)(to - from).TotalDays;
        if (days <= 31)
            return ([.. Enumerable.Range(0, days + 1).Select(i => from.AddDays(i))], "GÜN GÜN", days > 10 ? "d MMM" : "ddd d");
        if (days <= Growth.KeepDays)
            return ([.. Enumerable.Range(0, (days + 6) / 7 + 1).Select(i => from.AddDays(i * 7))], "HAFTA HAFTA", "d MMM");
        var month = new DateTime(from.Year, from.Month, 1);
        int months = (now.Year - month.Year) * 12 + now.Month - month.Month + 1;
        return ([.. Enumerable.Range(0, months + 1).Select(i => month.AddMonths(i))], "AY AY", months > 12 ? "MM.yy" : "MMM");
    }

    private static string Clock(double minutes) => $"{(int)(minutes / 60)}:{(int)(minutes % 60):00}";

    /// <summary>The picture (JPEG); null when nobody worked then.</summary>
    /// <param name="killers">Who killed us in that time and how often.</param>
    public static byte[]? Make(SortedDictionary<string, Growth> all, Growth.Span span, DateTime now, IReadOnlyList<(string Name, int Times)> killers)
    {
        var (from, to, _) = Growth.Range(span, now);
        // A colour each for those shown (the same whichever is first): the book holds characters no longer played.
        var rows = all.Select(a => (Name: a.Key, Sum: Growth.SumOf(a.Value.Within(from, to)), Potions: a.Value.PotionsIn(from, to), Of: a.Value))
            .Where(r => r.Sum.Farm + r.Sum.Other >= 1 || r.Sum.Exp > 0)
            .Select((r, i) => (r.Name, Color: i < GrowthChart.Colors.Length ? GrowthChart.Colors[i] : GrowthChart.OthersColor, r.Sum, r.Potions, r.Of))
            .OrderByDescending(r => r.Sum.Exp).ThenByDescending(r => r.Sum.Other).ToList();
        if (rows.Count == 0)
            return null;
        var sum = Growth.SumOf(all.Values.SelectMany(g => g.Within(from, to)));

        const int headH = 140, tileH = 136, tilesH = 2 * tileH + 14, chartH = 470, rowH = 92, timesH = 36;
        // Not only farming: how long each work took, in a line of its own.
        static bool OtherWork(Growth.Sum s) => s.Other >= 1;
        int timesAll = rows.Count(r => OtherWork(r.Sum)) * timesH;
        int killersH = killers.Count > 0 ? 96 : 0, height = headH + tilesH + 24 + chartH + 24 + 56 + rows.Count * rowH + timesAll + 16 + killersH + 30;
        using var picture = new Bitmap(W, height);
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);
            using var tiny = Px(20, true);
            using var big = Px(40, true);
            using var name = Px(31, true);
            using var body = Px(29);

            var first = rows.Min(r => r.Of.Within(from, to).Select(h => h.At).DefaultIfEmpty(now).Min());
            Head(g, "trend", "PARDUS raporu", span == Growth.Span.All ? $"Toplam · {first.ToString("d MMMM yyyy", Tr)} gününden beri" : TitleOf(span, now));

            // What was earned, and the time and potions it took.
            (string, string, Color)[] tiles = [("EXP", InsightForm.Short(sum.Exp), Theme.Violet), ("MOB", sum.Kills.ToString("N0", Tr), Theme.Text), ("YANG", InsightForm.Short(sum.Yang), Theme.Gold),
                ("ÖLÜM", sum.Deaths.ToString("N0", Tr), sum.Deaths > 0 ? Theme.Red : Theme.Green),
                ("TOPLAM SÜRE", Clock(sum.Farm + sum.Other), Theme.Text), ("FARM", Clock(sum.Farm), Theme.Text), ("PAZAR", Clock(sum.Market), Theme.Text), ("BALIK", Clock(sum.Fishing), Theme.Text),
                ("İKSİR", rows.Sum(r => r.Potions).ToString("N0", Tr), Theme.Text)];
            const int above = 4;
            for (int i = 0; i < tiles.Length; i++)
            {
                int inRow = i < above ? above : tiles.Length - above;
                float tw = (W - 2 * Pad - (inRow - 1) * 18) / (float)inRow;
                var box = new RectangleF(Pad + (i < above ? i : i - above) * (tw + 18), headH + (i < above ? 0 : tileH + 14), tw, tileH);
                Box(g, box);
                Cells.Line(g, tiles[i].Item1, tiny, new Rectangle((int)box.X + 22, (int)box.Y + 22, (int)tw - 30, 28), Theme.Faint);
                Cells.Line(g, tiles[i].Item2, big, new Rectangle((int)box.X + 22, (int)box.Y + 56, (int)tw - 30, 56), tiles[i].Item3);
            }

            // The EXP over the time, each character its colour.
            int y = headH + tilesH + 10;
            Box(g, new RectangleF(Pad, y, W - 2 * Pad, chartH));
            var (edges, by, format) = Bars(span, now, first);
            Cells.Line(g, by + " KAZANILAN EXP", tiny, new Rectangle(Pad + 22, y + 16, 700, 30), Theme.Gold);
            int bars = edges.Length - 1;
            using (var chart = new GrowthChart { Zoom = 2.05f, Size = new Size(W - 2 * Pad - 20, chartH - 60), BackColor = Color.FromArgb(16, 20, 28) })
            {
                chart.Show([.. Enumerable.Range(0, bars).Select(i => edges[i].ToString(format, Tr))], new string[bars],
                    [.. rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => new GrowthChart.Series(r.Name, r.Color,
                        [.. Enumerable.Range(0, bars).Select(i => (double)Growth.SumOf(r.Of.Within(edges[i], edges[i + 1])).Exp)]))],
                    v => InsightForm.Short(v), -1, "");
                using var drawn = new Bitmap(chart.Width, chart.Height);
                chart.DrawToBitmap(drawn, new Rectangle(Point.Empty, chart.Size));
                g.DrawImageUnscaled(drawn, Pad + 10, y + 50);
            }

            // Everybody's line.
            y += chartH + 24;
            int right = W - Pad - 22, listH = 56 + rows.Count * rowH + timesAll + 10;
            Box(g, new RectangleF(Pad, y, W - 2 * Pad, listH));
            int[] edge = [right - 565, right - 430, right - 305, right - 185, right - 75, right];
            string[] heads = ["SÜRE", "EXP", "EXP/SA", "YANG", "İKSİR", "ÖLÜM"];
            int[] widths = [110, 130, 120, 115, 105, 70];
            Cells.Line(g, "KARAKTER", tiny, new Rectangle(Pad + 40, y + 16, 240, 30), Theme.Faint);
            for (int i = 0; i < heads.Length; i++)
                Cells.Line(g, heads[i], tiny, new Rectangle(edge[i] - widths[i], y + 16, widths[i], 30), Theme.Faint, right: true);
            y += 56;
            foreach (var r in rows)
            {
                using (var line = new Pen(Theme.Border))
                    g.DrawLine(line, Pad + 20, y, W - Pad - 20, y);
                using (var fill = new SolidBrush(r.Color))
                using (var mark = Theme.RoundRect(new RectangleF(Pad + 20, y + 22, 7, rowH - 44), 3))
                    g.FillPath(fill, mark);
                Cells.Two(g, new Rectangle(Pad + 40, y, 250, rowH), r.Name, name, Theme.Text, r.Sum.Level > 0 ? $"Sv {r.Sum.Level}" : "", tiny, Theme.Muted);
                string[] values = [Clock(r.Sum.Farm + r.Sum.Other), InsightForm.Short(r.Sum.Exp), r.Sum.ExpHour is double e ? InsightForm.Short(e) : "—", InsightForm.Short(r.Sum.Yang), r.Potions.ToString("N0", Tr), r.Sum.Deaths.ToString()];
                for (int i = 0; i < values.Length; i++)
                    Cells.Line(g, values[i], i == 1 ? name : body, new Rectangle(edge[i] - widths[i], y, widths[i], rowH), i == 5 ? r.Sum.Deaths > 0 ? Theme.Red : Theme.Faint : i == 1 ? Theme.Text : Theme.Muted, right: true);
                y += rowH;
                if (!OtherWork(r.Sum))
                    continue;
                Cells.Line(g, string.Join("  ·  ", new[] { ("Farm", r.Sum.Farm), ("Pazar", r.Sum.Market), ("Balık", r.Sum.Fishing) }.Where(t => t.Item2 >= 1).Select(t => $"{t.Item1} {Clock(t.Item2)}")),
                    tiny, new Rectangle(Pad + 40, y - 14, W - 2 * Pad - 62, 30), Theme.Muted);
                y += timesH;
            }
            if (killers.Count > 0)
            {
                y += 26;
                Box(g, new RectangleF(Pad, y, W - 2 * Pad, killersH - 16));
                Icons.Draw(g, "skull", new RectangleF(Pad + 22, y + 24, 32, 32), Theme.Red, 3f);
                Cells.Line(g, "Öldüren: " + string.Join(", ", killers.Take(6).Select(k => k.Times > 1 ? $"{k.Name} ×{k.Times}" : k.Name)), body, new Rectangle(Pad + 70, y, W - 2 * Pad - 90, killersH - 16), Theme.Text);
            }
        }
        return Jpeg(picture);
    }

    internal static byte[] Jpeg(Bitmap picture)
    {
        using var file = new MemoryStream();
        using var quality = new EncoderParameters(1);
        quality.Param[0] = new EncoderParameter(Encoder.Quality, 92L);
        picture.Save(file, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), quality);
        return file.ToArray();
    }

    /// <summary>The head of a picture: the golden sign, the name, a line under it.</summary>
    internal static void Head(Graphics g, string icon, string title, string under)
    {
        using var big = Px(46, true);
        using var sub = Px(27);
        var tile = new RectangleF(Pad, 34, 76, 76);
        using (var path = Theme.RoundRect(tile, 18))
        using (var fill = new LinearGradientBrush(RectangleF.Inflate(tile, 0, 1), Accent.Tint(245, 205, 110), Accent.Tint(212, 152, 46), 90f))
            g.FillPath(fill, path);
        Icons.Draw(g, icon, RectangleF.Inflate(tile, -18, -18), Theme.OnGold, 4f);
        Cells.Line(g, title, big, new Rectangle(Pad + 98, 28, W - 2 * Pad - 98, 54), Theme.Text);
        Cells.Line(g, under, sub, new Rectangle(Pad + 98, 82, W - 2 * Pad - 98, 34), Theme.Muted);
    }

    internal static Font Px(float px, bool bold = false) => new("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    internal static void Box(Graphics g, RectangleF r)
    {
        using var path = Theme.RoundRect(r, 18);
        using (var fill = new SolidBrush(Color.FromArgb(16, 20, 28)))
            g.FillPath(fill, path);
        using var pen = new Pen(Theme.Border, 1.5f);
        g.DrawPath(pen, path);
    }

    /// <summary>Who killed us in a span, the most often first.</summary>
    internal static List<(string Name, int Times)> Killers(PlayerBook book, Growth.Span span, DateTime now)
    {
        var (from, to, _) = Growth.Range(span, now);
        return [.. book.Players.Select(p => (Name: p.Key, Times: p.Value.Events.Count(e => e.Did == PlayerDid.Kill && e.At >= from && e.At < to)))
            .Where(p => p.Times > 0).OrderByDescending(p => p.Times)];
    }
}
