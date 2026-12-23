using System.Drawing.Drawing2D;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>What the market window tells about the sale picked.</summary>
internal sealed record MarketPick(MarketListing Sale, ItemStats? Stats, double? Off, bool Guess, double Gain, IReadOnlyList<DayPrice> Days, string Away);

/// <summary>
/// The sale picked, drawn as one page: the item and its seller, the price big with how far it is under the market, where the
/// price stands between the cheapest and the dearest on a scale, every bonus with how good it is, and the price's last month.
/// Parts that don't fit in a low window are left out, the last ones first.
/// </summary>
internal sealed class MarketDetail : Drawn
{
    private MarketPick? _pick;
    private int _day = -1;
    private RectangleF _plot;

    public string EmptyText { get; set; } = "Soldan bir ilan seç; fiyatının piyasadaki yeri, efsunları ve satıcısı burada görünür.";

    public void Show(MarketPick? pick)
    {
        _pick = pick;
        _day = -1;
        Invalidate();
    }

    private float K => DeviceDpi / 96f;
    private int P(float units) => (int)MathF.Round(units * K);

    private static int BonusCount(MarketPick p) => MarketPrice.Bonuses(p.Sale.Bonuses).Count;

    private static bool Known(ItemStats? s) => s != null && (s.Sure || s.Estimate > 0 || s.Floor > 0);

