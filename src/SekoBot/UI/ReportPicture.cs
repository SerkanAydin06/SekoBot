using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// The bots' day as one picture for the phone ("/rapor" on Telegram, and by itself in the morning): what all of them earned,
/// hour by hour, and each one's line. Made on the computer that keeps every bot's history (<see cref="Growth"/>).
/// </summary>
internal static class ReportPicture
{
    internal const int W = 1080, Pad = 44;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>"dün", "hafta", "ay" behind the command; else today.</summary>
    internal static Growth.Span SpanOf(string words) => words.Trim().ToLower(Tr) switch
    {
        "dün" or "dun" => Growth.Span.Yesterday, "hafta" or "7" or "7 gün" => Growth.Span.Week, "ay" or "30" or "30 gün" => Growth.Span.Month, _ => Growth.Span.Today,
    };

    internal static string TitleOf(Growth.Span span, DateTime now) => span switch
    {
        Growth.Span.Today => now.ToString("d MMMM dddd", Tr) + " · şu ana kadar", Growth.Span.Yesterday => now.AddDays(-1).ToString("d MMMM dddd", Tr),
        Growth.Span.Week => "Son 7 gün", _ => "Son 30 gün",
    };

    /// <summary>The picture (JPEG); null when nobody farmed then.</summary>
    /// <param name="killers">Who killed us in that time and how often.</param>
    public static byte[]? Make(SortedDictionary<string, Growth> all, Growth.Span span, DateTime now, IReadOnlyList<(string Name, int Times)> killers)
    {
        var (from, to, hourly) = Growth.Range(span, now);
        var rows = all.Select((a, i) => (Name: a.Key, Color: i < GrowthChart.Colors.Length ? GrowthChart.Colors[i] : GrowthChart.OthersColor, Sum: Growth.SumOf(a.Value.Within(from, to)), Of: a.Value))
            .Where(r => r.Sum.Farm >= 1 || r.Sum.Exp > 0).OrderByDescending(r => r.Sum.Exp).ToList();
        if (rows.Count == 0)
            return null;
        var sum = Growth.SumOf(all.Values.SelectMany(g => g.Within(from, to)));

        const int headH = 140, tilesH = 150, chartH = 470, rowH = 92;
        int killersH = killers.Count > 0 ? 96 : 0, height = headH + tilesH + 24 + chartH + 24 + 56 + rows.Count * rowH + 16 + killersH + 30;
        using var picture = new Bitmap(W, height);
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);
            using var tiny = Px(20, true);
            using var big = Px(40, true);
            using var name = Px(31, true);
            using var body = Px(29);

            Head(g, "trend", "PARDUS raporu", TitleOf(span, now));

            // Four numbers.
            (string, string, Color)[] tiles = [("EXP", InsightForm.Short(sum.Exp), Theme.Violet), ("MOB", sum.Kills.ToString("N0", Tr), Theme.Text), ("YANG", InsightForm.Short(sum.Yang), Theme.Gold),
                ("ÖLÜM", sum.Deaths.ToString("N0", Tr), sum.Deaths > 0 ? Theme.Red : Theme.Green)];
            float tw = (W - 2 * Pad - 3 * 18) / 4f;
            for (int i = 0; i < 4; i++)
            {
                var box = new RectangleF(Pad + i * (tw + 18), headH, tw, tilesH - 14);
                Box(g, box);
                Cells.Line(g, tiles[i].Item1, tiny, new Rectangle((int)box.X + 22, (int)box.Y + 22, (int)tw - 30, 28), Theme.Faint);
                Cells.Line(g, tiles[i].Item2, big, new Rectangle((int)box.X + 22, (int)box.Y + 56, (int)tw - 30, 56), tiles[i].Item3);
            }

            // The EXP over the time, each character its colour.
            int y = headH + tilesH + 10;
            Box(g, new RectangleF(Pad, y, W - 2 * Pad, chartH));
            Cells.Line(g, hourly ? "SAAT SAAT KAZANILAN EXP" : "GÜN GÜN KAZANILAN EXP", tiny, new Rectangle(Pad + 22, y + 16, 700, 30), Theme.Gold);
            int bars = hourly ? 24 : (int)(to - from).TotalDays;
            DateTime At(int i) => hourly ? from.AddHours(i) : from.AddDays(i);
            using (var chart = new GrowthChart { Zoom = 2.05f, Size = new Size(W - 2 * Pad - 20, chartH - 60), BackColor = Color.FromArgb(16, 20, 28) })
            {
                chart.Show([.. Enumerable.Range(0, bars).Select(i => At(i).ToString(hourly ? "HH" : bars > 10 ? "d MMM" : "ddd d", Tr))], new string[bars],
                    [.. rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => new GrowthChart.Series(r.Name, r.Color,
                        [.. Enumerable.Range(0, bars).Select(i => (double)Growth.SumOf(r.Of.Within(At(i), At(i + 1))).Exp)]))],
                    v => InsightForm.Short(v), -1, "");
                using var drawn = new Bitmap(chart.Width, chart.Height);
                chart.DrawToBitmap(drawn, new Rectangle(Point.Empty, chart.Size));
                g.DrawImageUnscaled(drawn, Pad + 10, y + 50);
            }

            // Everybody's line.
            y += chartH + 24;
            int right = W - Pad - 22, listH = 56 + rows.Count * rowH + 10;
            Box(g, new RectangleF(Pad, y, W - 2 * Pad, listH));
            int[] edge = [right - 560, right - 380, right - 200, right - 70, right];
            string[] heads = ["SÜRE", "EXP", "EXP/SA", "YANG", "ÖLÜM"];
            int[] widths = [150, 170, 170, 120, 70];
            edge = [right - 580, right - 415, right - 250, right - 100, right];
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
                string[] values = [$"{(int)(r.Sum.Farm / 60)}:{(int)(r.Sum.Farm % 60):00}", InsightForm.Short(r.Sum.Exp), r.Sum.ExpHour is double e ? InsightForm.Short(e) : "—", InsightForm.Short(r.Sum.Yang), r.Sum.Deaths.ToString()];
                for (int i = 0; i < values.Length; i++)
                    Cells.Line(g, values[i], i == 1 ? name : body, new Rectangle(edge[i] - widths[i], y, widths[i], rowH), i == 4 ? r.Sum.Deaths > 0 ? Theme.Red : Theme.Faint : i == 1 ? Theme.Text : Theme.Muted, right: true);
                y += rowH;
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
