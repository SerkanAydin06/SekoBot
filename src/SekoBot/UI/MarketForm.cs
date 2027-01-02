using System.Drawing.Drawing2D;
using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The market window ("Pazar"): everything the market bot read, to find an item fast with all its details. A header (the
/// server, the views, the continuous watch), the list's numbers in a strip, then one of four views:
/// <list type="bullet">
/// <item>İlanlar: every sale, searched while typing, filtered by kind, a bonus of at least a value, price, seller.</item>
/// <item>Kelepirler: the same list with only the sales far enough under the market price, the furthest first.</item>
/// <item>Fiyatlar: every item with its market price, usual range, the last month and the change in a week.</item>
/// <item>Arananlar: items to be told about or bought at a price, and how the watch tells (<c>MarketForm.Wanted.cs</c>).</item>
/// </list>
/// On the right of the sales the one picked (<see cref="MarketDetail"/>), what else its seller sells, and the walk to the shop.
/// The list is read and ordered on a worker: typing never waits for tens of thousands of sales. Placed by hand for every
/// size and screen scale (<see cref="Arrange"/>).
/// </summary>
internal sealed partial class MarketForm : Form
{
    private readonly Func<BotEngine?> _engine;
    private readonly BotProfile _profile;
    private readonly Action _save;
    private readonly Action<string> _log;
    private readonly Action<bool> _startScan;
    private readonly Action _stopScan;

    internal enum Tab { Sales, Deals, Prices, Wanted, Own, Flips }
    private enum Order { Suggested, Cheapest, Dearest, Gain, Profit, BonusValue, Score, NewShop, Name, Seller, Nearest, Count, Read }
    private static readonly string[] OrderNames =
        ["Önerilen sıra", "En ucuz", "En pahalı", "En kârlı", "En indirimli", "Efsun değeri", "Efsun puanı", "En yeni dükkân", "Ada göre", "Satıcıya göre", "En yakın", "Adedi çok", "Son okunan"];
    private static readonly string[] PriceOrderNames = ["Çok satılan", "En pahalı", "En ucuz", "En çok düşen", "En çok yükselen", "Ada göre"];

    private const int Max = 5000;

    // ── Parts ──
    private readonly Panel _head, _foot;
    private readonly NavButton[] _tabs;
    private readonly ProButton _watch, _once;
    private readonly IconButton _report, _excel;
    private readonly MarketStrip _strip;
    private readonly Card _filters, _listCard, _detailCard;
    private readonly TextBox _find, _min, _max, _seller, _least;
    private readonly Field _findBox, _minBox, _maxBox, _sellerBox, _leastBox;
    private readonly ComboBox _group, _bonus, _sort;
    private readonly Toggle _onlyBonused, _autoRefresh;
    private readonly ProButton _clear, _refresh;
    private readonly Label _count;
    private readonly ProTable _list, _sellerItems;
    private readonly MarketDetail _detail;
    private readonly Label _sellerTitle;
    private readonly ProButton _go, _want, _all, _copy;
    private readonly ProTip _tips = new() { InitialDelay = 400 };

    private readonly Card _priceFilters, _priceCard;
    private readonly TextBox _priceFind;
    private readonly Field _priceFindBox;
    private readonly ComboBox _priceSort;
    private readonly Toggle _priceBonused;
    private readonly Label _priceCount;
    private readonly ProTable _prices;

    private readonly Font _name = new("Segoe UI", 9.5f, FontStyle.Bold), _body = new("Segoe UI", 9.5f), _small = new("Segoe UI", 8.25f),
        _pill = new("Segoe UI", 8.25f, FontStyle.Bold);

    // ── State ──
    private Tab _tab = Tab.Sales;
    private List<SaleRow> _rows = [];
    private List<PriceLine> _priceRows = [];
    private List<MarketListing> _sellerRows = [];
    private List<string?> _groupKeys = [];
    private MarketListing? _picked;
    private DateTime _searchedAt, _shownUpdate, _toastUntil;
    private string _toast = "";
    private int _turn;
    private bool _filling, _started;
    private readonly System.Windows.Forms.Timer _typing = new() { Interval = 250 }, _tick = new() { Interval = 1000 };

    /// <summary>A sale of the list with how its price stands (see <see cref="Versus"/>), worked out once.</summary>
    internal sealed record SaleRow(MarketListing Sale, double? Off, bool Guess, double Market, double? Away);

    /// <summary>An item of the price list.</summary>
    internal sealed record PriceLine(ItemStats Stats, string Name, string Bonuses, double? Trend, int Vnum, float[] Curve);

    public MarketForm(Func<BotEngine?> engine, BotProfile profile, Action save, Action<string> log, Action<bool> startScan, Action stopScan)
    {
        _engine = engine;
        _profile = profile;
        _save = save;
        _log = log;
        _startScan = startScan;
        _stopScan = stopScan;
        Text = "PARDUS — Pazar";
        AppIcon.Use(this);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        KeyPreview = true;
        DoubleBuffered = true;

        // ── Header: the views and the watch ──
        _head = new HeadPanel { BackColor = Theme.Rail };
        Controls.Add(_head);
        (string Name, string Icon)[] tabs = [("İlanlar", "list"), ("Kelepirler", "tag"), ("Fiyatlar", "trend"), ("Arananlar", "target"), ("Dükkânım", "store"), ("Al-sat", "coin")];
        _tabs = [.. tabs.Select((t, i) =>
        {
            var button = new NavButton { Text = t.Name, Icon = t.Icon, Tag = t.Icon, Segment = true, Selected = i == 0, Font = new Font("Segoe UI", 9.5f) };
            button.Click += (_, _) => Show((Tab)i);
            _head.Controls.Add(button);
            return button;
        })];
        _watch = Button(_head, "Sürekli takip", "refresh", ButtonKind.Gold);
        _watch.Click += (_, _) => { if (_engine()?.ScanningMarket == true) _stopScan(); else _startScan(true); UpdateStatus(); };

        // ── Footer: what the watch does now ──
        _foot = new FootPanel(this) { BackColor = Theme.Rail };
        Controls.Add(_foot);
        _once = Button(_foot, "Bir kez tara", "cart", ButtonKind.Ghost);
        _once.Click += (_, _) => { if (_engine()?.ScanningMarket == true) _stopScan(); else _startScan(false); UpdateStatus(); };
        _report = new IconButton { Icon = "map", Boxed = true };
        _excel = new IconButton { Icon = "table", Boxed = true };
        _report.Icon = "book";
        _foot.Controls.AddRange([_report, _excel]);
        _tips.SetToolTip(_report, "Pazar raporunu aç (sayfa olarak)");
        _tips.SetToolTip(_excel, "Bütün listeyi Excel'de aç");
        _report.Click += (_, _) => Open(BotEngine.LatestReport);
        _excel.Click += (_, _) => Open(BotEngine.LatestReport is string r ? Path.ChangeExtension(r, ".csv") : null);

        _strip = new MarketStrip();
        _strip.Clicked += i => { if (i == 2) Show(Tab.Deals); else if (i == 3) Show(Tab.Wanted); else if (i == 1) Show(Tab.Prices); else Show(Tab.Sales); };
        Controls.Add(_strip);

        // ── Sales: the filters ──
        _filters = new Card();
        Controls.Add(_filters);
        (_find, _findBox) = Box(_filters, "Eşya ya da efsun ara… (ör. kılıç +9, kavrama)", 10.5f);
        _group = Choice(_filters);
        _bonus = Choice(_filters);
        _bonus.DropDownWidth = 280;
        (_least, _leastBox) = Box(_filters, "en az");
        _sort = Choice(_filters);
        _sort.Items.AddRange([.. OrderNames]);
        _sort.SelectedIndex = 0;
        (_min, _minBox) = PriceBox(_filters, "En düşük fiyat");
        (_max, _maxBox) = PriceBox(_filters, "En yüksek (4,5m)");
        (_seller, _sellerBox) = Box(_filters, "Satıcı adı");
        _onlyBonused = Switch(_filters, "Yalnız efsunlu", false);
        _clear = Button(_filters, "Temizle", "x", ButtonKind.Quiet);
        _count = Note(_filters);
        // The list changes only when asked (or once a minute when ticked): the market bot reads shops all the
        // time, a list changing under the eyes jumps and loses rows (user, 2026-11-19).
        _autoRefresh = Switch(_filters, "Dakikada bir", profile.MarketAutoRefresh);
        _tips.SetToolTip(_autoRefresh, "Liste dakikada bir kendisi yenilensin");
        _autoRefresh.CheckedChanged += (_, _) => { _profile.MarketAutoRefresh = _autoRefresh.Checked; _save(); };
        _refresh = Button(_filters, "Yenile", "refresh", ButtonKind.Ghost);
        _refresh.Click += (_, _) => Search(keepPlace: true);

        // ── Sales: the list ──
        _listCard = new Card();
        Controls.Add(_listCard);
        _list = new ProTable { EmptyIcon = "search", ItemOf = row => row < _rows.Count ? (_rows[row].Sale.Name, _rows[row].Sale.Bonuses) : null };
        _listCard.Controls.Add(_list);
        _list.SetColumns(
            new("EŞYA", 210, Flex: true), new("ADET", 58, Right: true, Drop: 1), new("TANESİ", 118, Right: true),
            new("PİYASAYA GÖRE", 118), new("SATICI", 122, Drop: 2), new("OKUNDU", 78, Right: true, Drop: 3), new("SON 7 GÜN", 84, Drop: 4, Sorts: false));
        _list.Cell = DrawSale;
        _list.Tip = (row, column) => row >= _rows.Count ? null
            : column == 0 && _rows[row].Sale.Bonuses.Length > 0 ? _rows[row].Sale.Name + "\n" + _rows[row].Sale.Bonuses.Replace(", ", "\n")
            : column == 3 && _rows[row].Market > 0 ? $"Piyasa: {BotEngine.MarketYang(_rows[row].Market)}{(_rows[row].Guess ? " (tahmin)" : "")}" : null;
        _list.Picked += row => Pick(row < _rows.Count ? _rows[row] : null);
        _list.Opened += _ => GoToShop();
        _list.HeaderClicked += column => _sort.SelectedIndex = (int)(column switch
        {
            0 => Order.Name, 1 => Order.Count, 2 => (Order)_sort.SelectedIndex == Order.Cheapest ? Order.Dearest : Order.Cheapest,
            3 => Order.Profit, 4 => Order.Seller, _ => Order.Read,
        });

        // ── Sales: the one picked ──
        _detailCard = new Card();
        Controls.Add(_detailCard);
        _detail = new MarketDetail();
        _detailCard.Controls.Add(_detail);
        _sellerTitle = Note(_detailCard);
        _sellerTitle.Font = new Font("Segoe UI", 7.75f, FontStyle.Bold);
        _sellerItems = new ProTable { Header = false, RowUnits = 27, Font = new Font("Segoe UI", 9f), ItemOf = row => row < _sellerRows.Count ? (_sellerRows[row].Name, _sellerRows[row].Bonuses) : null };
        _sellerItems.SetColumns(new("", 150, Flex: true), new("", 90, Right: true));
        _sellerItems.Cell = (g, row, column, r) =>
        {
            if (row >= _sellerRows.Count)
                return;
            var l = _sellerRows[row];
            if (column == 0)
                Cells.Line(g, (l.Count > 1 ? $"{l.Count:N0} × " : "") + l.Name + (l.Bonuses.Length > 0 ? "  ✦" : ""), _small, r, l.Bonuses.Length > 0 ? Color.FromArgb(196, 178, 255) : Theme.Text);
            else
                Cells.Line(g, MarketBoard.Short(l.UnitPrice), _pill, r, Theme.GoldLight, right: true);
        };
        _sellerItems.Tip = (row, _) => row < _sellerRows.Count && _sellerRows[row].Bonuses.Length > 0 ? _sellerRows[row].Bonuses.Replace(", ", "\n") : null;
        _sellerItems.Picked += row =>
        {
            if (row < _sellerRows.Count)
                Pick(RowOf(_sellerRows[row]), sellerToo: false);
        };
        _detailCard.Controls.Add(_sellerItems);
        _go = Button(_detailCard, "Dükkâna götür", "walk", ButtonKind.Gold);
        _want = Button(_detailCard, "Bu fiyatı takip et", "target", ButtonKind.Ghost);
        _all = Button(_detailCard, "Bütün satışları", "list", ButtonKind.Ghost);
        _copy = Button(_detailCard, "Satıcıyı kopyala", "copy", ButtonKind.Ghost);
        _go.Click += (_, _) => GoToShop();
        _want.Click += (_, _) => WantPicked();
        _all.Click += (_, _) => { if (_picked != null) ShowSalesOf(_picked.Name); };
        _copy.Click += (_, _) =>
        {
            if (_picked == null)
                return;
            try { Clipboard.SetText(_picked.Owner); }
            catch (System.Runtime.InteropServices.ExternalException) { return; }
            Tell($"Satıcı adı kopyalandı: {_picked.Owner}");
        };

        // ── Prices ──
        _priceFilters = new Card();
        Controls.Add(_priceFilters);
        (_priceFind, _priceFindBox) = Box(_priceFilters, "Eşya ara…", 10.5f);
        _priceSort = Choice(_priceFilters);
        _priceSort.Items.AddRange([.. PriceOrderNames]);
        _priceSort.SelectedIndex = 0;
        _priceBonused = Switch(_priceFilters, "Efsunluları da göster", false);
        _priceCount = Note(_priceFilters);
        _priceCard = new Card();
        Controls.Add(_priceCard);
        _prices = new ProTable { EmptyIcon = "trend", ItemOf = row => row < _priceRows.Count ? (_priceRows[row].Name, _priceRows[row].Bonuses) : null };
        _prices.SetColumns(new("EŞYA", 220, Flex: true), new("PİYASA", 118, Right: true), new("NORMAL ARALIK", 130, Right: true, Drop: 2, Sorts: false),
            new("EN UCUZ", 150, Right: true, Sorts: true), new("SATICI", 92, Right: true, Drop: 1), new("SON 30 GÜN", 130, Drop: 3, Sorts: false), new("7 GÜNDE", 92, Right: true));
        _prices.Cell = DrawPrice;
        _prices.Opened += row => { if (row < _priceRows.Count) ShowSalesOf(_priceRows[row].Name); };
        _prices.HeaderClicked += column => _priceSort.SelectedIndex = column switch { 0 => 5, 1 => _priceSort.SelectedIndex == 1 ? 2 : 1, 3 => 2, 4 => 0, _ => _priceSort.SelectedIndex == 3 ? 4 : 3 };
        _priceCard.Controls.Add(_prices);

        BuildWanted();
        BuildOwn();
        BuildFlips();

        // Filters search while typing / picking.
        FillGroups();
        FillBonuses();
        _typing.Tick += (_, _) => { _typing.Stop(); Background.Step("Pazar araması", () => { if (_tab == Tab.Prices) FillPrices(); else Search(); }); };
        void Later() { if (_filling) return; _typing.Stop(); _typing.Start(); }
        foreach (var box in new[] { _find, _seller, _least, _min, _max, _priceFind })
            box.TextChanged += (_, _) => Later();
        _onlyBonused.CheckedChanged += (_, _) => Search();
        _group.SelectedIndexChanged += (_, _) => { if (_filling) return; FillBonuses(); Search(); };
        _bonus.SelectedIndexChanged += (_, _) => { if (_filling) return; _leastBox.Visible = _bonus.SelectedIndex > 0; Arrange(); Search(); };
        _sort.SelectedIndexChanged += (_, _) => Search();
        _priceSort.SelectedIndexChanged += (_, _) => FillPrices();
        _priceBonused.CheckedChanged += (_, _) => FillPrices();
        _group.DropDown += (_, _) => { if (BonusBook.Shared.Groups().Count + 1 != _group.Items.Count) FillGroups(); };
        _bonus.DropDown += (_, _) => FillBonuses();
        _clear.Click += (_, _) => { ClearFilters(); Search(); _find.Focus(); };
        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.F)
            {
                if (_tab is Tab.Prices)
                    _priceFind.Focus();
                else
                {
                    if (_tab is Tab.Wanted or Tab.Own or Tab.Flips)
                        Show(Tab.Sales);
                    _find.Focus();
                    _find.SelectAll();
                }
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.F5)
            {
                Search(keepPlace: true);
                e.SuppressKeyPress = true;
            }
        };

        _tick.Tick += (_, _) => Background.Step("Pazar penceresi", Tick);
        Load += (_, _) =>
        {
            Fx.Polish(this);
            // Drawn for 96 dpi, as large as the screen's scale; never bigger than the screen (a laptop: the buttons were off it).
            var work = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize = new Size(Math.Min(P(1000), work.Width), Math.Min(P(600), work.Height));
            var frame = Size - ClientSize;
            Size = new Size(Math.Min(P(1360) + frame.Width, work.Width), Math.Min(P(840) + frame.Height, work.Height));
            Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
            Arrange();
        };
        Shown += (_, _) =>
        {
            _started = true;
            Search();
            UpdateStatus();
            _tick.Start();
            _find.Focus();
        };
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => BeginInvoke(Arrange);
        FormClosed += (_, _) =>
        {
            _tick.Stop();
            _typing.Stop();
            _saved.Dispose();
            _turn++;
            _tips.Dispose();
        };
        Pick(null);
        Show(Tab.Sales);
    }

    // ── Building blocks ──

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private static (TextBox, Field) Box(Control parent, string hint, float size = 9.5f)
    {
        var box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", size) };
        StayingHint.Give(box, hint); // the search has the keyboard as the window opens
        var field = new Field(box);
        parent.Controls.Add(field);
        return (box, field);
    }

    /// <summary>A price typed as people write it ("4,5m"): red while it can't be read, written out when left.</summary>
    private static (TextBox, Field) PriceBox(Control parent, string hint)
    {
        var (box, field) = Box(parent, hint);
        box.TextChanged += (_, _) => box.ForeColor = YangText.Parse(box.Text) == null ? Theme.Red : Theme.Text;
        box.Leave += (_, _) => { if (YangText.Parse(box.Text) is long v) { string shown = YangText.Show(v); if (box.Text != shown) box.Text = shown; } };
        return (box, field);
    }

    private static ComboBox Choice(Control parent)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9.5f), MaxDropDownItems = 22 };
        parent.Controls.Add(box);
        Fx.DarkList(box);
        return box;
    }

    private static ProButton Button(Control parent, string text, string icon, ButtonKind kind)
    {
        var button = new ProButton { Text = text, Icon = icon, Kind = kind, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        parent.Controls.Add(button);
        return button;
    }

    private static Toggle Switch(Control parent, string text, bool on)
    {
        var box = new Toggle { Text = text, Checked = on, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9f) };
        parent.Controls.Add(box);
        return box;
    }

    private static Label Note(Control parent)
    {
        var label = new Label { AutoSize = false, AutoEllipsis = true, BackColor = Color.Transparent, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        parent.Controls.Add(label);
        return label;
    }

    private static void Place(Control c, int x, int y, int w, int h)
    {
        if (c is ComboBox box)
        {
            // A list's height follows its line height only.
            int line = Math.Max(12, h - 6);
            if (box.ItemHeight != line)
                box.ItemHeight = line;
            c.SetBounds(x, y + Math.Max(0, (h - box.Height) / 2), w, box.Height);
            return;
        }
        c.SetBounds(x, y, w, h);
    }

    // ── Places ──

    /// <summary>Everything put in its place for the window's size: narrower, the filters take a third line and the texts of the
    /// tabs get closer; lower, the strip of numbers, then parts of the sale picked are left out.</summary>
    private void Arrange()
    {
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 100 || h < 100 || _wantedList == null)
            return;
        SuspendLayout();
        int gap = P(10), headH = P(60), footH = P(44);
        _head.SetBounds(0, 0, w, headH);
        _foot.SetBounds(0, h - footH, w, footH);
        int watchW = P(164);
        Place(_watch, w - gap - P(4) - watchW, P(11), watchW, P(38));
        _watch.Visible = _once.Visible = !NoGame;
        _autoRefresh.Visible = !NoGame; // the center's list always renews itself
        int tabsLeft = P(212), tabW = Math.Min(P(134), (w - watchW - tabsLeft - 4 * gap) / _tabs.Length - P(4));
        for (int i = 0; i < _tabs.Length; i++)
        {
            Place(_tabs[i], tabsLeft + i * (tabW + P(4)), P(12), tabW, P(36));
            string icon = tabW >= P(110) ? (string)_tabs[i].Tag! : "";
            if (_tabs[i].Icon != icon)
                _tabs[i].Icon = icon;
        }
        Place(_once, w - gap - P(4) - P(132), P(7), P(132), P(30));
        Place(_excel, (NoGame ? w - gap - P(4) : _once.Left - P(8)) - P(32), P(7), P(32), P(30));
        Place(_report, _excel.Left - P(6) - P(32), P(7), P(32), P(30));

        int y = headH + gap, inner = w - 2 * gap;
        bool strip = h >= P(690);
        _strip.Visible = strip;
        if (strip)
        {
            _strip.SetBounds(gap, y, inner, P(62));
            y += P(62) + gap;
        }
        int bottom = h - footH - gap;
        bool sales = _tab is Tab.Sales or Tab.Deals;
        _filters.Visible = _listCard.Visible = _detailCard.Visible = sales;
        _priceFilters.Visible = _priceCard.Visible = _tab == Tab.Prices;
        if (sales)
            ArrangeSales(gap, y, inner, bottom);
        else if (_tab == Tab.Prices)
        {
            _priceFilters.SetBounds(gap, y, inner, P(54));
            Place(_priceFindBox, P(12), P(10), P(320), P(34));
            Place(_priceSort, P(342), P(10), P(160), P(34));
            Place(_priceBonused, P(516), P(10), P(186), P(34));
            Place(_priceCount, P(712), P(10), inner - P(724), P(34));
            _priceCard.SetBounds(gap, y + P(54) + gap, inner, bottom - y - P(54) - gap);
            _prices.SetBounds(P(8), P(4), _priceCard.Width - P(14), _priceCard.Height - P(12));
        }
        ArrangeWanted(gap, y, inner, bottom);
        ArrangeOwn(gap, y, inner, bottom);
        ArrangeFlips(gap, y, inner, bottom);
        ResumeLayout(true);
        _head.Invalidate();
        _foot.Invalidate();
    }

    private void ArrangeSales(int gap, int y, int inner, int bottom)
    {
        // The filters: one line of what is looked for, one of the limits.
        int pad = P(12), rowH = P(34), g = P(8), filtersH = 2 * rowH + g + 2 * P(10);
        _filters.SetBounds(gap, y, inner, filtersH);
        int right = inner - pad, row = P(10);
        int refreshW = P(126);
        Place(_refresh, right - refreshW, row, refreshW, rowH);
        Place(_autoRefresh, right - P(126), row + rowH + g, P(126), rowH);
        int edge = right - refreshW - g;
        int sortW = P(140), groupW = P(120), bonusW = P(180), leastW = _bonus.SelectedIndex > 0 ? P(66) : 0;
        int findW = Math.Max(P(200), edge - pad - sortW - groupW - bonusW - leastW - (leastW > 0 ? 4 : 3) * g);
        int x = pad;
        Place(_findBox, x, row, findW, rowH);
        x += findW + g;
        Place(_group, x, row, groupW, rowH);
        x += groupW + g;
        Place(_bonus, x, row, bonusW, rowH);
        x += bonusW + g;
        _leastBox.Visible = leastW > 0;
        if (leastW > 0)
        {
            Place(_leastBox, x, row, leastW, rowH);
            x += leastW + g;
        }
        Place(_sort, x, row, sortW, rowH);
        row += rowH + g;
        x = pad;
        Place(_minBox, x, row, P(136), rowH);
        x += P(136) + g;
        Place(_maxBox, x, row, P(136), rowH);
        x += P(136) + g;
        Place(_sellerBox, x, row, P(140), rowH);
        x += P(140) + P(12);
        Place(_onlyBonused, x, row, P(136), rowH);
        x += P(136) + g;
        Place(_clear, x, row, P(98), rowH);
        x += P(98) + P(10);
        Place(_count, x, row, Math.Max(0, edge - x), rowH);

        y += filtersH + gap;
        int detailW = Math.Clamp((int)(inner * 0.31f), P(340), P(460));
        _listCard.SetBounds(gap, y, inner - detailW - gap, bottom - y);
        _list.SetBounds(P(8), P(4), _listCard.Width - P(14), _listCard.Height - P(12));
        _detailCard.SetBounds(gap + inner - detailW, y, detailW, bottom - y);
        ArrangeDetail();
    }

    /// <summary>In the center no game is here to scan or walk with: those buttons are left out.</summary>
    internal bool NoGame { get; init; }

    private void ArrangeDetail()
    {
        int pad = P(16), w = _detailCard.Width - 2 * pad, h = _detailCard.Height, g = P(8);
        bool any = _picked != null;
        foreach (var button in new Control[] { _go, _want, _all, _copy })
            button.Visible = any && (button != _go || !NoGame);
        if (!any)
        {
            _sellerTitle.Visible = _sellerItems.Visible = false;
            _detail.SetBounds(pad, pad, w, h - 2 * pad);
            return;
        }
        int half = (w - g) / 2, by = h - pad - P(32);
        Place(_all, pad, by, half, P(32));
        Place(_copy, pad + half + g, by, w - half - g, P(32));
        by -= g + P(38);
        Place(_go, pad, by, half, P(38));
        if (NoGame)
            Place(_want, pad, by, w, P(38));
        else
            Place(_want, pad + half + g, by, w - half - g, P(38));
        int room = by - P(12) - pad;
        // The seller's other items get what is left; too little of it: left out (then the price history).
        int most = _detail.Needed(history: true), least = _detail.Needed(history: false);
        int listNeeds = P(24) + P(27) * Math.Min(3, Math.Max(1, _sellerRows.Count)) + 4;
        int detail = room >= most + listNeeds ? most : room >= least + listNeeds && room < most ? least : room >= most ? most : Math.Min(room, least);
        int rest = room - detail;
        bool seller = _sellerRows.Count > 1 && rest >= listNeeds;
        _detail.SetBounds(pad, pad, w, seller ? detail : room);
        _sellerTitle.Visible = _sellerItems.Visible = seller;
        if (seller)
        {
            Place(_sellerTitle, pad - 2, pad + detail + P(6), w, P(20));
            _sellerItems.SetBounds(pad - P(8), pad + detail + P(24), w + P(12), rest - P(24));
        }
    }

    /// <summary>The window's top: the mark, the title and the server.</summary>
    private sealed class HeadPanel : Panel
    {
        public HeadPanel() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = DeviceDpi / 96f;
            var tile = new RectangleF(14 * k, 11 * k, 38 * k, 38 * k);
            using (var path = Theme.RoundRect(tile, 9 * k))
            {
                using (var fill = new LinearGradientBrush(new RectangleF(tile.X, tile.Y - 1, tile.Width, tile.Height + 2), Accent.Tint(245, 205, 110), Accent.Tint(212, 152, 46), 90f))
                    g.FillPath(fill, path);
                Fx.Shine(g, path, tile, 70);
            }
            Icons.Draw(g, "store", RectangleF.Inflate(tile, -9 * k, -9 * k), Theme.OnGold, 2.1f);
            using var title = new Font("Segoe UI", 13f, FontStyle.Bold);
            using var sub = new Font("Segoe UI", 8.25f);
            int x = (int)(62 * k);
            Cells.Line(g, "Pazar", title, new Rectangle(x, (int)(9 * k), (int)(140 * k), title.Height), Theme.Text);
            Cells.Line(g, MarketServers.Current + " sunucusu", sub, new Rectangle(x + 1, (int)(33 * k), (int)(140 * k), sub.Height + 2), Theme.Muted);
            using var line = new Pen(Theme.Border);
            g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        }
    }

    /// <summary>The window's bottom: a dot and what the watch does (or what was just done).</summary>
    private sealed class FootPanel : Panel
    {
        private readonly MarketForm _form;
        public FootPanel(MarketForm form) { _form = form; DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = DeviceDpi / 96f;
            using (var line = new Pen(Theme.Border))
                g.DrawLine(line, 0, 0, Width, 0);
            bool toast = DateTime.Now < _form._toastUntil;
            var color = toast ? Theme.GoldLight : _form._statusColor;
            float d = 8 * k, x = 18 * k;
            using (var halo = new SolidBrush(Color.FromArgb(50, color)))
                g.FillEllipse(halo, x - 3 * k, (Height - d) / 2 - 3 * k, d + 6 * k, d + 6 * k);
            using (var dot = new SolidBrush(color))
                g.FillEllipse(dot, x, (Height - d) / 2, d, d);
            int left = (int)(36 * k), right = _form._report.Left - (int)(12 * k);
            Cells.Line(g, toast ? _form._toast : _form._status, _form._body, new Rectangle(left, 0, Math.Max(10, right - left), Height), toast ? Theme.GoldLight : Theme.Muted);
        }
    }

    // ── The views ──

    internal void Show(Tab tab)
    {
        bool list = _tab is Tab.Sales or Tab.Deals;
        bool changed = _tab != tab;
        _tab = tab;
        for (int i = 0; i < _tabs.Length; i++)
            _tabs[i].Selected = i == (int)tab;
        Arrange();
        if (!_started)
            return;
        if (tab == Tab.Prices)
            FillPrices();
        else if (tab == Tab.Wanted)
            ShowWanted();
        else if (tab == Tab.Own)
            ShowOwn();
        else if (tab == Tab.Flips)
            ShowFlips();
        else if (changed || !list)
        {
            if (changed)
                _picked = null;
            Search();
        }
    }

    private void ShowSalesOf(string name)
    {
        ClearFilters();
        _filling = true;
        _find.Text = name;
        _filling = false;
        if (_tab == Tab.Sales)
            Search();
        else
            Show(Tab.Sales);
    }

    private void Open(string? path)
    {
        if (path == null || !File.Exists(path))
        {
            Tell("Henüz pazar listesi yok: önce pazar haritasında tarat.");
            return;
        }
        try { Native.Processes.Open(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Tell("Açılamadı: " + path); }
    }

    /// <summary>Something done or refused: in the log, and for a while at the bottom of this window.</summary>
    private void Tell(string text, bool log = false)
    {
        if (log)
            _log(text);
        _toast = text;
        _toastUntil = DateTime.Now.AddSeconds(6);
        _foot.Invalidate();
    }

    // ── Filters ──

    private void FillGroups()
    {
        bool was = _filling;
        _filling = true;
        string? keep = _group.SelectedIndex > 0 ? _groupKeys[_group.SelectedIndex] : null;
        _groupKeys = [null, .. BonusBook.Shared.Groups()];
        _group.Items.Clear();
        _group.Items.AddRange([.. _groupKeys.Select(g => g == null ? "Her tür" : BonusBook.GroupName(g))]);
        _group.SelectedIndex = keep != null && _groupKeys.IndexOf(keep) is > 0 and var i ? i : 0;
        _filling = was;
    }

    private void FillBonuses()
    {
        bool was = _filling;
        _filling = true;
        string? group = _group.SelectedIndex > 0 ? _groupKeys[_group.SelectedIndex] : null;
        string? keep = _bonus.SelectedIndex > 0 ? _bonus.SelectedItem as string : null;
        _bonus.Items.Clear();
        _bonus.Items.Add("Her efsun");
        _bonus.Items.AddRange([.. BonusBook.Shared.Names(group)]);
        _bonus.SelectedIndex = keep != null && _bonus.Items.IndexOf(keep) is > 0 and var i ? i : 0;
        _filling = was;
    }

    private void ClearFilters()
    {
        _filling = true;
        _find.Text = _seller.Text = _least.Text = _min.Text = _max.Text = "";
        _group.SelectedIndex = 0;
        _bonus.SelectedIndex = 0;
        _onlyBonused.Checked = false;
        _sort.SelectedIndex = 0;
        _filling = false;
        Arrange();
    }

    private MarketQuery Query() => new(_find.Text,
        _group.SelectedIndex > 0 ? _groupKeys[_group.SelectedIndex] : null,
        _bonus.SelectedIndex > 0 ? _bonus.SelectedItem as string : null,
        int.TryParse(_least.Text.Trim(), out int least) ? least : 0,
        MarketSort.Cheapest, YangText.Parse(_min.Text) ?? 0, YangText.Parse(_max.Text) ?? 0, _onlyBonused.Checked, _seller.Text);

    // ── The list, read on a worker ──

    private static readonly object OfflineGate = new();
    private MarketData? _data;
    private readonly SavedMarket _saved = new(() => BotEngine.MarketFolder);
    private DateTime _savedAt;

    /// <summary>The market as read at one time: its numbers, the prices, the deals counted.</summary>
    private sealed record MarketData(MarketBook Book, DateTime Updated, IReadOnlyDictionary<string, ItemStats> Stats, MarketHistory? History,
        IReadOnlyDictionary<string, int> Vnums, int Deals, int DealPercent, IReadOnlyList<WantRow> Wanted, string Engine);

    /// <summary>The engine's market, else the one read last (the window works without a game too); worked out again only when it changed.</summary>
    private MarketData? Read(BotEngine? engine, bool again)
    {
        lock (OfflineGate)
        {
            MarketBook? book;
            MarketHistory? history;
            if (engine != null)
                (book, history) = (engine.CurrentMarket(), engine.CurrentHistory());
            else
            {
                _saved.Read();
                (book, history) = (_saved.Book, _saved.History);
            }
            if (book == null)
                return null;
            var old = _data;
            string from = engine == null ? "" : "oyun";
            int percent = Math.Clamp(_profile.MarketDealPercent, 10, 90);
            if (old != null && ReferenceEquals(old.Book, book) && old.Engine == from && old.DealPercent == percent && (!again || old.Updated == book.Updated))
                return old;
            var updated = book.Updated;
            var stats = engine?.MarketStats() ?? (old != null && ReferenceEquals(old.Book, book) ? old.Stats
                : book.Stats().DistinctBy(x => x.Name, MarketBook.NameComparer).ToDictionary(x => x.Name, MarketBook.NameComparer));
            var all = book.Find(new MarketQuery(""), BonusBook.Shared, int.MaxValue, allowEmpty: true);
            var vnums = new Dictionary<string, int>(MarketBook.NameComparer);
            foreach (var l in all)
                vnums.TryAdd(l.Name, l.Vnum);
            var junk = Junk();
            var usual = new Dictionary<string, double>();
            int deals = all.Where(l => IsDeal(l, stats, history, junk, percent, usual)).DistinctBy(Key).Count();
            return new MarketData(book, updated, stats, history, vnums, deals, percent, WantedNow(all), from);
        }
    }

    /// <summary>The items the user throws away: junk in the market too (see <see cref="BotEngine.MarketJunk"/>; here without a game).</summary>
    private HashSet<string> Junk() => _profile.LootThrow.ToArray().Select(Memory.ItemBook.NameOf).ToHashSet(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>The rule the watch tells deals by: so much under the usual price (today's with the week before), no junk, no own shop.</summary>
    private static bool IsDeal(MarketListing l, IReadOnlyDictionary<string, ItemStats> stats, MarketHistory? history, HashSet<string> junk, int percent, Dictionary<string, double> usual)
    {
        if (!BotEngine.PricedByName(l.Name))
            return false;
        string key = MarketPrice.Key(l.Name, l.Bonuses);
        if (!stats.TryGetValue(key, out var group) || group.Comparable is not { } s || junk.Contains(l.Name) || OwnCharacters.Has(l.Owner))
            return false;
        if (!usual.TryGetValue(key, out double price))
            usual[key] = price = MarketPrice.Usual(s.Average, history?.WeekBefore(key, DateTime.Now) ?? []);
        return BotEngine.IsDeal(l.UnitPrice, s with { Average = price }, percent);
    }

    /// <summary>Searches again with the filters set.</summary>
    /// <param name="keepPlace">The same list refreshed: the place in it and the sale picked stay.</param>
    private void Search(bool keepPlace = false)
    {
        if (!_started || _filling)
            return;
        var engine = _engine();
        var query = Query();
        var order = (Order)Math.Max(0, _sort.SelectedIndex);
        if (order == Order.Suggested)
            order = _tab == Tab.Deals ? Order.Gain : query.Bonus != null ? Order.BonusValue : query.Text.Trim().Length > 0 ? Order.Cheapest : Order.NewShop;
        bool deals = _tab == Tab.Deals;
        int turn = ++_turn;
        var me = engine?.World?.Player;
        double? mx = me?.X, my = me?.Y;
        _searchedAt = DateTime.Now;
        if (_data == null)
            (_list.EmptyTitle, _list.EmptyText) = ("Pazar listesi okunuyor…", "");
        Task.Run(() =>
        {
            var data = Read(engine, again: true);
            if (data == null)
                return (Data: (MarketData?)null, Rows: new List<SaleRow>());
            var junk = Junk();
            var usual = new Dictionary<string, double>();
            var found = data.Book.Find(query, BonusBook.Shared, int.MaxValue, allowEmpty: true);
            IEnumerable<SaleRow> rows = found.Where(l => !deals || IsDeal(l, data.Stats, data.History, junk, data.DealPercent, usual)).Select(l => RowOf(l, data, mx, my));
            // The same item at the same price many times in one shop: one row of the deals.
            if (deals)
                rows = rows.DistinctBy(r => Key(r.Sale));
            rows = order switch
            {
                Order.Dearest => rows.OrderByDescending(r => r.Sale.UnitPrice),
                Order.Gain => rows.OrderByDescending(Gain).ThenBy(r => r.Sale.UnitPrice),
                Order.Profit => rows.OrderBy(r => r.Off is double off && !r.Guess ? off : r.Off is double g && g < 0 ? g / 100 : double.MaxValue).ThenBy(r => r.Sale.UnitPrice),
                Order.BonusValue when query.Bonus != null => rows.OrderByDescending(r => r.Sale.BonusValue).ThenBy(r => r.Sale.UnitPrice),
                Order.BonusValue or Order.Score => rows.OrderByDescending(r => r.Sale.Score).ThenBy(r => r.Sale.UnitPrice),
                Order.NewShop => rows.OrderByDescending(r => r.Sale.First).ThenBy(r => r.Sale.Owner).ThenByDescending(r => r.Sale.UnitPrice),
                Order.Name => rows.OrderBy(r => r.Sale.Name, StringComparer.CurrentCulture).ThenBy(r => r.Sale.UnitPrice),
                Order.Seller => rows.OrderBy(r => r.Sale.Owner, StringComparer.CurrentCulture).ThenBy(r => r.Sale.UnitPrice),
                Order.Nearest => rows.OrderBy(r => r.Away ?? double.MaxValue).ThenBy(r => r.Sale.UnitPrice),
                Order.Count => rows.OrderByDescending(r => r.Sale.Count).ThenBy(r => r.Sale.UnitPrice),
                Order.Read => rows.OrderByDescending(r => r.Sale.Seen).ThenBy(r => r.Sale.UnitPrice),
                _ => rows.OrderBy(r => r.Sale.UnitPrice),
            };
            return (Data: data, Rows: rows.ToList());
        }).ContinueWith(task =>
        {
            if (IsDisposed || turn != _turn)
                return;
            if (task.IsFaulted)
            {
                (_list.EmptyTitle, _list.EmptyText) = ("Liste okunamadı", "Birazdan \"Yenile\"ye bas.");
                _log("Pazar listesi okunamadı: " + task.Exception?.InnerException?.Message);
                return;
            }
            Take(task.Result.Data, task.Result.Rows, order, keepPlace);
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void Take(MarketData? data, List<SaleRow> rows, Order order, bool keepPlace)
    {
        _data = data;
        _shownUpdate = data?.Updated ?? default;
        int found = rows.Count;
        _rows = found > Max ? rows[..Max] : rows;
        _list.Sort = order switch
        {
            Order.Name => (0, false), Order.Count => (1, true), Order.Cheapest => (2, false), Order.Dearest => (2, true),
            Order.Profit => (3, false), Order.Seller => (4, false), Order.Read => (5, true), _ => (-1, false),
        };
        bool filtered = !Query().Empty;
        (_list.EmptyIcon, _list.EmptyTitle, _list.EmptyText) = data == null
            ? ("cart", "Henüz pazar listesi yok", NoGame ? "Bir bot pazarı tarayınca liste kendiliğinden buraya gelir." : "Karakteri pazar haritasına götürüp yukarıdaki \"Sürekli takip\"e bas; okunan her dükkân burada görünür.")
            : filtered ? ("search", "Bu aramaya uyan ilan yok", "Süzgeçleri gevşet ya da \"Temizle\"ye bas.")
            : _tab == Tab.Deals ? ("tag", "Şu an kelepir yok", $"Piyasasından en az %{data.DealPercent} ucuz ilan bulunmadı. Oranı Arananlar sayfasında değiştirebilirsin.")
            : ("cart", "Liste boş", "Takip sürdükçe dükkânlar buraya eklenir.");
        _count.Text = data == null ? "" : found > Max ? $"{found:N0} ilandan ilk {Max:N0}" : $"{found:N0} ilan";
        _refresh.Kind = ButtonKind.Ghost;
        _refresh.Text = "Yenile";
        string? key = _picked is { } p ? Key(p) : null;
        int at = key == null ? -1 : _rows.FindIndex(r => Key(r.Sale) == key);
        _list.SetCount(_rows.Count, at, toTop: !keepPlace);
        if (at >= 0)
        {
            Pick(_rows[at]);
            if (!keepPlace)
                _list.Choose(at);
        }
        else if (!keepPlace && _rows.Count > 0 && (filtered || _tab == Tab.Deals))
            _list.Choose(0);
        else if (!keepPlace)
            Pick(null);
        ShowNumbers();
        UpdateStatus();
    }

    /// <summary>What buying the whole sale saves against the market price (0: not cheaper, or only a guess).</summary>
    internal static double Gain(SaleRow r) => r.Off < 0 && !r.Guess ? (r.Market - r.Sale.UnitPrice) * r.Sale.Count : 0;

    /// <summary>A piece's price; a stack for a yang or two: less than one each.</summary>
    internal static string Each(double price) => price is > 0 and < 1 ? "1'den az" : BotEngine.MarketYang(price);

    private static string Key(MarketListing l) => $"{l.ShopId}|{l.Name}|{l.Price}|{l.Bonuses}";

    /// <summary>The deals that save the most now, one an item (the main window's market page while nothing new was found).</summary>
    internal static List<SaleRow> BestDeals(MarketBook book, IReadOnlyDictionary<string, ItemStats> stats, MarketHistory? history, BotProfile profile, int count)
    {
        var junk = profile.LootThrow.ToArray().Select(Memory.ItemBook.NameOf).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var usual = new Dictionary<string, double>();
        int percent = Math.Clamp(profile.MarketDealPercent, 10, 90);
        return [.. book.Find(new MarketQuery(""), BonusBook.Shared, int.MaxValue, allowEmpty: true)
            .Where(l => IsDeal(l, stats, history, junk, percent, usual))
            .Select(l => Versus(l, stats) is var (off, guess, market) ? new SaleRow(l, off, guess, market, null) : new SaleRow(l, null, false, 0, null))
            .OrderByDescending(Gain).DistinctBy(r => r.Sale.Name, StringComparer.CurrentCultureIgnoreCase).Take(count)];
    }

    /// <summary>Every sale of an item (from the main window).</summary>
    internal void ShowItem(string name) => ShowSalesOf(name);

    /// <summary>The price against its group's market price (-0.3 = 30 % under; a bonused item against those with the same
    /// bonuses; too few of them: the nearest poorer ones, only when it is cheaper than even those); an item with many bonuses against what
    /// they are worth, about (<see cref="MarketEstimate"/>: Guess); null: can't say.</summary>
    internal static (double Off, bool Guess, double Market)? Versus(MarketListing l, IReadOnlyDictionary<string, ItemStats>? stats) =>
        stats != null && stats.TryGetValue(MarketPrice.Key(l.Name, l.Bonuses), out var s)
            ? !s.Sure && s.Estimate > 0 ? (l.UnitPrice / s.Estimate - 1, true, s.Estimate)
            : s.Comparable is { Average: > 0 } c && (s.Sure || l.UnitPrice < c.Average) ? (l.UnitPrice / c.Average - 1, false, c.Average)
            : null
            : null;

    private static SaleRow RowOf(MarketListing l, MarketData data, double? x, double? y)
    {
        var versus = Versus(l, data.Stats);
        double? away = x is double px && y is double py && (l.X != 0 || l.Y != 0) ? Math.Sqrt((l.X - px) * (l.X - px) + (l.Y - py) * (l.Y - py)) / 100 : null;
        return new SaleRow(l, versus?.Off, versus?.Guess ?? false, versus?.Market ?? 0, away);
    }

    private SaleRow? RowOf(MarketListing l)
    {
        var me = _engine()?.World?.Player;
        return _data == null ? null : RowOf(l, _data, me?.X, me?.Y);
    }

    /// <summary>How a price stands in two words and its colour.</summary>
    internal static (string Text, Color Color) Verdict(double off, bool guess)
    {
        string about = guess ? "≈ " : "";
        if (Math.Abs(off) < 0.05)
            return (about + "piyasada", Theme.Muted);
        if (off < 0)
            return ($"{about}%{-off * 100:0} ucuz", Theme.Green);
        return (off >= 9 ? about + "çok pahalı" : off >= 1 ? $"{about}{off + 1:0.#} kat" : $"{about}%{off * 100:0} pahalı", off >= 0.2 ? Theme.Red : Theme.Yellow);
    }

    internal static string Ago(DateTime at)
    {
        if (at == default)
            return "—";
        int minutes = (int)(DateTime.Now - at).TotalMinutes;
        return minutes < 1 ? "şimdi" : minutes < 60 ? $"{minutes} dk önce" : minutes < 1440 ? $"{minutes / 60} sa önce" : $"{minutes / 1440} gün önce";
    }

    /// <summary>"2026-12-05" → "5 Ara".</summary>
    internal static string DayName(string day) => DateTime.TryParse(day, out var d) ? d.ToString("d MMM", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) : day;

    private void DrawSale(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _rows.Count)
            return;
        var (l, off, guess, market, away) = _rows[row];
        switch (column)
        {
            case 0:
                int icon = r.Height - P(12);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + P(6) + 0.5f, icon, icon), l.Name, l.Vnum, l.Bonuses.Length > 0);
                r = new Rectangle(r.X + icon + P(10), r.Y, r.Width - icon - P(10), r.Height);
                string bonuses = l.BonusValue is int value && _bonus.SelectedItem is string b && _bonus.SelectedIndex > 0
                    ? $"{b} {(value < 0 ? "" : "+")}{value} · {l.Bonuses}" : l.Bonuses;
                Cells.Two(g, r, l.Name, _name, Theme.Text, bonuses, _small, Color.FromArgb(184, 166, 240));
                break;
            case 1:
                Cells.Line(g, l.Count.ToString("N0"), _body, r, l.Count > 1 ? Theme.Text : Theme.Faint, right: true);
                break;
            case 2:
                Cells.Two(g, r, Each(l.UnitPrice), _name, Theme.GoldLight, l.Count > 1 ? "hepsi " + MarketBoard.Short(l.Price) : "", _small, Theme.Faint, right: true);
                break;
            case 3:
                if (off is double o)
                {
                    var (text, color) = Verdict(o, guess);
                    int h = _pill.Height * 14 / 10, top = r.Y + (r.Height - h - _small.Height) / 2;
                    Cells.Pill(g, text, _pill, new Rectangle(r.X, top, r.Width, h), color);
                    Cells.Line(g, _tab == Tab.Deals && Gain(_rows[row]) is > 0 and var gain ? "kâr " + MarketBoard.Short(gain) : "piyasa " + MarketBoard.Short(market), _small, new Rectangle(r.X + P(5), top + h, r.Width - P(5), _small.Height), Theme.Faint);
                }
                else
                    Cells.Line(g, "satan az", _small, new Rectangle(r.X + P(5), r.Y, r.Width - P(5), r.Height), Theme.Faint);
                break;
            case 4:
                string under = string.Join(" · ", new[] { l.Level > 0 ? $"Sv {l.Level}" : "", away is double m ? $"{m:0} m" : "" }.Where(t => t.Length > 0));
                Cells.Two(g, r, l.Owner, _body, Theme.Text, under, _small, Theme.Faint);
                break;
            case 5:
                Cells.Line(g, Ago(l.Seen).Replace(" önce", ""), _small, r, DateTime.Now - l.Seen > TimeSpan.FromHours(3) ? Theme.Faint : Theme.Muted, right: true);
                break;
            case 6:
                DrawWeek(g, r, MarketPrice.Key(l.Name, l.Bonuses), _data?.History);
                break;
        }
    }

    // ── The sale picked ──

    private void Pick(SaleRow? row, bool sellerToo = true)
    {
        _picked = row?.Sale;
        if (row == null || _data is not { } data)
        {
            _picked = null;
            _sellerRows = [];
            _detail.Show(null);
            ArrangeDetail();
            return;
        }
        var l = row.Sale;
        string key = MarketPrice.Key(l.Name, l.Bonuses);
        var days = (data.History?.Of(key) ?? []).Where(d => d.Way == MarketHistory.MarketWay).TakeLast(30).ToList();
        _detail.Show(new MarketPick(l, data.Stats.GetValueOrDefault(key), row.Off, row.Guess, Gain(row), days, row.Away is double m ? $"{m:0} m" : ""));
        if (sellerToo)
        {
            _sellerRows = data.Book.ShopListings(l.ShopId);
            _sellerItems.SetCount(_sellerRows.Count, _sellerRows.FindIndex(o => Key(o) == Key(l)), toTop: true);
            _sellerTitle.Text = $"BU DÜKKÂNDAKİ ÜRÜNLER ({_sellerRows.Count})";
        }
        ArrangeDetail();
    }

    private void GoToShop()
    {
        if (_picked != null)
            GoTo(_picked);
    }

    private void GoTo(MarketListing sale)
    {
        if (_engine() is not { } engine)
        {
            Tell("Dükkâna gitmek için önce oyun bağlı olmalı.");
            return;
        }
        if (engine.StartGoToShop(sale.ShopId, sale.Name, out string error))
            Tell($"{sale.Owner} dükkânına gidiliyor.");
        else
            Tell(error, log: true);
    }

    private void WantPicked()
    {
        if (_picked == null)
            return;
        long max = (long)Math.Ceiling(_picked.UnitPrice);
        // A bonused item: one with the same bonuses, as high or higher (any other with the name is another item).
        var want = new MarketWant
        {
            Name = _picked.Name, MaxPrice = max,
            Bonuses = [.. MarketPrice.Bonuses(_picked.Bonuses).Select(b => new MarketBonus { Name = b.Kind, Min = b.Value })],
        };
        _profile.MarketWanted.RemoveAll(want.SameAs);
        _profile.MarketWanted.Add(want);
        _save();
        ShowWanted();
        Tell($"Arananlara eklendi: {want.Label()} · tanesi {BotEngine.MarketYang(max)} yang ya da daha ucuza çıkınca haber verilecek.");
    }

    // ── Prices ──

    private int _priceTurn;

    private void FillPrices()
    {
        if (!_started || _filling)
            return;
        string text = _priceFind.Text.Trim();
        int order = _priceSort.SelectedIndex, turn = ++_priceTurn;
        bool bonused = _priceBonused.Checked;
        var engine = _engine();
        if (_data == null)
            (_prices.EmptyTitle, _prices.EmptyText) = ("Fiyatlar okunuyor…", "");
        Task.Run(() =>
        {
            var data = Read(engine, again: false);
            if (data == null)
                return (Data: (MarketData?)null, Rows: new List<PriceLine>());
            var junk = Junk();
            string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var lines = data.Stats.Values
                .Where(s => bonused || !s.Name.Contains(MarketPrice.BonusMark, StringComparison.Ordinal))
                .Where(s => words.All(w => s.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                .Select(s =>
                {
                    string name = MarketPrice.NameOf(s.Name);
                    string bonuses = s.Name.Length > name.Length ? s.Name[(name.Length + MarketPrice.BonusMark.Length)..] : "";
                    double? trend = s.Agreed && !junk.Contains(name) ? data.History?.Trend(s.Name) : null;
                    return new PriceLine(s, name, bonuses, trend, data.Vnums.GetValueOrDefault(name), []);
                });
            int Sellers(PriceLine p) => p.Stats.Sellers > 0 ? p.Stats.Sellers : p.Stats.Shops;
            lines = order switch
            {
                1 => lines.OrderByDescending(p => p.Stats.Average),
                2 => lines.OrderBy(p => p.Stats.Average),
                3 => lines.OrderBy(p => p.Trend ?? double.MaxValue).ThenByDescending(Sellers),
                4 => lines.OrderByDescending(p => p.Trend ?? double.MinValue).ThenByDescending(Sellers),
                5 => lines.OrderBy(p => p.Name, StringComparer.CurrentCulture),
                _ => lines.OrderByDescending(Sellers).ThenBy(p => p.Name, StringComparer.CurrentCulture),
            };
            return (Data: data, Rows: lines.ToList());
        }).ContinueWith(task =>
        {
            if (IsDisposed || turn != _priceTurn || task.IsFaulted)
                return;
            _data ??= task.Result.Data;
            _priceRows = task.Result.Rows;
            _curves.Clear();
            (_prices.EmptyTitle, _prices.EmptyText) = task.Result.Data == null ? ("Henüz fiyat yok", "Pazar taranınca her eşyanın piyasa fiyatı burada görünür.") : ("Bu ada uyan eşya yok", "Başka bir ad dene.");
            _prices.Sort = order switch { 1 => (1, true), 2 => (1, false), 3 => (6, false), 4 => (6, true), 5 => (0, false), _ => (4, true) };
            _prices.SetCount(_priceRows.Count, toTop: true);
            _priceCount.Text = $"{_priceRows.Count:N0} eşya · çift tıkla: bütün satışları · sağ tıkla: eşya kartı";
            ShowNumbers();
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private readonly Dictionary<int, double[]> _curves = [];

    /// <summary>The prices of the last days as a small line in a list's column.</summary>
    private void DrawWeek(Graphics g, Rectangle r, string key, MarketHistory? history)
    {
        float h = r.Height * 0.36f;
        Cells.Curve(g, new RectangleF(r.X + P(4), r.Y + (r.Height - h) / 2, r.Width - P(8), h), history?.Curve(key, 8), P(2) * 0.8f);
    }

    private void DrawPrice(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _priceRows.Count)
            return;
        var p = _priceRows[row];
        var s = p.Stats;
        switch (column)
        {
            case 0:
                int icon = r.Height - P(12);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + P(6) + 0.5f, icon, icon), p.Name, p.Vnum, p.Bonuses.Length > 0);
                Cells.Two(g, new Rectangle(r.X + icon + P(10), r.Y, r.Width - icon - P(10), r.Height), p.Name, _name, Theme.Text, p.Bonuses, _small, Color.FromArgb(184, 166, 240));
                break;
            case 1:
                Cells.Two(g, r, BotEngine.MarketYang(s.Average), _name, s.Sure ? Theme.GoldLight : Theme.Muted, s.Sure ? "" : "satan az", _small, Theme.Faint, right: true);
                break;
            case 2:
                Cells.Line(g, s.High > 0 ? $"{MarketBoard.Short(s.Low)} – {MarketBoard.Short(s.High)}" : "—", _body, r, Theme.Muted, right: true);
                break;
            case 3:
                Cells.Two(g, r, BotEngine.MarketYang(s.Min), _body, Theme.Green, s.MinSeller, _small, Theme.Faint, right: true);
                break;
            case 4:
                Cells.Two(g, r, (s.Sellers > 0 ? s.Sellers : s.Shops).ToString("N0"), _body, Theme.Text, $"{s.Pieces:N0} adet", _small, Theme.Faint, right: true);
                break;
            case 5:
                if (!_curves.TryGetValue(row, out var curve))
                    _curves[row] = curve = [.. (_data?.History?.Of(s.Name) ?? []).Where(d => d.Way == MarketHistory.MarketWay).TakeLast(30).Select(d => d.Average)];
                if (curve.Length < 2)
                    break;
                double low = curve.Min(), high = curve.Max();
                if (high - low < high * 0.02)
                    (low, high) = (low * 0.9, high * 1.1 + 1);
                float w = Math.Min(r.Width, P(150)), h = r.Height * 0.44f, y = r.Y + (r.Height - h) / 2;
                var points = curve.Select((v, i) => new PointF(r.X + i * w / (curve.Length - 1), (float)(y + h - (v - low) / (high - low) * h))).ToArray();
                var tone = p.Trend is double way ? way < -0.02 ? Theme.Green : way > 0.02 ? Theme.Red : Theme.Muted : Theme.Muted;
                using (var pen = new Pen(Color.FromArgb(210, tone), P(2) * 0.8f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(pen, points);
                using (var dot = new SolidBrush(tone))
                    g.FillEllipse(dot, points[^1].X - P(2), points[^1].Y - P(2), P(5), P(5));
                break;
            case 6:
                if (p.Trend is not double t)
                    Cells.Line(g, "—", _body, r, Theme.Faint, right: true);
                else if (Math.Abs(t) < 0.02)
                    Cells.Line(g, "aynı", _small, r, Theme.Muted, right: true);
                else
                    Cells.Pill(g, $"{(t < 0 ? "▼" : "▲")} %{Math.Abs(t) * 100:0}", _pill, r, t < 0 ? Theme.Green : Theme.Red, right: true);
                break;
        }
    }

    // ── Every second: the watch's state; the list again when it changed (the selection stays) ──

    private string _status = "";
    private Color _statusColor = Theme.Faint;

    private void Tick()
    {
        UpdateStatus();
        var engine = _engine();
        if ((_data?.Engine.Length > 0) != (engine != null) && _data != null)
        {
            // The game came or went: its market instead of the one kept, or the other way round.
            Search(keepPlace: true);
            return;
        }
        // Hidden behind another page of the center: nothing to show it to.
        if (engine == null && !Visible)
            return;
        bool waits = false;
        if (engine == null && DateTime.Now - _savedAt >= TimeSpan.FromSeconds(10))
            (waits, _savedAt) = (_saved.Waiting(), DateTime.Now);
        var updated = engine != null ? engine.CurrentMarket()?.Updated ?? default : _saved.Book?.Updated ?? _shownUpdate;
        if (updated == _shownUpdate && !waits || _tab is not (Tab.Sales or Tab.Deals))
            return;
        // New readings: the button says so; the list itself changes only when asked, or once a minute when ticked.
        _refresh.Text = "Yeni bilgi var";
        _refresh.Kind = ButtonKind.Amber;
        if ((_autoRefresh.Checked || NoGame || _rows.Count == 0) && DateTime.Now - _searchedAt >= TimeSpan.FromMinutes(_rows.Count == 0 ? 0.25 : 1) &&
            !_find.Focused && !_seller.Focused && MouseButtons == MouseButtons.None && !_list.ClientRectangle.Contains(_list.PointToClient(MousePosition)))
            Search(keepPlace: true);
    }

    private void ShowNumbers()
    {
        var book = _data?.Book;
        var (onMap, never) = book?.Coverage() ?? (0, 0);
        var oldest = book?.OldestRead();
        int hits = _data?.Wanted.Count(w => w.Hits > 0) ?? 0, wanted = _profile.MarketWanted.Count;
        _strip.Show(
            new("store", "DÜKKÂN", book == null ? "—" : book.Shops.ToString("N0"), never > 0 ? $"{never:N0} okunmadı" : onMap > 0 ? "hepsi okundu" : "", Theme.Blue),
            new("bag", "ÜRÜN", book == null ? "—" : book.Items.ToString("N0"), _data == null ? "" : $"{_data.Vnums.Count:N0} çeşit", Theme.Text),
            new("tag", "KELEPİR", _data == null ? "—" : _data.Deals.ToString("N0"), $"en az %{Math.Clamp(_profile.MarketDealPercent, 10, 90)} ucuz", Theme.Green),
            new("target", "ARANAN", wanted == 0 ? "—" : $"{hits} / {wanted}", wanted == 0 ? "henüz yok" : "fiyatı uygun", Theme.Gold),
            new("clock", "EN ESKİ", oldest is DateTime o ? Ago(o).Replace(" önce", "") : "—", oldest != null ? "önce okundu" : "",
                oldest is DateTime old && DateTime.Now - old > TimeSpan.FromHours(6) ? Theme.Yellow : Theme.Violet));
        _tabs[1].Badge = "";
        _wantedList.Invalidate();
    }

    private void UpdateStatus()
    {
        var engine = _engine();
        bool scanning = engine?.ScanningMarket == true;
        bool watching = scanning && engine!.MarketWatching;
        _watch.Text = watching ? "Takibi durdur" : "Sürekli takip";
        _watch.Icon = watching ? "stop" : "refresh";
        _watch.Kind = watching ? ButtonKind.Danger : ButtonKind.Gold;
        _watch.Enabled = engine != null && (!scanning || watching);
        _once.Text = scanning && !watching ? "Durdur" : "Bir kez tara";
        _once.Icon = scanning && !watching ? "stop" : "cart";
        _once.Enabled = engine != null && !watching;
        string status = NoGame ? _data == null ? "Kayıtlı pazar listesi yok; bir bot pazarı tarayınca kendiliğinden gelir." : $"Botların okuduğu liste · son bilgi {(_data.Updated.Date == DateTime.Today ? $"{_data.Updated:HH:mm}" : $"{_data.Updated:dd.MM HH:mm}")}"
            : engine == null ? _data == null ? "Oyun bağlı değil." : "Oyun bağlı değil · son okunan liste gösteriliyor"
            : scanning ? engine.MarketStatus
            : _data == null ? "Karakteri pazar haritasına götürüp \"Sürekli takip\"e bas."
            : "Takip kapalı · son okunan liste gösteriliyor";
        var color = watching ? Theme.Green : scanning ? Theme.Yellow : Theme.Faint;
        if (status == _status && color == _statusColor && DateTime.Now > _toastUntil.AddSeconds(2))
            return;
        (_status, _statusColor) = (status, color);
        _foot.Invalidate();
    }
}

/// <summary>The market list's numbers in one strip of tiles (each opens its view).</summary>
internal sealed class MarketStrip : Drawn
{
    public sealed record Tile(string Icon, string Caption, string Value, string Note, Color Color);

    private Tile[] _tiles = [];
    private int _over = -1;
    public event Action<int>? Clicked;

    /// <summary>The tile chosen, framed (-1: none).</summary>
    public int Chosen { get => _chosen; set { if (_chosen == value) return; _chosen = value; Invalidate(); } }
    private int _chosen = -1;

    /// <summary>The height its parts are drawn for; from 70 on the note stands under the number.</summary>
    public float Units { get; init; } = 62;

    public MarketStrip()
    {
        Cursor = Cursors.Hand;
        Show([new("store", "DÜKKÂN", "—", "", Theme.Blue), new("bag", "ÜRÜN", "—", "", Theme.Text), new("tag", "KELEPİR", "—", "", Theme.Green),
              new("target", "ARANAN", "—", "", Theme.Gold), new("clock", "EN ESKİ", "—", "", Theme.Violet)]);
    }

    public void Show(params Tile[] tiles)
    {
        if (_tiles.SequenceEqual(tiles))
            return;
        _tiles = tiles;
        Invalidate();
    }

    private RectangleF Of(int i)
    {
        float gap = 10 * Height / Units, w = (Width - gap * (_tiles.Length - 1)) / _tiles.Length;
        return new RectangleF(i * (w + gap) + 0.5f, 0.5f, w - 1, Height - 1);
    }

    private int At(Point p) => Enumerable.Range(0, _tiles.Length).Where(i => Of(i).Contains(p)).DefaultIfEmpty(-1).First();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (At(e.Location) is var i && i != _over)
        {
            _over = i;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = -1; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (At(e.Location) is >= 0 and var i)
            Clicked?.Invoke(i);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // By its own height: the main window's zoom changes only that.
        float k = Math.Max(0.3f, Height / Units);
        bool tall = Units >= 70;
        using var caption = new Font("Segoe UI", 10 * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var value = new Font("Segoe UI", 18 * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var note = new Font("Segoe UI", 11 * k, GraphicsUnit.Pixel);
        for (int i = 0; i < _tiles.Length; i++)
        {
            var t = _tiles[i];
            var r = Of(i);
            using (var path = Theme.RoundRect(r, 10 * k))
                Fx.Surface(g, path, r, _over == i ? Theme.Secondary : Theme.Surface, _over == i || _chosen == i ? Theme.Gold : null);
            float s = (tall ? 32 : 36) * k;
            var box = new RectangleF(r.X + 12 * k, r.Y + (r.Height - s) / 2, s, s);
            using (var path = Theme.RoundRect(box, 9 * k))
            using (var fill = new SolidBrush(Color.FromArgb(28, t.Color)))
                g.FillPath(fill, path);
            Icons.Draw(g, t.Icon, RectangleF.Inflate(box, -9 * k, -9 * k), t.Color, 2f);
            int x = (int)(box.Right + 11 * k), w = (int)(r.Right - x - 10 * k);
            Cells.Line(g, t.Caption, caption, new Rectangle(x, (int)(r.Y + 10 * k), w, caption.Height), Theme.Muted);
            int y = (int)(r.Y + 10 * k) + caption.Height, vw = TextRenderer.MeasureText(g, t.Value, value, Size.Empty, TextFormatFlags.NoPadding).Width;
            Cells.Line(g, t.Value, value, new Rectangle(x, y, w, value.Height), Theme.Text);
            if (tall)
            {
                Cells.Line(g, t.Note, note, new Rectangle(x, y + value.Height - 1, w, note.Height + 1), Theme.Muted);
                continue;
            }
            // The note beside the number when it fits whole; never cut.
            if (t.Note.Length > 0 && TextRenderer.MeasureText(g, t.Note, note, Size.Empty, TextFormatFlags.NoPadding).Width + vw + 9 * k <= w)
                Cells.Line(g, t.Note, note, new Rectangle(x + vw + (int)(8 * k), y + (int)(3 * k), w - vw - (int)(8 * k), value.Height), Theme.Muted);
        }
    }
}
