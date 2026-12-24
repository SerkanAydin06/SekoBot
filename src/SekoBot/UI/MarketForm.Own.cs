using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>Dükkânım: what the user's own characters sell, who sells it cheaper, and what sold (<see cref="OwnShops"/>).</summary>
internal sealed partial class MarketForm
{
    private Card _ownBar = null!, _ownCard = null!, _soldCard = null!;
    private Label _ownNote = null!;
    private Toggle _ownTell = null!;
    private ProTable _ownList = null!, _soldList = null!;
    private List<OwnShops.Item> _ownRows = [];
    private List<MarketSale> _soldRows = [];
    private int _ownTurn;

    private void BuildOwn()
    {
        _ownBar = new Card();
        _ownCard = new Card { Caption = "SATIŞTAKİ EŞYALARIN" };
        _soldCard = new Card { Caption = "SATILANLAR (14 GÜN)" };
        Controls.AddRange([_ownBar, _ownCard, _soldCard]);
        _ownNote = Note(_ownBar);
        _ownTell = Switch(_ownBar, "Satılınca Telegram'a yaz", _profile.MarketOwnTell);
        _ownTell.CheckedChanged += (_, _) => { _profile.MarketOwnTell = _ownTell.Checked; _save(); };
        _ownList = new ProTable
        {
            EmptyIcon = "store", EmptyTitle = "Pazarda dükkânın görünmüyor",
            EmptyText = "Karakterlerinden biri dükkân açınca pazar taraması onu bulur; ürünleri, rakip fiyatlar ve satılanlar burada görünür.",
        };
        _ownList.SetColumns(new("EŞYA", 190, Flex: true, Sorts: false), new("SENİN FİYATIN", 110, Right: true, Sorts: false), new("EN UCUZ RAKİP", 112, Right: true, Sorts: false),
            new("DURUM", 122, Sorts: false), new("DÜKKÂN", 100, Drop: 1, Sorts: false));
        _ownList.Cell = DrawOwn;
        _ownList.Mark = row => row < _ownRows.Count && _ownRows[row].Cheaper > 0 ? Theme.Red : null;
        _ownList.Tip = (row, _) => row >= _ownRows.Count ? null : string.Join("\n", new[]
        {
            _ownRows[row].Sale.Name, _ownRows[row].Sale.Bonuses.Replace(", ", "\n"),
            _ownRows[row].Market > 0 ? $"Piyasa: {BotEngine.MarketYang(_ownRows[row].Market)}" : "",
            _ownRows[row].Advice > 0 ? $"En ucuz olmak için: {Each(_ownRows[row].Advice)}" : "", "Çift tıkla: bütün satıcıları göster",
        }.Where(t => t.Length > 0));
        _ownList.ItemOf = row => row < _ownRows.Count ? (_ownRows[row].Sale.Name, _ownRows[row].Sale.Bonuses) : null;
        _ownList.Opened += row => { if (row < _ownRows.Count) ShowSalesOf(_ownRows[row].Sale.Name); };
        _ownCard.Controls.Add(_ownList);
        _soldList = new ProTable { ItemOf = row => row < _soldRows.Count ? (_soldRows[row].Name, _soldRows[row].Bonuses) : null, EmptyIcon = "coin", EmptyTitle = "Henüz satış görülmedi", EmptyText = "Dükkânın yeniden okununca eksilen ürünler burada yazar. Dükkândan geri aldığın da satılmış görünür." };
        _soldList.SetColumns(new("EŞYA", 130, Flex: true, Sorts: false), new("TUTAR", 90, Right: true, Sorts: false));
        _soldList.Cell = (g, row, column, r) =>
        {
            if (row >= _soldRows.Count)
                return;
            var s = _soldRows[row];
            if (column == 0)
                Cells.Two(g, r, (s.Count > 1 ? $"{s.Count:N0} × " : "") + s.Name, _name, Theme.Text, $"{s.Seller} · {Ago(s.At)}", _small, Theme.Muted);
            else
                Cells.Line(g, MarketBoard.Short(s.Price * s.Count), _name, r, Theme.GoldLight, right: true);
        };
        _soldCard.Controls.Add(_soldList);
    }

