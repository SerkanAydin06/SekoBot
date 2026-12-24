using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>Al-sat: items for sale far under what they really sell for, and in which shops to buy them (<see cref="Flips"/>).</summary>
internal sealed partial class MarketForm
{
    private Card _flipBar = null!, _flipCard = null!, _buyCard = null!;
    private TextBox _budget = null!;
    private Field _budgetBox = null!;
    private Label _flipNote = null!;
    private Toggle _flipTell = null!;
    private TextBox _flipLeast = null!;
    private Field _flipLeastBox = null!;
    private ProTable _flipList = null!, _buyList = null!;
    private ProButton _flipGo = null!, _flipAll = null!;
    private List<Flips.Row> _flipAllRows = [], _flipRows = [];
    private int _flipTurn;
    private MarketHistory? _flipHistory;

    private Flips.Row? FlipPicked => _flipList.Selected is >= 0 and var i && i < _flipRows.Count ? _flipRows[i] : null;

    private void BuildFlips()
    {
        _flipBar = new Card();
        _flipCard = new Card { Caption = "UCUZA ALIP SATILACAKLAR" };
        _buyCard = new Card { Caption = "NEREDEN ALINACAK" };
        Controls.AddRange([_flipBar, _flipCard, _buyCard]);
        (_budget, _budgetBox) = PriceBox(_flipBar, "Bütçen (ör. 20m)");
        _flipNote = Note(_flipBar);
        _flipTell = Switch(_flipBar, "Telegram'a yaz, en az kâr", _profile.MarketFlipTell);
        _tips.SetToolTip(_flipTell, "Pazar takibi, en az bu kadar kâr bırakacak bir ilan okuyunca hemen haber verir");
        _flipTell.CheckedChanged += (_, _) => { _profile.MarketFlipTell = _flipTell.Checked; _save(); };
        (_flipLeast, _flipLeastBox) = PriceBox(_flipBar, "300 bin");
        _flipLeast.Text = MarketBoard.Short(_profile.MarketFlipLeast);
        _flipLeast.TextChanged += (_, _) =>
        {
            if (YangText.Parse(_flipLeast.Text) is not (>= 1000 and var least))
                return;
            _profile.MarketFlipLeast = least;
            _save();
        };
        _budget.TextChanged += (_, _) => FillFlips();
        _flipList = new ProTable
        {
            EmptyIcon = "tag", EmptyTitle = "Şu an fırsat yok",
            EmptyText = "Gerçekten satıldığı fiyattan en az %30 ucuza duran eşya bulunmadı. Pazar takibi dükkânları okudukça burası dolar.",
        };
        _flipList.SetColumns(new("EŞYA", 180, Flex: true, Sorts: false), new("ALINACAK", 84, Right: true, Sorts: false), new("MALİYET", 84, Right: true, Sorts: false), new("SATILIR (TANESİ)", 116, Right: true, Sorts: false),
            new("GÜNDE SATIŞ", 94, Right: true, Drop: 1, Sorts: false), new("TAHMİNİ KÂR", 104, Right: true, Sorts: false), new("SON 7 GÜN", 84, Drop: 2, Sorts: false));
        _flipList.Cell = DrawFlip;
        _flipList.Mark = row => row < _flipRows.Count && _flipRows[row].Left > 0 ? Theme.Yellow : null;
        _flipList.Tip = (row, _) => row >= _flipRows.Count ? null : _flipRows[row] is var f
            ? $"{f.Sales:N0} gerçek satıştan hesaplandı; satışların dörtte üçü {Each(f.Price)} ya da üstüneydi.\nAlınacak kadarı ~{f.SellDays.ToString("0.#", Tr)} günde satılır." +
              (f.Left > 0 ? $"\nDikkat: {f.Left} ucuz ilan daha var, onlar da rakip olur." : "") : null;
        _flipList.Picked += _ => ShowBuy();
        _flipList.ItemOf = row => row < _flipRows.Count ? (_flipRows[row].Name, "") : null;
        _flipList.Opened += _ => { if (FlipPicked is { } f) ShowSalesOf(f.Name); };
        _flipCard.Controls.Add(_flipList);
        _buyList = new ProTable { EmptyIcon = "store", EmptyTitle = "Soldan bir eşya seç", EmptyText = "Alınacak ilanlar ve dükkânları burada görünür." };
        _buyList.SetColumns(new("DÜKKÂN", 110, Flex: true, Sorts: false), new("ADET", 50, Right: true, Sorts: false), new("FİYAT", 92, Right: true, Sorts: false));
        _buyList.Cell = (g, row, column, r) =>
        {
            if (FlipPicked is not { } f || row >= f.Buy.Count)
                return;
            var l = f.Buy[row];
            if (column == 0)
                Cells.Two(g, r, l.Owner, _name, Theme.Text, Ago(l.Seen) + " okundu", _small, Theme.Muted);
            else if (column == 1)
                Cells.Line(g, l.Count.ToString("N0", Tr), _body, r, Theme.Text, right: true);
            else
                Cells.Two(g, r, MarketBoard.Short(l.Price), _name, Theme.GoldLight, l.Count > 1 ? "tanesi " + MarketBoard.Short(l.UnitPrice) : "", _small, Theme.Faint, right: true);
        };
        _buyList.Opened += _ => GoToFlip();
        _buyCard.Controls.Add(_buyList);
        _flipGo = Button(_buyCard, "Dükkâna götür", "walk", ButtonKind.Gold);
        _flipAll = Button(_buyCard, "Bütün satışları", "list", ButtonKind.Ghost);
        _flipGo.Click += (_, _) => GoToFlip();
        _flipAll.Click += (_, _) => { if (FlipPicked is { } f) ShowSalesOf(f.Name); };
    }

