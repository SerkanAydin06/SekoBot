using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>"Özet": the day of all the bots on one page: what they earned, against the day before; the dearest items; what happened.</summary>
internal sealed partial class InsightForm
{
    private MarketStrip _dayStrip = null!;
    private Card _dayBotCard = null!, _dayEventCard = null!, _dayItemCard = null!, _dayTipCard = null!;
    private ProTable _dayTips = null!;
    private List<Advice.Tip> _advice = [];
    private ProTable _dayBots = null!, _dayEvents = null!, _dayItems = null!;
    private Dictionary<string, Dictionary<string, Dictionary<int, int>>> _got = [];
    private List<(string Name, DeathNote Of)> _deathsAll = [];

    private sealed record DayRow(string Name, Color Color, Growth.Sum Now, Growth.Sum Past, double Items, double PastItems);
    private sealed record DayItem(int Vnum, string Name, int Count, double Price, Wealth.From From, string Who)
    {
        public double Worth => Price * Count;
    }
    private sealed record DayEvent(DateTime At, string Name, string Text, bool Death);

    private List<DayRow> _dayRows = [];
    private bool _dayNarrow;
    private List<DayItem> _dayItemRows = [];
    private List<DayEvent> _dayEventRows = [];

    private void BuildDay()
    {
        _dayStrip = new MarketStrip { Units = 76 };
        _dayStrip.Clicked += i =>
        {
            // The number's own chart.
            if (i == 3)
                return;
            _metric = i switch { 0 => Metric.Exp, 1 => Metric.Kills, 2 => Metric.Yang, 4 => Metric.Deaths, _ => Metric.Hours };
            Show(Tab.Growth);
        };
        Controls.Add(_dayStrip);
        _dayBotCard = new Card { Caption = "BOTLAR" };
        Controls.Add(_dayBotCard);
        _dayBots = new ProTable { EmptyIcon = "user", EmptyTitle = "Bu sürede çalışan bot yok", EmptyText = "Botlar farm yaptıkça kazançları burada toplanır.", RowUnits = 44 };
        _dayBots.SetColumns(new("KARAKTER", 120, Flex: true, Sorts: false), new("FARM", 94, Right: true, Drop: 1, Sorts: false), new("EXP", 78, Right: true, Sorts: false),
            new("MOB", 70, Right: true, Drop: 2, Sorts: false), new("YANG", 78, Right: true, Sorts: false), new("EŞYA", 78, Right: true, Sorts: false), new("ÖLÜM", 58, Right: true, Sorts: false));
        _dayBots.Cell = DrawDayBot;
        _dayBots.Mark = row => row < _dayRows.Count ? _dayRows[row].Color : null;
        _dayBots.Tip = (_, column) => column switch
        {
            5 => "Yerden topladığı eşyaların değeri (atılanlar hariç; iksir sayılmaz)", > 0 when _span != Growth.Span.All => "Alttaki oran: " + ThanWhat(), _ => null,
        };
        _dayBotCard.Controls.Add(_dayBots);
        _dayEventCard = new Card { Caption = "ÖLÜMLER VE SEVİYELER" };
        Controls.Add(_dayEventCard);
        _dayEvents = new ProTable { Header = false, EmptyIcon = "shield", EmptyTitle = "Ölüm de seviye de yok", RowUnits = 30 };
        _dayEvents.SetColumns(new("", 92), new("", 110), new("", 220, Flex: true));
        _dayEvents.Cell = DrawDayEvent;
        _dayEvents.Opened += row => { if (row < _dayEventRows.Count && _dayEventRows[row].Death) Show(Tab.Deaths); };
        _dayEventCard.Controls.Add(_dayEvents);
        _dayTipCard = new Card { Caption = "ÖNERİLER", CaptionRight = "kayıtlardan" };
        Controls.Add(_dayTipCard);
        _dayTips = new ProTable { Header = false, RowUnits = 46, EmptyIcon = "spark", EmptyTitle = "Öneri yok" };
        _dayTips.SetColumns(new ProTable.Column("", 200, Flex: true));
        _dayTips.Cell = (g, row, _, r) => { if (row < _advice.Count) Cells.Two(g, r, _advice[row].Title, _name, Theme.Text, _advice[row].Why, _small, Theme.Muted); };
        _dayTips.Tip = (row, _) => row < _advice.Count ? _advice[row].Title + "\n" + _advice[row].Why : null;
        _dayTipCard.Controls.Add(_dayTips);
        _dayItemCard = new Card { Caption = "EN DEĞERLİ EŞYALAR" };
        Controls.Add(_dayItemCard);
        _dayItems = new ProTable
        {
            EmptyIcon = "gem", EmptyTitle = "Henüz eşya sayılmadı", EmptyText = "Botlar yeni sürüme geçtikten sonra topladıkları eşyalar burada değerine göre sıralanır.", RowUnits = 44,
            ItemOf = row => row < _dayItemRows.Count ? (_dayItemRows[row].Name, "") : null,
        };
        _dayItems.SetColumns(new("EŞYA", 160, Flex: true, Sorts: false), new("ADET", 56, Right: true, Sorts: false), new("DEĞERİ", 88, Right: true, Sorts: false));
        _dayItems.Cell = DrawDayItem;
        _dayItems.Tip = (row, column) => row >= _dayItemRows.Count || column != 2 ? null : _dayItemRows[row].From switch
        {
            Wealth.From.Sold => "Pazarda son 7 günde gerçekten satıldığı orta fiyatla", Wealth.From.Asked or Wealth.From.Estimate => "Pazarda istenen fiyatla (satış kaydı az)",
            Wealth.From.Shop => "Satıcının (NPC) verdiği fiyatla", _ => "Fiyatı bilinmiyor",
        };
        _dayItemCard.Controls.Add(_dayItems);
    }