    /// <summary>The height its parts take, with and without the price history.</summary>
    public int Needed(bool history) => _pick is not { } p ? P(220)
        : P(130 + (Known(p.Stats) ? 104 : 70) + (BonusCount(p) > 0 ? 28 + 23 * BonusCount(p) : 0) + (history ? 142 : 0));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int day = -1;
        if (_pick is { Days.Count: > 1 } p && _plot.Width > 0 && RectangleF.Inflate(_plot, 6, 12).Contains(e.Location))
            day = Math.Clamp((int)Math.Round((e.X - _plot.X) / _plot.Width * (p.Days.Count - 1)), 0, p.Days.Count - 1);
        if (day == _day)
            return;
        _day = day;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _day = -1;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        _plot = default;
        using var body = new Font("Segoe UI", 9f);
        using var small = new Font("Segoe UI", 8.25f);
        using var bold = new Font("Segoe UI", 9f, FontStyle.Bold);
        if (_pick is not { } p)
        {
            float s = P(44);
            int top = Math.Max(0, Height / 2 - P(60));
            Icons.Draw(g, "tag", new RectangleF((Width - s) / 2, top, s, s), Color.FromArgb(72, 84, 108), 1.5f);
            TextRenderer.DrawText(g, EmptyText, body, new Rectangle(P(24), top + P(58), Width - P(48), P(60)), Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        var l = p.Sale;
        int w = Width;

        // ── The item and its seller ──
        int icon = P(48);
        Cells.Item(g, new RectangleF(0.5f, 0.5f, icon, icon), l.Name, l.Vnum, l.Bonuses.Length > 0);
        using (var name = new Font("Segoe UI", 12.5f, FontStyle.Bold))
            Cells.Line(g, l.Name, name, new Rectangle(icon + P(12), 0, w - icon - P(12), name.Height), Theme.Text);
        string who = l.Owner + (l.Level > 0 ? $" · Sv {l.Level}" : "") + (p.Away.Length > 0 ? $" · {p.Away} uzakta" : "") + $" · {MarketForm.Ago(l.Seen)} okundu";
        Icons.Draw(g, "user", new RectangleF(icon + P(12), P(29), P(13), P(13)), Theme.Muted, 2.2f);
        Cells.Line(g, who, small, new Rectangle(icon + P(29), P(27), w - icon - P(29), P(17)), Theme.Muted);

        // ── The price ──
        int y = P(62);
        using (var big = new Font("Segoe UI", 17f, FontStyle.Bold))
        {
            string price = MarketForm.Each(l.UnitPrice);
            int pw = TextRenderer.MeasureText(g, price, big, Size.Empty, TextFormatFlags.NoPadding).Width;
            Cells.Line(g, price, big, new Rectangle(0, y, w, big.Height), Theme.GoldLight);
            Cells.Line(g, "yang", body, new Rectangle(pw + P(6), y + P(5), P(60), big.Height - P(5)), Theme.Muted);
            if (p.Off is double off)
            {
                var (text, color) = MarketForm.Verdict(off, p.Guess);
                Cells.Pill(g, text, bold, new Rectangle(w - P(150), y, P(150), big.Height), color, right: true);
            }
            y += big.Height;
        }
        Cells.Line(g, l.Count > 1 ? $"tanesi · {l.Count:N0} adet birden {BotEngine.MarketYang(l.Price)}" : "tek parça", small, new Rectangle(0, y, w, small.Height + 2), Theme.Muted);
        if (p.Gain > 0)
            Cells.Line(g, $"piyasaya göre kâr {MarketBoard.Short(p.Gain)}", small, new Rectangle(w / 2, y, w - w / 2, small.Height + 2), Theme.Green, right: true);
        y = P(130);

        // ── Its place in the market ──
        y = Scale(g, p, y, small, bold);

        // ── The bonuses ──
        var bonuses = MarketPrice.Bonuses(l.Bonuses);
        if (bonuses.Count > 0 && y + P(28 + 23 * bonuses.Count) <= Height + 2)
        {
            y = Title(g, "EFSUNLAR", "", y);
            string? group = BonusBook.GroupOf(l.Vnum);
            foreach (var (kind, value) in bonuses)
            {
                var row = new Rectangle(0, y, w, P(23));
                int right = P(112);
                Cells.Line(g, kind, body, row with { Width = w - right - P(66) }, Theme.Text);
                Cells.Line(g, value > 0 ? $"+{value:N0}" : value.ToString("N0"), bold, new Rectangle(w - right - P(66), y, P(56), row.Height), value < 0 ? Theme.Red : Theme.GoldLight, right: true);
                double? good = group == null ? null : BonusBook.Shared.Quality(kind, group, value);
                if (good is double q)
                {
                    var track = new RectangleF(w - right + P(2), y + P(9), P(50), P(5));
                    Bar(g, track, Theme.BorderStrong);
                    var color = q >= 0.99 ? Theme.Gold : q >= 0.6 ? Theme.Green : q >= 0.3 ? Theme.Blue : Theme.Faint;
                    Bar(g, track with { Width = Math.Max(track.Height, (float)(track.Width * q)) }, color);
                    string word = q >= 0.99 ? "en yüksek" : q >= 0.6 ? "iyi" : q >= 0.3 ? "orta" : "düşük";
                    Cells.Line(g, word, small, new Rectangle(w - P(56), y, P(56), row.Height), color == Theme.Faint ? Theme.Muted : color, right: true);
                }
                y += row.Height;
            }
        }

        // ── The last month ──
        if (y + P(120) <= Height + 2)
            History(g, p, new Rectangle(0, y, w, Math.Min(P(142), Height - y)), small);
    }

    private int Title(Graphics g, string text, string right, int y)
    {
        using var font = new Font("Segoe UI", 7.75f, FontStyle.Bold);
        using var note = new Font("Segoe UI", 8f);
        y += P(8);
        Fx.CaptionMark(g, 0, y + font.Height / 2f, font.Height * 0.78f);
        Cells.Line(g, text, font, new Rectangle(P(9), y, Width - P(9), font.Height), Theme.Muted);
        if (right.Length > 0)
            Cells.Line(g, right, note, new Rectangle(Width / 3, y - 1, Width - Width / 3, note.Height), Theme.Muted, right: true);
        return y + P(20);
    }

    private static void Bar(Graphics g, RectangleF r, Color color)
    {
        using var path = Theme.RoundRect(r, r.Height / 2);
        using var fill = new SolidBrush(color);
        g.FillPath(fill, path);
    }

    /// <summary>The price on a scale: the usual range lit, the market price and the cheapest marked, this one pointed at.</summary>
    private int Scale(Graphics g, MarketPick p, int y, Font small, Font bold)
    {
        var s = p.Stats;
        double market = 0, low = 0, high = 0;
        string source;
        if (s == null)
            source = "";
        else if (s.Sure)
            (market, low, high, source) = (s.Average, s.Low > 0 ? s.Low : s.Min, s.High > 0 ? s.High : s.Max, $"{s.Listings:N0} ilan · {(s.Sellers > 0 ? s.Sellers : s.Shops):N0} satıcı · {s.Pieces:N0} adet");
        else if (s.Estimate > 0)
            (market, low, high, source) = (s.Estimate, s.Estimate / Math.Max(1.01, s.EstimateSpread), s.Estimate * Math.Max(1.01, s.EstimateSpread), "efsunlarından tahmin");
        else if (s.Floor > 0)
            (market, low, high, source) = (s.Floor, s.Floor, s.Floor * 1.6, $"daha zayıf efsunlular · {s.FloorSellers} satıcı");
        else
            source = "";
        int end = y + P(104);
        y = Title(g, "PİYASADAKİ YERİ", source, y);
        if (market <= 0)
        {
            TextRenderer.DrawText(g, $"Bunu satan çok az: piyasa fiyatı için en az {MarketPrice.SureSellers} farklı satıcı gerekiyor.", small,
                new Rectangle(0, y + P(8), Width, P(40)), Theme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return end - P(34);
        }
        double price = Math.Max(1, p.Sale.UnitPrice);
        // By ratio, not by yang: half the price and twice the price are as far from the market.
        double from = Math.Log(Math.Max(1, Math.Min(low, price))) - 0.12, to = Math.Log(Math.Max(2, Math.Max(high, price))) + 0.12;
        float left = P(4), width = Width - P(8), ty = y + P(22);
        float X(double v) => left + (float)((Math.Log(Math.Max(1, v)) - from) / (to - from)) * width;
        Bar(g, new RectangleF(left, ty, width, P(8)), Theme.Border);
        float x1 = X(low), x2 = Math.Max(X(high), X(low) + P(8));
        using (var path = Theme.RoundRect(new RectangleF(x1, ty, x2 - x1, P(8)), P(4)))
        using (var fill = new LinearGradientBrush(new RectangleF(x1 - 1, ty, x2 - x1 + 2, P(8)), Color.FromArgb(200, 74, 92, 128), Color.FromArgb(200, 98, 118, 158), 0f))
            g.FillPath(fill, path);
        float mx = X(market);
        using (var pen = new Pen(Theme.Gold, 2.4f * K))
            g.DrawLine(pen, mx, ty - P(4), mx, ty + P(12));
        // This sale: a round knob in its verdict's colour, its price above.
        var color = p.Off is double off ? MarketForm.Verdict(off, p.Guess).Color : Theme.Text;
        float px = X(price), knob = P(14);
        using (var ring = new SolidBrush(Theme.Surface))
            g.FillEllipse(ring, px - knob / 2 - 2, ty + P(4) - knob / 2 - 2, knob + 4, knob + 4);
        using (var dot = new SolidBrush(color))
            g.FillEllipse(dot, px - knob / 2, ty + P(4) - knob / 2, knob, knob);
        string mine = "bu ilan";
        int mw = TextRenderer.MeasureText(g, mine, bold, Size.Empty, TextFormatFlags.NoPadding).Width;
        Cells.Line(g, mine, bold, new Rectangle((int)Math.Clamp(px - mw / 2f, 0, Width - mw - 2), y, mw + 2, P(15)), color);
        // Under it: the range's ends and the market price, each a small column.
        int ly = (int)ty + P(18);
        int Wide(string text, Font font) => TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        string First(ItemStats st) => st.Sure ? "en ucuz " + MarketBoard.Short(st.Min) : "alt sınır " + MarketBoard.Short(low);
        string first = First(s!), last = s!.Sure || s.Estimate > 0 ? "üst sınır " + MarketBoard.Short(high) : "";
        int fw = Wide(first, small), lw = Wide(last, small);
        Cells.Line(g, first, small, new Rectangle(0, ly, fw + 2, P(16)), Theme.Green);
        string middle = (s.Sure ? "piyasa " : s.Estimate > 0 ? "tahmin ≈ " : "en az ") + MarketBoard.Short(market);
        // The market price under its mark, as near as the two ends let it.
        int bw = Wide(middle, bold), at0 = fw + P(8), at1 = Width - lw - P(8) - bw;
        Cells.Line(g, middle, bold, new Rectangle((int)(at1 > at0 ? Math.Clamp(mx - bw / 2f, at0, at1) : at0), ly, bw + 2, P(16)), Theme.GoldLight);
        if (at1 > at0 - P(6))
            Cells.Line(g, last, small, new Rectangle(Width - lw - 2, ly, lw + 2, P(16)), Theme.Muted, right: true);
        return end;
    }

    private void History(Graphics g, MarketPick p, Rectangle r, Font small)
    {
        var days = p.Days;
        string note = "";
        if (_day >= 0 && _day < days.Count)
            note = $"{MarketForm.DayName(days[_day].Day)}: piyasa {MarketBoard.Short(days[_day].Average)} · en ucuz {MarketBoard.Short(days[_day].Min)}";
        int y = Title(g, "FİYAT GEÇMİŞİ", note, r.Y);
        var box = new Rectangle(0, y, r.Width - 1, r.Bottom - y - P(2));
        if (days.Count < 2)
        {
            TextRenderer.DrawText(g, "Birkaç gün takipten sonra fiyatın gidişi burada çizilir.", small, box, Theme.Muted,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return;
        }
        double top = days.Max(d => d.Average), low = days.Min(d => Math.Min(d.Min, d.Average));
        if (top - low < 1)
            (top, low) = (top * 1.05 + 1, low * 0.95);
        int labels = P(46);
        var plot = _plot = new RectangleF(labels, box.Y + P(6), box.Width - labels - P(6), box.Height - P(26));
        PointF At(int i, double v) => new(plot.X + i * plot.Width / (days.Count - 1), (float)(plot.Bottom - (v - low) / (top - low) * plot.Height));
        using (var grid = new Pen(Theme.Border))
            for (int i = 0; i < 3; i++)
            {
                float gy = plot.Y + i * plot.Height / 2;
                g.DrawLine(grid, plot.X, gy, plot.Right, gy);
                Cells.Line(g, MarketBoard.Short(top - (top - low) * i / 2), small, new Rectangle(0, (int)gy - P(8), labels - P(6), P(16)), Theme.Faint, right: true);
            }
        var average = days.Select((d, i) => At(i, d.Average)).ToArray();
        using (var area = new GraphicsPath())
        {
            area.AddLines(average);
            area.AddLine(average[^1], new PointF(average[^1].X, plot.Bottom));
            area.AddLine(new PointF(average[^1].X, plot.Bottom), new PointF(average[0].X, plot.Bottom));
            area.CloseFigure();
            using var fill = new LinearGradientBrush(new RectangleF(plot.X, plot.Y - 1, plot.Width, plot.Height + 2), Color.FromArgb(64, Theme.Gold), Color.FromArgb(0, Theme.Gold), 90f);
            g.FillPath(fill, area);
        }
        using (var cheap = new Pen(Theme.Green, 1.5f * K) { LineJoin = LineJoin.Round, DashStyle = DashStyle.Dash })
            g.DrawLines(cheap, [.. days.Select((d, i) => At(i, Math.Max(low, d.Min)))]);
        using (var line = new Pen(Theme.Gold, 2f * K) { LineJoin = LineJoin.Round })
            g.DrawLines(line, average);
        int shown = _day >= 0 && _day < days.Count ? _day : days.Count - 1;
        if (_day >= 0)
            using (var guide = new Pen(Theme.BorderStrong))
                g.DrawLine(guide, average[shown].X, plot.Y, average[shown].X, plot.Bottom);
        using (var dot = new SolidBrush(Theme.GoldLight))
            g.FillEllipse(dot, average[shown].X - P(4), average[shown].Y - P(4), P(8), P(8));
        int ty = (int)plot.Bottom + P(4);
        Cells.Line(g, MarketForm.DayName(days[0].Day), small, new Rectangle((int)plot.X, ty, P(70), P(15)), Theme.Faint);
        Cells.Line(g, MarketForm.DayName(days[^1].Day), small, new Rectangle((int)plot.Right - P(70), ty, P(70), P(15)), Theme.Faint, right: true);
        // The two lines named, between the dates.
        if (plot.Width > P(270))
        {
            int cx = (int)(plot.X + plot.Width / 2);
            Bar(g, new RectangleF(cx - P(62), ty + P(6), P(12), P(3)), Theme.Gold);
            Cells.Line(g, "piyasa", small, new Rectangle(cx - P(46), ty, P(44), P(15)), Theme.Muted);
            Bar(g, new RectangleF(cx + P(4), ty + P(6), P(12), P(3)), Theme.Green);
            Cells.Line(g, "en ucuz", small, new Rectangle(cx + P(20), ty, P(50), P(15)), Theme.Muted);
        }
    }
}