    private static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");

    private void ArrangeFlips(int gap, int y, int inner, int bottom)
    {
        _flipBar.Visible = _flipCard.Visible = _buyCard.Visible = _tab == Tab.Flips;
        if (_tab != Tab.Flips)
            return;
        _flipBar.SetBounds(gap, y, inner, P(54));
        Place(_budgetBox, P(12), P(10), P(170), P(34));
        Place(_flipLeastBox, inner - P(102), P(10), P(90), P(34));
        Place(_flipTell, inner - P(102) - P(206), P(10), P(200), P(34));
        Place(_flipNote, P(196), P(10), inner - P(196) - P(316), P(34));
        y += P(54) + gap;
        int right = Math.Clamp((int)(inner * 0.31f), P(290), P(420));
        _flipCard.SetBounds(gap, y, inner - right - gap, bottom - y);
        _buyCard.SetBounds(gap + inner - right, y, right, bottom - y);
        _flipList.SetBounds(P(8), P(34), _flipCard.Width - P(14), _flipCard.Height - P(42));
        int half = (right - P(32)) / 2, by = _buyCard.Height - P(46);
        _buyList.SetBounds(P(8), P(34), right - P(14), by - P(42));
        Place(_flipGo, P(12), by, half, P(34));
        Place(_flipAll, P(20) + half, by, half, P(34));
    }