    private void ArrangeDay(int gap, int y, int inner, int bottom, int w)
    {
        bool day = _tab == Tab.Day;
        _dayStrip.Visible = _dayBotCard.Visible = _dayEventCard.Visible = _dayItemCard.Visible = day;
        _dayTipCard.Visible = day && _advice.Count > 0;
        if (!day)
            return;
        // The boxes' notes are shorter in a narrow window.
        if (_dayNarrow != ClientSize.Width < P(1150) && IsHandleCreated)
            BeginInvoke(FillDay);
        _dayStrip.SetBounds(gap, y, inner, P(76));
        y += P(76) + gap;
        int right = Math.Clamp(inner * 38 / 100, P(320), P(520)), left = inner - right - gap, room = bottom - y - gap;
        // The bots' table as tall as its rows, the events get the rest (a third at least).
        int bots = Math.Min(P(36 + 30 + 8) + Math.Max(3, _dayRows.Count) * P(44), room * 2 / 3);
        _dayBotCard.SetBounds(gap, y, left, bots);
        Place(_dayBots, P(6), P(32), left - P(12), bots - P(38));
        _dayEventCard.SetBounds(gap, y + bots + gap, left, room - bots);
        Place(_dayEvents, P(6), P(32), left - P(12), _dayEventCard.Height - P(38));
        if (_advice.Count > 0)
        {
            int tips = P(38) + Math.Min(_advice.Count, bottom - y > P(520) ? 4 : 2) * P(46);
            _dayTipCard.SetBounds(w - gap - right, y, right, tips);
            Place(_dayTips, P(6), P(32), right - P(12), tips - P(38));
            y += tips + gap;
        }
        _dayItemCard.SetBounds(w - gap - right, y, right, bottom - y);
        Place(_dayItems, P(6), P(32), right - P(12), _dayItemCard.Height - P(38));
    }

    private string ThanWhat() => _span switch
    {
        Growth.Span.Today => "düne göre (dünün bu saatine kadar)", Growth.Span.Yesterday => "önceki güne göre", Growth.Span.Week => "önceki 7 güne göre",
        Growth.Span.All => "kayıtların başından beri", _ => "önceki 30 güne göre",
    };

