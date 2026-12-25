using System.Drawing.Drawing2D;
using System.Globalization;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>The bots as they are now in one picture for the phone ("/pano" on Telegram): a card each with its bars, what this
/// run earned and the EXP of its last hours.</summary>
internal static class BoardPicture
{
    private const int W = ReportPicture.W, Pad = ReportPicture.Pad, CardH = 268, Hours = 12;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <returns>Null: no bot is heard of.</returns>
    public static byte[]? Make(IReadOnlyList<TelegramHub.Bot> bots, IReadOnlyDictionary<string, Growth> history, DateTime now)
    {
        if (bots.Count == 0)
            return null;
        const int headH = 140, gap = 18;
        using var picture = new Bitmap(W, headH + bots.Count * (CardH + gap) + 20);
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);
            var live = bots.Where(b => b.Age <= TelegramHub.Late && b.Card.Running).ToList();
            long rate = live.Where(b => b.Card.Mode == "Farm").Sum(b => AllLogsForm.PerHour(b.Card.Exp, b.Card.Run) ?? 0);
            ReportPicture.Head(g, "eye", "Botların şu anı", $"{now.ToString("d MMMM HH:mm", Tr)} · {live.Count}/{bots.Count} çalışıyor" + (rate > 0 ? $" · saatte {TelegramHub.Short(rate)} EXP" : ""));
            int y = headH;
            foreach (var bot in bots)
            {
                One(g, new Rectangle(Pad, y, W - 2 * Pad, CardH), bot, history.GetValueOrDefault(bot.Name), now);
                y += CardH + gap;
            }
        }
        return ReportPicture.Jpeg(picture);
    }

    private static void One(Graphics g, Rectangle box, TelegramHub.Bot bot, Growth? history, DateTime now)
    {
        using var name = ReportPicture.Px(34, true);
        using var body = ReportPicture.Px(25);
        using var bold = ReportPicture.Px(29, true);
        using var tiny = ReportPicture.Px(19, true);
        var c = bot.Card;
        bool late = bot.Age > TelegramHub.Late;
        var state = late ? Theme.Faint : !c.Running ? Theme.Red : c.Tone is Tone.Red or Tone.Amber ? Theme.Yellow : Theme.Green;
        ReportPicture.Box(g, box);
        using (var fill = new SolidBrush(state))
        using (var mark = Theme.RoundRect(new RectangleF(box.X + 18, box.Y + 26, 8, 62), 4))
            g.FillPath(fill, mark);
        int x = box.X + 44, right = box.Right - 26;
        Cells.Line(g, bot.Name, name, new Rectangle(x, box.Y + 18, 420, 44), Theme.Text);
        Cells.Line(g, late ? $"{(int)bot.Age.TotalMinutes} dakikadır haber yok" : Plain(c.Now) + (c.Alert.Length > 0 ? " · " + Plain(c.Alert) : ""), body, new Rectangle(x, box.Y + 60, right - x - 330, 34), late || c.Alert.Length > 0 ? Theme.Yellow : Theme.Muted);
        Cells.Line(g, string.Join(" · ", new[] { c.Level > 0 ? $"Sv {c.Level}" : "", c.Mode, c.Run }.Where(t => t.Length > 0)), body, new Rectangle(right - 330, box.Y + 20, 330, 40), Theme.GoldLight, right: true);
        Cells.Line(g, c.Ping is int ms ? $"{ms} ms" : "", body, new Rectangle(right - 330, box.Y + 60, 330, 34), Theme.Faint, right: true);

        // HP, MP, the level's EXP.
        double? level = c.LevelExp is long had && c.LevelLeft is long left && had + left > 0 ? (double)had / (had + left) : null;
        (string, double?, Color)[] bars = [("HP", c.Hp, Theme.Red), ("MP", c.Mp, Theme.Blue), ("EXP", level, Theme.Violet)];
        int barW = (right - x - 2 * 24) / 3, top = box.Y + 108;
        for (int i = 0; i < 3; i++)
        {
            int bx = x + i * (barW + 24);
            Cells.Line(g, bars[i].Item1, tiny, new Rectangle(bx, top, 80, 26), Theme.Faint);
            Cells.Line(g, bars[i].Item2 is double share ? $"%{share * 100:0}" : "—", tiny, new Rectangle(bx + barW - 90, top, 90, 26), Theme.Muted, right: true);
            Bar(g, new RectangleF(bx, top + 29, barW, 10), late ? 0 : bars[i].Item2 ?? 0, bars[i].Item3);
        }

        // The run's numbers, on the right the last hours.
        int chartW = 250, numbers = right - chartW - 24 - x, ny = box.Y + 172;
        var tiles = TilesOf(c);
        int tileW = numbers / Math.Max(tiles.Count, 4);
        for (int i = 0; i < tiles.Count; i++)
        {
            Cells.Line(g, tiles[i].Item1, tiny, new Rectangle(x + i * tileW, ny, tileW, 26), Theme.Faint);
            Cells.Line(g, tiles[i].Item2, bold, new Rectangle(x + i * tileW, ny + 28, tileW, 40), tiles[i].Item3);
        }
        Last(g, new RectangleF(right - chartW, ny, chartW, 70), history, now, tiny);
    }

    /// <summary>The numbers of a bot's card, by what it does.</summary>
    internal static List<(string, string, Color)> TilesOf(BotCard c)
    {
        List<(string, string, Color)> tiles = c.Shops is { } shops
            ? [("DÜKKÂN", shops.Read.ToString("N0", Tr), Theme.Text), ("DAKİKADA", shops.Pace, shops.IsSlow ? Theme.Yellow : Theme.Green), ("KELEPİR", shops.Deals.ToString("N0", Tr), Theme.Gold), ("ARANAN", shops.Wanted.ToString("N0", Tr), Theme.GoldLight)]
            : c.Mode == "Farm" || c.Kills > 0
            ? [("MOB", c.Kills.ToString("N0", Tr), Theme.Text), ("EXP/SAAT", AllLogsForm.PerHour(c.Exp, c.Run) is long r ? Small(r) : "—", Theme.Violet), ("YANG", Small(c.Yang), Theme.Gold), ("ÖLÜM", c.Deaths.ToString(), c.Deaths > 0 ? Theme.Red : Theme.Green)]
            : [("YANGI", c.Money is long money ? Small(money) : "—", Theme.Gold)];
        tiles.Add(("ÇANTA", c.BagFree is int free ? free + " boş" : "—", c.BagFree is <= 4 ? Theme.Yellow : Theme.Text));
        if (c.HpPotions is int red)
            tiles.Add(("İKSİR", red.ToString("N0", Tr), red < 50 ? Theme.Yellow : Theme.Text));
        return tiles;
    }

    /// <summary>The EXP of each of the last hours as thin bars.</summary>
    private static void Last(Graphics g, RectangleF r, Growth? history, DateTime now, Font tiny)
    {
        var first = now.Date.AddHours(now.Hour - Hours + 1);
        double[] exp = [.. Enumerable.Range(0, Hours).Select(i => history == null ? 0 : (double)Growth.SumOf(history.Within(first.AddHours(i), first.AddHours(i + 1))).Exp)];
        double most = exp.Max();
        Cells.Line(g, $"SON {Hours} SAAT · EXP", tiny, Rectangle.Round(r with { Height = 26 }), Theme.Faint, right: true);
        float w = r.Width / Hours, high = r.Height - 30;
        for (int i = 0; i < Hours; i++)
        {
            float h = most > 0 ? Math.Max(3, (float)(exp[i] / most * high)) : 3;
            using var fill = new SolidBrush(exp[i] <= 0 ? Theme.Border : i == Hours - 1 ? Theme.GoldLight : Theme.Violet);
            using var path = Theme.RoundRect(new RectangleF(r.X + i * w + 2, r.Bottom - h, w - 4, h), Math.Min(4, h / 2));
            g.FillPath(fill, path);
        }
    }

    internal static void Bar(Graphics g, RectangleF r, double share, Color color)
    {
        using (var path = Theme.RoundRect(r, r.Height / 2))
        using (var back = new SolidBrush(Theme.Border))
            g.FillPath(back, path);
        float w = (float)(r.Width * Math.Clamp(share, 0, 1));
        if (w < r.Height)
            return;
        using var full = Theme.RoundRect(r with { Width = w }, r.Height / 2);
        using var fill = new SolidBrush(color);
        g.FillPath(fill, full);
    }

    /// <summary>Without the little pictures the font doesn't have ("🛒").</summary>
    internal static string Plain(string text) => string.Concat(text.Where(c => !char.IsSurrogate(c) && c != '\uFE0F')).Trim();

    private static string Small(long value) => InsightForm.Short(value);
}