    private void ShowFlips()
    {
        var engine = _engine();
        int turn = ++_flipTurn;
        Task.Run(() =>
        {
            if (Read(engine, again: true) is not { } data)
                return (Rows: new List<Flips.Row>(), Updated: default(DateTime), Card: (FlipCard.Result?)null, History: (MarketHistory?)null);
            var junk = Junk();
            var sales = data.Book.Sales?.All() ?? [];
            return (Rows: Flips.Of(data.Book.AllListings(), sales, data.Book.Own, junk.Contains, DateTime.Now), data.Updated,
                Card: (FlipCard.Result?)FlipCard.Judge(FlipCard.Load(FlipCard.File(data.Book.Folder ?? BotEngine.MarketFolder, data.Book.Map)), sales, DateTime.Now), data.History);
        }).ContinueWith(done =>
        {
            if (IsDisposed || turn != _flipTurn)
                return;
            if (done.IsFaulted)
            {
                Tell("Fırsatlar hesaplanamadı; birazdan yeniden dene.");
                return;
            }
            (_flipAllRows, _shownUpdate, var card, _flipHistory) = done.Result;
            _flipCard.CaptionRight = card switch
            {
                { Judged: >= 5 } => $"Karne: {card.Judged:N0} önerinin %{100.0 * card.Held / card.Judged:0}'i tuttu",
                { Judged: > 0 } => $"Karne: {card.Judged} önerinin {card.Held} tanesi tuttu",
                { First: DateTime first } => $"Karne: ilk sonuç {first.ToString("d MMM HH:mm", Tr)}",
                _ => "Karne: pazar takibiyle başlar",
            };
            FillFlips();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void FillFlips()
    {
        string? picked = FlipPicked?.Name;
        double budget = YangText.Parse(_budget.Text) ?? 0;
        _flipRows = Flips.Within(_flipAllRows, budget);
        _flipNote.Text = _flipRows.Count == 0 ? (budget > 0 && _flipAllRows.Count > 0 ? "Bu bütçeye uygun fırsat yok" : "") :
            $"{_flipRows.Count:N0} eşya · alımı {MarketBoard.Short(_flipRows.Sum(f => f.Cost))} · tahmini kâr {MarketBoard.Short(_flipRows.Sum(f => f.Profit))}";
        int at = _flipRows.FindIndex(f => f.Name == picked);
        _flipList.SetCount(_flipRows.Count, at >= 0 ? at : _flipRows.Count > 0 ? 0 : -1);
        ShowBuy();
    }

    private void ShowBuy()
    {
        _buyCard.Caption = FlipPicked is { } f ? $"NEREDEN ALINACAK · {f.Buy.Count} ilan" : "NEREDEN ALINACAK";
        _flipGo.Visible = _flipAll.Visible = FlipPicked != null;
        _buyList.SetCount(FlipPicked?.Buy.Count ?? 0, FlipPicked != null ? 0 : -1, toTop: true);
        _buyCard.Invalidate();
    }

    private void GoToFlip()
    {
        if (FlipPicked is { } f && _buyList.Selected is >= 0 and var i && i < f.Buy.Count)
            GoTo(f.Buy[i]);
    }

    private void DrawFlip(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _flipRows.Count)
            return;
        var f = _flipRows[row];
        switch (column)
        {
            case 0:
                int icon = r.Height - P(12);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + P(6) + 0.5f, icon, icon), f.Name, f.Vnum, false);
                Cells.Two(g, new Rectangle(r.X + icon + P(10), r.Y, r.Width - icon - P(10), r.Height), f.Name, _name, Theme.Text,
                    f.Left > 0 ? $"{f.Left} ucuz ilan daha var" : $"{f.Buy.Count} ilan", _small, f.Left > 0 ? Theme.Yellow : Theme.Muted);
                break;
            case 1: Cells.Line(g, f.Pieces.ToString("N0", Tr), _body, r, Theme.Text, right: true); break;
            case 2: Cells.Line(g, MarketBoard.Short(f.Cost), _body, r, Theme.Text, right: true); break;
            case 3: Cells.Two(g, r, Each(f.Price), _name, Theme.GoldLight, "aldığın " + MarketBoard.Short(f.Cost / f.Pieces), _small, Theme.Faint, right: true); break;
            case 4: Cells.Line(g, f.PerDay >= 10 ? f.PerDay.ToString("N0", Tr) : f.PerDay.ToString("0.#", Tr), _body, r, Theme.Muted, right: true); break;
            case 5: Cells.Line(g, "+" + MarketBoard.Short(f.Profit), _name, r, Theme.Green, right: true); break;
            case 6: DrawWeek(g, r, MarketPrice.Key(f.Name, ""), _flipHistory); break;
        }
    }
}