    internal void FillDay()
    {
        var now = DateTime.Now;
        var (from, to, hourly) = Growth.Range(_span, now);
        var (pastFrom, pastTo) = Growth.RangeBefore(_span, now);

        // ── The items: what they'd bring ──
        var prices = new Dictionary<int, (double Price, Wealth.From From)>();
        (double Price, Wealth.From From) PriceOf(int vnum)
        {
            if (!prices.TryGetValue(vnum, out var p))
            {
                string name = ItemBook.NameOf(vnum);
                long shop = ItemBook.Get(vnum)?.Sell ?? 0;
                prices[vnum] = p = _junk(name) ? (shop, Wealth.From.Shop) : Wealth.Price(name, "", shop, _stats, _sold);
            }
            return p;
        }
        double Worth(Dictionary<int, int> items) => items.Sum(i => i.Value * PriceOf(i.Key).Price);
        var got = _all.Keys.Union(_got.Keys, StringComparer.OrdinalIgnoreCase).ToDictionary(n => n, n => DayItems.Within(_got.GetValueOrDefault(n), from, to), StringComparer.OrdinalIgnoreCase);
        // Whole days only are kept: today's items against the share of yesterday that has gone by would say nothing sure.
        double PastItems(string name) => _span is Growth.Span.Today or Growth.Span.All ? 0 : Worth(DayItems.Within(_got.GetValueOrDefault(name), pastFrom, from));
        _dayItemRows = [.. got.SelectMany(g => g.Value.Select(i => (Who: g.Key, Vnum: i.Key, Count: i.Value))).GroupBy(i => i.Vnum).Select(g =>
            {
                var (price, source) = PriceOf(g.Key);
                var who = g.OrderByDescending(x => x.Count).ToList();
                return new DayItem(g.Key, ItemBook.NameOf(g.Key), g.Sum(x => x.Count), price, source, string.Join(" · ", who.Select(x => x.Count > 1 || who.Count > 1 ? $"{x.Who} {x.Count}" : x.Who)));
            }).OrderByDescending(i => i.Worth).ThenByDescending(i => i.Count).Take(200)];
        double items = got.Values.Sum(Worth), pastItems = got.Keys.Sum(PastItems);

        // ── The bots ──
        _dayRows = [.. _all.Select(a => new DayRow(a.Key, ColorOf(a.Key), Growth.SumOf(a.Value.Within(from, to)), Growth.SumOf(a.Value.Within(pastFrom, pastTo)),
                Worth(got.GetValueOrDefault(a.Key) ?? []), PastItems(a.Key)))
            .Where(r => r.Now.Farm + r.Now.Other + r.Now.Exp + r.Items > 0).OrderByDescending(r => r.Now.Exp).ThenByDescending(r => r.Now.Farm)];
        var all = Growth.SumOf(_all.Values.SelectMany(g => g.Within(from, to)));
        var past = Growth.SumOf(_all.Values.SelectMany(g => g.Within(pastFrom, pastTo)));

        // ── What happened ──
        var levels = _all.SelectMany(a => Rises(a.Value.Hours).Where(r => r.At >= from && r.At < to).Select(r => new DayEvent(r.At, a.Key, $"{r.Level}. seviyeye ulaştı", false)));
        _dayEventRows = [.. _deathsAll.Where(d => d.Of.At >= from && d.Of.At < to).Select(d => new DayEvent(d.Of.At, d.Name, DeathStory.Of(d.Of).Title, true)).Concat(levels).OrderByDescending(e => e.At)];

        bool narrow = _dayNarrow = ClientSize.Width < P(1150);
        string Than(double before, double nowIs, string was) => before <= 0 ? "" : narrow ? $"{(nowIs >= before ? "▲" : "▼")} %{Math.Abs(nowIs / before - 1) * 100:0}" : $"{(nowIs >= before ? "▲" : "▼")} %{Math.Abs(nowIs / before - 1) * 100:0} · {(hourly ? _span == Growth.Span.Today ? "dün" : "önceki gün" : "önceki")} {was}";
        _dayStrip.Show(
            new("bolt", "EXP", Short(all.Exp), Than(past.Exp, all.Exp, Short(past.Exp)), Theme.Violet), new("skull", "MOB", all.Kills.ToString("N0", Tr), Than(past.Kills, all.Kills, past.Kills.ToString("N0", Tr)), Theme.Text),
            new("coin", "YANG", Short(all.Yang), Than(past.Yang, all.Yang, Short(past.Yang)), Theme.Gold), new("gem", "EŞYA DEĞERİ", items > 0 ? Short(items) : "—", Than(pastItems, items, Short(pastItems)), Theme.Green),
            new("alert", "ÖLÜM", all.Deaths.ToString("N0", Tr), past.Farm > 0 ? $"{(_span == Growth.Span.Today ? "dün" : "önceki")} {past.Deaths:N0}" : "", all.Deaths > 0 ? Theme.Red : Theme.Muted),
            new("clock", "FARM SÜRESİ", Say(Metric.Hours, all.Farm / 60), Than(past.Farm, all.Farm, Say(Metric.Hours, past.Farm / 60)), Theme.Blue));
        _dayBotCard.CaptionRight = ThanWhat();
        _dayItemCard.CaptionRight = _dayItemRows.Count > 0 ? "çift tıkla: eşya kartı" : "";
        _dayBots.SetCount(_dayRows.Count, _dayBots.Selected);
        _dayEvents.SetCount(_dayEventRows.Count);
        _dayItems.SetCount(_dayItemRows.Count, _dayItems.Selected);
        _dayTips.SetCount(_advice.Count);
        _dayBotCard.Invalidate();
        _dayItemCard.Invalidate();
        if (_tab == Tab.Day)
            Arrange();
    }