    private void ArrangeOwn(int gap, int y, int inner, int bottom)
    {
        _ownBar.Visible = _ownCard.Visible = _soldCard.Visible = _tab == Tab.Own;
        if (_tab != Tab.Own)
            return;
        _ownBar.SetBounds(gap, y, inner, P(50));
        int tell = P(210);
        Place(_ownNote, P(14), P(8), inner - tell - P(40), P(34));
        Place(_ownTell, inner - tell - P(12), P(8), tell, P(34));
        y += P(50) + gap;
        int right = Math.Clamp((int)(inner * 0.31f), P(290), P(420));
        _ownCard.SetBounds(gap, y, inner - right - gap, bottom - y);
        _soldCard.SetBounds(gap + inner - right, y, right, bottom - y);
        _ownList.SetBounds(P(8), P(34), _ownCard.Width - P(14), _ownCard.Height - P(42));
        _soldList.SetBounds(P(8), P(34), _soldCard.Width - P(14), _soldCard.Height - P(42));
    }

    private void ShowOwn()
    {
        var engine = _engine();
        int turn = ++_ownTurn;
        Task.Run(() =>
        {
            if (Read(engine, again: true) is not { } data)
                return (Rows: new List<OwnShops.Item>(), Sold: new List<MarketSale>(), Updated: default(DateTime));
            return (Rows: OwnShops.Of(data.Book.AllListings(), data.Stats, data.Book.Own), Sold: OwnShops.Sold(data.Book.Sales?.All() ?? [], data.Book.Own), data.Updated);
        }).ContinueWith(done =>
        {
            if (IsDisposed || turn != _ownTurn)
                return;
            if (done.IsFaulted)
            {
                Tell("Dükkânların okunamadı; birazdan yeniden dene.");
                return;
            }
            (_ownRows, _soldRows, _shownUpdate) = done.Result;
            int shops = _ownRows.Select(r => r.Sale.ShopId).Distinct().Count(), cheaper = _ownRows.Count(r => r.Cheaper > 0);
            var week = _soldRows.Where(s => s.At > DateTime.Now.AddDays(-7)).ToList();
            _ownNote.Text = (shops == 0 ? "Şu an açık dükkân yok" : $"{shops} dükkân · {_ownRows.Count:N0} ürün · toplam {MarketBoard.Short(_ownRows.Sum(r => (double)r.Sale.Price))}" +
                (cheaper > 0 ? $" · {cheaper} üründe senden ucuzu var" : " · en ucuz sensin")) + $"  |  7 günde {week.Count:N0} satış, {MarketBoard.Short(week.Sum(s => s.Price * s.Count))}";
            _ownList.SetCount(_ownRows.Count, _ownList.Selected);
            _soldList.SetCount(_soldRows.Count, _soldList.Selected);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void DrawOwn(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _ownRows.Count)
            return;
        var i = _ownRows[row];
        var l = i.Sale;
        switch (column)
        {
            case 0:
                int icon = r.Height - P(12);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + P(6) + 0.5f, icon, icon), l.Name, l.Vnum, l.Bonuses.Length > 0);
                Cells.Two(g, new Rectangle(r.X + icon + P(10), r.Y, r.Width - icon - P(10), r.Height), (l.Count > 1 ? $"{l.Count:N0} × " : "") + l.Name, _name, Theme.Text, l.Bonuses, _small, Color.FromArgb(184, 166, 240));
                break;
            case 1:
                Cells.Two(g, r, Each(l.UnitPrice), _name, Theme.GoldLight, l.Count > 1 ? "hepsi " + MarketBoard.Short(l.Price) : "", _small, Theme.Faint, right: true);
                break;
            case 2:
                if (i.Rival > 0)
                    Cells.Two(g, r, Each(i.Rival), _body, i.Cheaper > 0 ? Theme.Red : Theme.Muted, i.RivalSeller, _small, Theme.Faint, right: true);
                else
                    Cells.Line(g, "—", _body, r, Theme.Faint, right: true);
                break;
            case 3:
                var (text, color) = i.Rival <= 0 ? ("tek satan sensin", Theme.Blue) : i.Cheaper > 0 ? ($"{i.Cheaper} kişi ucuz", Theme.Red) : ("en ucuz sensin", Theme.Green);
                Cells.Pill(g, text, _pill, r, color);
                break;
            case 4:
                Cells.Two(g, r, l.Owner, _body, Theme.Text, Ago(l.Seen), _small, Theme.Faint);
                break;
        }
    }
}