    /// <summary>The hours a character's level rose in.</summary>
    internal static IEnumerable<(DateTime At, int Level)> Rises(IEnumerable<GrowthHour> hours)
    {
        int level = 0;
        foreach (var h in hours)
        {
            if (level > 0 && h.Level > level)
                yield return (h.At, h.Level);
            level = Math.Max(level, h.Level);
        }
    }

    private void DrawDayBot(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _dayRows.Count)
            return;
        var d = _dayRows[row];
        void Number(string text, double now, double past, Font? font = null)
        {
            double change = past > 0 ? now / past - 1 : 0;
            Cells.Two(g, r, text, font ?? _body, Theme.Text, past > 0 ? $"{(change >= 0 ? "▲" : "▼")} %{Math.Abs(change) * 100:0}" : "", _small,
                Math.Abs(change) < 0.05 ? Theme.Muted : change > 0 ? Theme.Green : Theme.Red, right: true);
        }
        switch (column)
        {
            case 0:
                Cells.Two(g, r, d.Name, _name, Theme.Text, (d.Now.Level > 0 ? $"Sv {d.Now.Level}" : "") + (d.Now.Market >= 10 ? $" · pazarda {Span(d.Now.Market)}" : "") + (d.Now.Fishing >= 10 ? $" · balıkta {Span(d.Now.Fishing)}" : ""), _small, Theme.Muted);
                break;
            case 1: Number(Span(d.Now.Farm), d.Now.Farm, d.Past.Farm); break;
            case 2: Number(Short(d.Now.Exp), d.Now.Exp, d.Past.Exp, _name); break;
            case 3: Number(d.Now.Kills.ToString("N0", Tr), d.Now.Kills, d.Past.Kills); break;
            case 4: Number(Short(d.Now.Yang), d.Now.Yang, d.Past.Yang); break;
            case 5:
                if (d.Items > 0)
                    Number(Short(d.Items), d.Items, d.PastItems);
                else
                    Cells.Line(g, "—", _body, r, Theme.Faint, right: true);
                break;
            default: Cells.Line(g, d.Now.Deaths.ToString(), _name, r, d.Now.Deaths > 0 ? Theme.Red : Theme.Faint, right: true); break;
        }
    }

    private void DrawDayEvent(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _dayEventRows.Count)
            return;
        var e = _dayEventRows[row];
        switch (column)
        {
            case 0:
                bool today = _span is Growth.Span.Today or Growth.Span.Yesterday;
                Cells.Line(g, (e.Death ? "" : "~ ") + e.At.ToString(today ? "HH:mm" : "d MMM HH:mm", Tr), _small, r, Theme.Muted);
                break;
            case 1: Cells.Line(g, e.Name, _name, r, ColorOf(e.Name)); break;
            default:
                int s = P(15);
                Icons.Draw(g, e.Death ? "skull" : "spark", new RectangleF(r.X, r.Y + (r.Height - s) / 2f, s, s), e.Death ? Theme.Red : Theme.Green, 1.8f);
                Cells.Line(g, e.Text, _body, new Rectangle(r.X + s + P(8), r.Y, r.Width - s - P(8), r.Height), Theme.Text);
                break;
        }
    }

    private void DrawDayItem(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _dayItemRows.Count)
            return;
        var i = _dayItemRows[row];
        switch (column)
        {
            case 0:
                int icon = P(32);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + (r.Height - icon) / 2f, icon, icon), i.Name, i.Vnum, false);
                Cells.Two(g, new Rectangle(r.X + icon + P(9), r.Y, r.Width - icon - P(9), r.Height), i.Name, _body, Theme.Text, i.Who, _small, Theme.Muted);
                break;
            case 1: Cells.Line(g, i.Count.ToString("N0", Tr), _body, r, Theme.Text, right: true); break;
            default:
                Cells.Two(g, r, i.Worth > 0 ? Short(i.Worth) : "—", _name, i.From is Wealth.From.Sold or Wealth.From.Asked ? Theme.GoldLight : Theme.Muted,
                    i.Count > 1 && i.Price > 0 ? "tanesi " + Short(i.Price) : "", _small, Theme.Faint, right: true);
                break;
        }
    }
}
