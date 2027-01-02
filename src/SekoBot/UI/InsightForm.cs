using System.Globalization;
using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>
/// "Analiz": what the bots earned and what is worth doing, out of what was collected all along (the user 2026-12-24: one big
/// update of everything the bot knows and doesn't show). Three views:
/// <list type="bullet">
/// <item>Gelişim: EXP, mobs, yang, deaths and hours of every character, by hour or day, next to the time before (<see cref="Growth"/>).</item>
/// <item>Moblar: what killing each mob is worth and what it drops, at real market prices (<see cref="MobWorth"/>).</item>
/// <item>Satış hızı: what sells how fast and at what price to put it up (<see cref="SaleGuide"/>).</item>
/// </list>
/// Only shows: nothing here changes what the bot does. Read on a worker, placed by hand for every size (<see cref="Arrange"/>).
/// </summary>
internal sealed partial class InsightForm : Form
{
    internal enum Tab { Day, Growth, Wealth, Mobs, Sales, Players, Deaths, Goals, Events, Ping }
    private enum Metric { Exp, Kills, Yang, Deaths, Hours }
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private readonly string _folder;
    private readonly Panel _head;
    private readonly NavButton[] _tabs, _spans;
    private readonly NavButton _excel;
    private readonly ProTip _tips = new() { InitialDelay = 400 };
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 30_000 }, _typing = new() { Interval = 200 };
    private readonly Font _name = new("Segoe UI", 9.5f, FontStyle.Bold), _body = new("Segoe UI", 9.5f), _small = new("Segoe UI", 8.25f), _pill = new("Segoe UI", 8.25f, FontStyle.Bold);

    // ── Growth ──
    private readonly MarketStrip _strip;
    private readonly Card _chartCard, _whoCard;
    private readonly GrowthChart _chart;
    private readonly ProTable _who;
    private readonly HourGrid _hours;
    private readonly NavButton _asChart, _asWeek;
    /// <summary>The week's hours in place of the bars.</summary>
    private bool _week;
    private Growth.Span _span = Growth.Span.Today;
    private Metric _metric = Metric.Exp;
    private SortedDictionary<string, Growth> _all = new(StringComparer.CurrentCultureIgnoreCase);
    private sealed record WhoRow(string Name, Color Color, Growth.Sum Now, Growth.Sum Past, double? Potions);
    private List<WhoRow> _whoRows = [];

    // ── Mobs ──
    private readonly Card _mobFilters, _mobCard, _dropCard;
    private readonly TextBox _mobFind;
    private readonly Field _mobFindBox;
    private readonly ComboBox _mobMap, _mobSort;
    private readonly Label _mobCount;
    private readonly ProTable _mobs, _drops;
    private readonly FactHead _mobHead;
    private List<MobWorth.Mob> _mobAll = [], _mobRows = [];
    private MobWorth.Mob? _mob;

    // ── Sales ──
    private readonly Card _saleFilters, _saleCard;
    private readonly TextBox _saleFind;
    private readonly Field _saleFindBox;
    private readonly ComboBox _salePace, _saleSort;
    private readonly Label _saleCount;
    private readonly ProTable _sales;
    private List<SaleGuide.Row> _saleAll = [], _saleRows = [];
    private readonly Func<string, bool> _junk;

    private Tab _tab;
    private IReadOnlyDictionary<string, ItemStats> _stats = new Dictionary<string, ItemStats>();
    private IReadOnlyDictionary<string, MarketSales.SoldItem> _sold = new Dictionary<string, MarketSales.SoldItem>();
    private bool _reading, _marketRead, _filling;

    private static InsightForm? _open;

    /// <summary>The window on <paramref name="tab"/>: shown, or brought to the front.</summary>
    public static void Open(Tab tab, Func<string, bool>? junk = null)
    {
        if (InCenter?.Invoke() is { } page)
        {
            (_open = page).Show(tab);
            return;
        }
        if (_open is not { IsDisposed: false } there)
        {
            _open = there = new InsightForm(AllLogs.HostFolder, junk);
            there.Show();
        }
        if (there.WindowState == FormWindowState.Minimized)
            there.WindowState = FormWindowState.Normal;
        there.Show(tab);
        there.Activate();
    }

    /// <summary>The center shows it as a page while it is open ("PARDUS Merkez").</summary>
    internal static Func<InsightForm?>? InCenter;

    /// <summary>The window on "Farm yerleri".</summary>
    public static void OpenPlaces(Func<string, bool>? junk = null)
    {
        Open(Tab.Mobs, junk);
        _open?.ShowPlaces();
    }

    public InsightForm(string folder, Func<string, bool>? junk = null)
    {
        _folder = folder;
        _junk = junk ?? (_ => false);
        Text = "PARDUS — Analiz";
        AppIcon.Use(this);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        KeyPreview = true;
        DoubleBuffered = true;

        _head = new HeadBar { BackColor = Theme.Rail };
        Controls.Add(_head);
        (string Name, string Icon)[] tabs = [("Özet", "clock"), ("Gelişim", "trend"), ("Servet", "coin"), ("Moblar", "skull"), ("Satış", "tag"), ("Oyuncular", "user"), ("Ölümler", "shield"), ("Hedefler", "target"), ("Etkinlik", "spark"), ("Ping", "globe")];
        _tabs = [.. tabs.Select((t, i) => Segment(_head, t.Name, t.Icon, () => Show((Tab)i)))];
        string[] spans = ["Bugün", "Dün", "7 gün", "30 gün", "Toplam"];
        _spans = [.. spans.Select((t, i) => Segment(_head, t, "", () => { _span = (Growth.Span)i; ShowGrowth(); FillDay(); }))];

        _excel = Segment(_head, "Excel", "table", OpenRuns);
        _tips.SetToolTip(_excel, "Bu bilgisayardaki her çalışmanın satır satır listesi (oturumlar.csv)");

        // ── Growth ──
        _strip = new MarketStrip();
        _strip.Clicked += i => { _metric = (Metric)i; ShowGrowth(); };
        Controls.Add(_strip);
        _chartCard = new Card();
        Controls.Add(_chartCard);
        _chart = new GrowthChart();
        _chartCard.Controls.Add(_chart);
        _hours = new HourGrid { Visible = false };
        _chartCard.Controls.Add(_hours);
        _asChart = Segment(_chartCard, "Grafik", "", () => { _week = false; ShowGrowth(); });
        _asWeek = Segment(_chartCard, "Saat × gün", "", () => { _week = true; ShowGrowth(); });
        _tips.SetToolTip(_asWeek, "Haftanın hangi gününde, hangi saatte daha çok kazanılıyor (son 30 gün)");
        _whoCard = new Card();
        Controls.Add(_whoCard);
        _who = new ProTable { EmptyIcon = "user", EmptyTitle = "Henüz kayıt yok", EmptyText = "Botlar çalıştıkça kazançları burada toplanır." };
        GainColumns = [new("KARAKTER", 170, Flex: true, Sorts: false), new("FARM SÜRESİ", 96, Right: true, Sorts: false), new("EXP", 92, Right: true, Sorts: false), new("EXP / SAAT", 96, Right: true, Sorts: false),
            new("ÖNCEKİNE GÖRE", 112, Right: true, Drop: 1, Sorts: false), new("MOB / SAAT", 88, Right: true, Drop: 2, Sorts: false), new("YANG", 88, Right: true, Drop: 3, Sorts: false), new("YANG / SAAT", 96, Right: true, Drop: 4, Sorts: false),
            new("İKSİR / SAAT", 96, Right: true, Drop: 5, Sorts: false), new("ÖLÜM", 64, Right: true, Sorts: false)];
        _who.SetColumns(GainColumns);
        _who.Cell = DrawWho;
        _who.Mark = row => row < _whoRows.Count ? _whoRows[row].Color : null;
        _who.Tip = (row, column) => _metric == Metric.Hours ? UseTip(row, column) : column switch
        {
            4 => "Saatlik EXP, bir önceki aynı uzunluktaki süreye göre", 7 => "Bir saatlik farmda yerden ve satıştan kazanılan yang", 8 => "Bir saatlik farmda içilen can ve mana iksiri", _ => null,
        };
        _whoCard.Controls.Add(_who);

        // ── Mobs ──
        _mobFilters = new Card();
        Controls.Add(_mobFilters);
        (_mobFind, _mobFindBox) = Box(_mobFilters, "Mob ya da düşen eşya ara…");
        _mobMap = Choice(_mobFilters);
        _mobSort = Choice(_mobFilters);
        _mobSort.Items.AddRange(["En çok kazandıran", "En çok öldürülen", "En çok EXP", "Seviyeye göre", "Ada göre"]);
        _mobSort.SelectedIndex = 0;
        _mobCount = Note(_mobFilters);
        _mobCard = new Card();
        Controls.Add(_mobCard);
        _mobs = new ProTable { EmptyIcon = "skull", EmptyTitle = "Kayıt yok", EmptyText = "Bot mob kestikçe düşen eşyalar burada toplanır." };
        _mobs.SetColumns(new("MOB", 170, Flex: true, Sorts: false), new("ÖLDÜRÜLEN", 92, Right: true, Sorts: false), new("EXP", 66, Right: true, Drop: 2, Sorts: false), new("100 MOBDA KAZANÇ", 128, Right: true, Sorts: false),
            new("EN DEĞERLİ DÜŞEN", 200, Drop: 1, Sorts: false));
        _mobs.Cell = DrawMob;
        _mobs.Picked += row => Pick(row < _mobRows.Count ? _mobRows[row] : null);
        _mobCard.Controls.Add(_mobs);
        _dropCard = new Card();
        Controls.Add(_dropCard);
        _mobHead = new FactHead();
        _dropCard.Controls.Add(_mobHead);
        _drops = new ProTable { EmptyIcon = "bag", EmptyTitle = "Düşen eşya görülmedi", RowUnits = 40 };
        _drops.SetColumns(new("DÜŞEN EŞYA", 150, Flex: true, Sorts: false), new("İHTİMAL", 76, Right: true, Sorts: false), new("TANESİ", 72, Right: true, Sorts: false));
        _drops.Cell = DrawDrop;
        _drops.ItemOf = row => _mob is { } m && row < m.Drops.Count ? (m.Drops[row].Name, "") : null;
        _drops.Tip = (row, column) => _mob is not { } m || row >= m.Drops.Count ? null
            : column == 1 ? $"{m.Kills:N0} öldürmede {m.Drops[row].Count:N0} kez görüldü"
            : column == 2 ? m.Drops[row].Market ? "Pazarda son 7 günde gerçekten satıldığı orta fiyat" : "Satıcının (NPC) verdiği fiyat" : null;
        _dropCard.Controls.Add(_drops);

        BuildPlaces();
        BuildDay();

        // ── Sales ──
        _saleFilters = new Card();
        Controls.Add(_saleFilters);
        (_saleFind, _saleFindBox) = Box(_saleFilters, "Eşya ara…");
        _salePace = Choice(_saleFilters);
        _salePace.Items.AddRange(["Hepsi", "Hızlı satılan", "Normal", "Yavaş satılan"]);
        _salePace.SelectedIndex = 0;
        _saleSort = Choice(_saleFilters);
        _saleSort.Items.AddRange(["Günlük ciro", "En çok satılan", "En hızlı satılan", "En pahalı", "Ada göre"]);
        _saleSort.SelectedIndex = 0;
        _saleCount = Note(_saleFilters);
        _saleCard = new Card();
        Controls.Add(_saleCard);
        _sales = new ProTable { EmptyIcon = "tag", EmptyTitle = "Satış kaydı yok", EmptyText = "Pazar takibi dükkânları yeniden okudukça satılanlar burada toplanır." };
        _sales.SetColumns(new("EŞYA", 210, Flex: true, Sorts: false), new("SATILDIĞI FİYAT", 116, Right: true, Sorts: false), new("ŞU AN EN UCUZ", 112, Right: true, Drop: 1, Sorts: false), new("KOYULACAK FİYAT", 126, Right: true, Sorts: false),
            new("GÜNDE SATIŞ", 92, Right: true, Drop: 2, Sorts: false), new("İLAN", 60, Right: true, Drop: 3, Sorts: false), new("KAÇ GÜNLÜK İLAN", 126, Right: true, Sorts: false));
        _sales.Cell = DrawSale;
        _sales.ItemOf = row => row < _saleRows.Count ? (_saleRows[row].Name, _saleRows[row].Bonuses) : null;
        _sales.Tip = (row, column) => row >= _saleRows.Count ? null : column switch
        {
            0 when _saleRows[row].Bonuses.Length > 0 => _saleRows[row].Name + "\n" + _saleRows[row].Bonuses.Replace(", ", "\n"),
            1 => $"Son 7 günde {_saleRows[row].Sales:N0} satış, {_saleRows[row].Pieces:N0} adet · bir tanesinin orta fiyatı",
            3 => "En ucuz ilanın hemen altı; en ucuz ilan çok uçuksa gerçekten satıldığı fiyat",
            6 => "Şu an pazarda duranların hepsi bu hızla kaç günde biter. En ucuza koyarsan seninki daha önce satılır.",
            _ => null,
        };
        _saleCard.Controls.Add(_sales);

        BuildPeople();
        BuildDeaths();
        BuildSell();
        BuildPlan();
        BuildGoals();
        BuildEvents();
        BuildPing();

        void Later() { if (_filling) return; _typing.Stop(); _typing.Start(); }
        _typing.Tick += (_, _) => { _typing.Stop(); Background.Step("Analiz araması", () => { if (_tab == Tab.Mobs) FillMobs(); else if (_tab == Tab.Players) FillPlayers(); else FillSales(); }); };
        _mobFind.TextChanged += (_, _) => Later();
        _saleFind.TextChanged += (_, _) => Later();
        foreach (var box in new[] { _mobMap, _mobSort })
            box.SelectedIndexChanged += (_, _) => { if (!_filling) FillMobs(); };
        foreach (var box in new[] { _salePace, _saleSort })
            box.SelectedIndexChanged += (_, _) => FillSales();
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5)
            {
                _marketRead = false;
                Background.Forget(ReadAsync(), "Analiz");
            }
            else if (e.Control && e.KeyCode == Keys.F && _tab is Tab.Mobs or Tab.Sales or Tab.Players)
                (_tab == Tab.Mobs ? _mobFind : _tab == Tab.Players ? _playerFind : _saleFind).Focus();
        };

        _tick.Tick += async (_, _) => await Background.StepAsync("Analiz", ReadAsync);
        Load += (_, _) =>
        {
            Fx.Polish(this);
            var work = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize = new Size(Math.Min(P(900), work.Width), Math.Min(P(560), work.Height));
            var frame = Size - ClientSize;
            Size = new Size(Math.Min(P(1240) + frame.Width, work.Width), Math.Min(P(780) + frame.Height, work.Height));
            Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
            Arrange();
        };
        Shown += async (_, _) => { _tick.Start(); await Background.StepAsync("Analiz", ReadAsync); };
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => BeginInvoke(Arrange);
        FormClosed += (_, _) => { _tick.Dispose(); _typing.Dispose(); _tips.Dispose(); };
        Show(Tab.Growth);
    }

    // ── Building blocks ──

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private static NavButton Segment(Control parent, string text, string icon, Action click)
    {
        var button = new NavButton { Text = text, Icon = icon, Tag = icon, Segment = true, Font = new Font("Segoe UI", 9.5f) };
        button.Click += (_, _) => click();
        parent.Controls.Add(button);
        return button;
    }

    private static (TextBox, Field) Box(Control parent, string hint)
    {
        var box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10.5f), PlaceholderText = hint };
        var field = new Field(box);
        parent.Controls.Add(field);
        return (box, field);
    }

    private static ComboBox Choice(Control parent)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9.5f), MaxDropDownItems = 22 };
        parent.Controls.Add(box);
        Fx.DarkList(box);
        return box;
    }

    private static Label Note(Control parent)
    {
        var label = new Label { AutoSize = false, AutoEllipsis = true, BackColor = Color.Transparent, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false };
        parent.Controls.Add(label);
        return label;
    }

    private static void Place(Control c, int x, int y, int w, int h)
    {
        if (c is ComboBox box)
        {
            int line = Math.Max(12, h - 6);
            if (box.ItemHeight != line)
                box.ItemHeight = line;
            c.SetBounds(x, y + Math.Max(0, (h - box.Height) / 2), w, box.Height);
            return;
        }
        c.SetBounds(x, y, Math.Max(1, w), Math.Max(1, h));
    }

    // ── Places ──

    private void Arrange()
    {
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 100 || h < 100)
            return;
        SuspendLayout();
        int gap = P(10), headH = P(60);
        _head.SetBounds(0, 0, w, headH);
        // Narrow: the tabs closer together, without their signs.
        bool tight = w < P(1120);
        int[] spanWs = [.. (tight ? new[] { 62, 44, 40, 46, 56 } : [66, 54, 64, 68, 74]).Select(x => P(x))];
        (_spans[2].Text, _spans[3].Text, _spans[4].Text) = tight ? ("7 g", "30 g", "Tümü") : ("7 gün", "30 gün", "Toplam");
        int tabX = P(w < P(HeadBar.SignFrom) ? 8 : tight ? 62 : 196), spansX = w - gap - spanWs.Sum();
        int tabW = Math.Min(P(124), (spansX - P(8) - tabX) / _tabs.Length);
        int[] words = [.. _tabs.Select(t => Math.Max(P(40), TextRenderer.MeasureText(t.Text, t.Font).Width))];
        int tabAt = tabX;
        for (int i = 0; i < _tabs.Length; i++)
        {
            // Too narrow for equal ones: each as wide as its word.
            int tabWide = tabW >= P(96) ? tabW : words[i] + (spansX - P(8) - tabX - words.Sum()) / _tabs.Length;
            Place(_tabs[i], tabAt, P(12), tabWide - P(2), P(36));
            tabAt += tabWide;
            string icon = tabW >= P(112) ? (string)_tabs[i].Tag! : "";
            if (_tabs[i].Icon != icon)
                _tabs[i].Icon = icon;
        }
        for (int i = 0; i < _spans.Length; i++)
        {
            Place(_spans[i], spansX + spanWs[..i].Sum(), P(14), spanWs[i] - P(4), P(32));
            _spans[i].Visible = _tab is Tab.Growth or Tab.Day;
        }
        // The runs' file: where there is room for its button.
        int excelX = _spans[0].Left - P(16) - P(92);
        Place(_excel, excelX, P(14), P(92), P(32));
        _excel.Visible = _tab == Tab.Growth && excelX > _tabs[^1].Right + P(10) && File.Exists(SessionLog.FilePath);
        int y = headH + gap, inner = w - 2 * gap, bottom = h - gap, y0 = y;
        bool growth = _tab == Tab.Growth, mobs = _tab == Tab.Mobs, sales = _tab == Tab.Sales;
        _strip.Visible = _chartCard.Visible = _whoCard.Visible = growth;
        _mobFilters.Visible = _mobCard.Visible = _dropCard.Visible = mobs;
        _saleFilters.Visible = _saleCard.Visible = sales;
        if (growth)
        {
            _strip.SetBounds(gap, y, inner, P(62));
            y += P(62) + gap;
            // The table as tall as its rows, the chart gets the rest (at least half).
            int rows = P(30) + Math.Max(2, _whoRows.Count) * P(46) + P(14), room = bottom - y - gap;
            int table = Math.Min(rows, room / 2);
            _chartCard.SetBounds(gap, y, inner, room - table);
            Place(_chart, P(6), P(30), inner - P(12), _chartCard.Height - P(36));
            Place(_hours, P(6), P(36), inner - P(12), _chartCard.Height - P(42));
            Place(_asWeek, inner - P(114), P(5), P(104), P(26));
            Place(_asChart, inner - P(194), P(5), P(78), P(26));
            _whoCard.SetBounds(gap, bottom - table, inner, table);
            Place(_who, P(6), P(6), inner - P(12), table - P(12));
        }
        else if (mobs)
        {
            _mobFilters.SetBounds(gap, y, inner, P(54));
            Place(_mobFindBox, P(152), P(10), P(230), P(34));
            Place(_mobMap, P(392), P(10), P(140), P(34));
            Place(_mobSort, P(542), P(10), P(160), P(34));
            Place(_mobCount, P(712), P(10), inner - P(726), P(34));
            y += P(54) + gap;
            int right = Math.Clamp(inner * 36 / 100, P(330), P(520));
            _mobCard.SetBounds(gap, y, inner - right - gap, bottom - y);
            Place(_mobs, P(6), P(6), _mobCard.Width - P(12), _mobCard.Height - P(12));
            _dropCard.SetBounds(w - gap - right, y, right, bottom - y);
            Place(_mobHead, P(14), P(12), right - P(28), P(112));
            Place(_drops, P(6), P(130), right - P(12), _dropCard.Height - P(136));
            ArrangePlaces(gap, y, inner, bottom);
        }
        else if (sales)
        {
            _saleFilters.SetBounds(gap, y, inner, P(54));
            Place(_saleFindBox, P(12), P(10), P(270), P(34));
            Place(_saleView, P(292), P(10), P(180), P(34));
            _salePace.Visible = _saleSort.Visible = _sales.Visible = !SellShown && !PlanShown;
            _sell.Visible = SellShown;
            Place(_salePace, P(482), P(10), P(130), P(34));
            Place(_saleSort, P(622), P(10), P(150), P(34));
            int note = PlanShown ? P(652) : SellShown ? P(486) : P(786);
            Place(_saleCount, note, P(10), inner - note - P(14), P(34));
            _saleCount.Visible = inner - note >= P(150);
            Place(_sell, P(6), P(6), inner - P(12), bottom - y - P(54) - gap - P(12));
            y += P(54) + gap;
            _saleCard.SetBounds(gap, y, inner, bottom - y);
            Place(_sales, P(6), P(6), inner - P(12), _saleCard.Height - P(12));
            ArrangePlan(inner, _saleCard.Height);
        }
        ArrangePeople(gap, y0, inner, bottom, w);
        ArrangeDeaths(gap, y0, inner, bottom, w);
        ArrangeDay(gap, y0, inner, bottom, w);
        ArrangeGoals(gap, y0, inner, bottom);
        ArrangePing(gap, y0, inner, bottom);
        ResumeLayout(true);
    }

    internal void Show(Tab tab)
    {
        _tab = tab;
        for (int i = 0; i < _tabs.Length; i++)
            _tabs[i].Selected = i == (int)tab;
        Arrange();
        if (tab == Tab.Growth)
            ShowGrowth();
    }

    // ── Reading ──

    internal async Task ReadAsync()
    {
        if (_reading || IsDisposed)
            return;
        _reading = true;
        try
        {
            (_all, _book, var deaths, _got, _eventBook, _links, _pingNow) = await Task.Run(() => (Growth.All(_folder), PlayerBook.Read(_folder), DeathBook.All(_folder), DayItems.All(_folder), EventBook.Read(_folder), LinkBook.All(_folder), CardsNow(_folder)));
            _deathsAll = deaths;
            _advice = await Task.Run(() => Advice.Read(_folder, _marketRead ? _sellBag : null, DateTime.Now));
            if (IsDisposed)
                return;
            ShowGrowth();
            FillDay();
            FillPlaces();
            FillPlayers();
            FillDeaths(deaths);
            FillGoals();
            FillEvents();
            FillPing();
            if (_marketRead)
            {
                (_holderRows, _sellBag) = await Task.Run(() =>
                {
                    var holders = Wealth.Of(_folder, _stats, _sold, _junk, DateTime.Now);
                    return (holders, SellList.Of(holders, _pace, _stats, SoldToNpc ?? (_ => false)));
                });
                if (!IsDisposed)
                {
                    if (PlanShown)
                        FillSales();
                    FillWealth();
                    FillEvents();
                }
                return;
            }
            if (_mobAll.Count == 0)
                _mobCount.Text = _saleCount.Text = "okunuyor…";
            (_mobAll, _saleAll) = await Task.Run(ReadMarket);
            _advice = await Task.Run(() => Advice.Read(_folder, _sellBag, DateTime.Now));
            if (IsDisposed)
                return;
            _marketRead = true;
            FillMaps();
            FillMobs(first: true);
            FillSales();
            FillWealth();
            FillDay();
            FillEvents();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _mobCount.Text = _saleCount.Text = "okunamadı: " + ex.Message;
        }
        finally { _reading = false; }
    }

    /// <summary>What is in the bags of all the bots to sell, by the market list on this computer.</summary>
    internal static List<SellList.Row> SellNow(string folder, Func<string, bool> junk)
    {
        if (BotEngine.LatestMarketMap() is not string map)
            return [];
        var now = DateTime.Now;
        var stats = MarketBook.Load(BotEngine.MarketFolder, map).Stats().DistinctBy(s => s.Name, MarketBook.NameComparer).ToDictionary(s => s.Name, MarketBook.NameComparer);
        var sales = MarketSales.Load(BotEngine.MarketFolder, map);
        var sold = new Dictionary<string, MarketSales.SoldItem>(MarketBook.NameComparer);
        foreach (var s in sales.SoldSince(now))
            sold.TryAdd(s.Key, s);
        double days = (now - sales.All().Select(s => s.At).DefaultIfEmpty(now).Min()).TotalDays;
        var pace = SaleGuide.Of(sold.Values.Where(s => !junk(s.Key)), stats, days).ToDictionary(r => r.Key, MarketBook.NameComparer);
        return SellList.Of(Wealth.Of(folder, stats, sold, junk, now), pace, stats, SoldToNpc ?? (_ => false));
    }

    private (List<MobWorth.Mob>, List<SaleGuide.Row>) ReadMarket()
    {
        var now = DateTime.Now;
        var sold = new Dictionary<string, MarketSales.SoldItem>(MarketBook.NameComparer);
        IReadOnlyDictionary<string, ItemStats> stats = new Dictionary<string, ItemStats>();
        double days = 1;
        if (BotEngine.LatestMarketMap() is string map)
        {
            var book = MarketBook.Load(BotEngine.MarketFolder, map);
            stats = book.Stats().DistinctBy(s => s.Name, MarketBook.NameComparer).ToDictionary(s => s.Name, MarketBook.NameComparer);
            var sales = MarketSales.Load(BotEngine.MarketFolder, map);
            foreach (var s in sales.SoldSince(now))
                sold.TryAdd(s.Key, s);
            _planPace = SellPlan.Paces(sales.All(), book.Own, now);
            days = sales.All().Select(s => s.At).DefaultIfEmpty(now).Min() is var first ? (now - first).TotalDays : 1;
        }
        var journal = DropJournal.Load(Path.Combine(Config.ProfileStore.Directory, "dusme-kaydi.json"));
        (_stats, _sold) = (stats, sold);
        _holderRows = Wealth.Of(_folder, stats, sold, _junk, now);
        var pace = SaleGuide.Of(sold.Values.Where(s => !_junk(s.Key)), stats, days);
        var byKey = pace.ToDictionary(r => r.Key, MarketBook.NameComparer);
        var npc = SoldToNpc ?? (_ => false);
        _pace = byKey;
        _sellBag = SellList.Of(_holderRows, byKey, stats, npc);
        _sellNpc = SellList.ToNpc(journal.Maps.Values.SelectMany(m => m.Values).SelectMany(m => m.Items).GroupBy(i => i.Key).ToDictionary(i => i.Key, i => i.Sum(v => v.Value)), byKey, npc);
        return (MobWorth.Of(journal.Maps, MobBook.Load(), MobWorth.Prices(sold)), pace);
    }

    // ── Growth ──

    private void OpenRuns()
    {
        try { Native.Processes.Open(new System.Diagnostics.ProcessStartInfo(SessionLog.FilePath) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { _chartCard.CaptionRight = "Excel açılamadı"; _chartCard.Invalidate(); }
    }

    private static double Value(Metric m, Growth.Sum s) => m switch { Metric.Exp => s.Exp, Metric.Kills => s.Kills, Metric.Yang => s.Yang, Metric.Deaths => s.Deaths, _ => s.Farm / 60 };
    private static string Say(Metric m, double v) => m == Metric.Hours ? v.ToString(v < 10 ? "0.#" : "0", Tr) + " sa" : m is Metric.Deaths or Metric.Kills && v < 10_000 ? v.ToString("N0", Tr) : Short(v);

    internal static string Short(double v) => Numbers.Short(v);

    internal static string Span(double minutes) => minutes < 60 ? $"{minutes:0} dk" : $"{(int)(minutes / 60)} sa {(int)(minutes % 60)} dk";

    /// <summary>Everyone in the order the colours are given (<see cref="GrowthChart.Order"/>), worked out once for what was read.</summary>
    private List<string> Ordered()
    {
        if (!ReferenceEquals(_orderOf, _all))
            (_orderOf, _order) = (_all, GrowthChart.Order(_all));
        return _order;
    }

    private SortedDictionary<string, Growth>? _orderOf;
    private List<string> _order = [];

    /// <summary>The same in every span.</summary>
    private Color ColorOf(string name)
    {
        int i = Ordered().FindIndex(k => string.Equals(k, name, StringComparison.CurrentCultureIgnoreCase));
        return i >= 0 && i < GrowthChart.Colors.Length ? GrowthChart.Colors[i] : GrowthChart.OthersColor;
    }

    /// <summary>From here on an hour's EXP bonus stands over its bar.</summary>
    private const double BonusShown = 20;

    private void ShowGrowth()
    {
        for (int i = 0; i < _spans.Length; i++)
            _spans[i].Selected = i == (int)_span;
        var now = DateTime.Now;
        var (from, to, hourly) = Growth.Range(_span, now);
        var (pastFrom, pastTo) = Growth.RangeBefore(_span, now);
        _whoRows = [.. _all.Select(a => new WhoRow(a.Key, ColorOf(a.Key), Growth.SumOf(a.Value.Within(from, to)), Growth.SumOf(a.Value.Within(pastFrom, pastTo)), a.Value.PotionHour(from, to)))
            .Where(r => r.Now.Farm + r.Now.Other + r.Now.Exp > 0).OrderByDescending(r => Value(_metric, r.Now)).ThenByDescending(r => r.Now.Exp)];
        _who.SetColumns(_metric == Metric.Hours ? UseColumns : GainColumns);
        _who.SetCount(_whoRows.Count, _who.Selected);

        var all = Growth.SumOf(_all.Values.SelectMany(g => g.Within(from, to)));
        var past = Growth.SumOf(_all.Values.SelectMany(g => g.Within(pastFrom, pastTo)));
        string Than(Metric m)
        {
            double before = Value(m, past), nowIs = Value(m, all);
            return before <= 0 ? "" : $"{(nowIs >= before ? "▲" : "▼")} %{Math.Abs(nowIs / before - 1) * 100:0}";
        }
        _strip.Chosen = (int)_metric;
        _strip.Show(
            new("bolt", "EXP", Short(all.Exp), Than(Metric.Exp), Theme.Violet), new("skull", "MOB", all.Kills.ToString("N0", Tr), Than(Metric.Kills), Theme.Text),
            new("coin", "YANG", Short(all.Yang), Than(Metric.Yang), Theme.Gold), new("alert", "ÖLÜM", all.Deaths.ToString("N0", Tr), Than(Metric.Deaths), all.Deaths > 0 ? Theme.Red : Theme.Muted),
            new("clock", "FARM SÜRESİ", Say(Metric.Hours, all.Farm / 60), Than(Metric.Hours), Theme.Blue));

        // The whole time: by days, weeks or months, whichever still fits (as in Telegram's report).
        var (edges, by, format) = ReportPicture.Bars(_span, now, _all.Values.SelectMany(g => g.Within(from, to)).Select(h => h.At).DefaultIfEmpty(now).Min());
        int bars = edges.Length - 1;
        bool days = by == "GÜN GÜN";
        DateTime At(int i) => edges[i];
        var labels = Enumerable.Range(0, bars).Select(i => At(i).ToString(format, Tr)).ToArray();
        var titles = Enumerable.Range(0, bars).Select(i => hourly ? $"{At(i):HH:mm} – {At(i + 1):HH:mm}" : days ? At(i).ToString("d MMMM dddd", Tr) : by == "AY AY" ? At(i).ToString("MMMM yyyy", Tr) : $"{At(i).ToString("d MMM", Tr)} – {At(i + 1).AddDays(-1).ToString("d MMM", Tr)}").ToArray();
        double[] ValuesOf(Growth g) => [.. Enumerable.Range(0, bars).Select(i => Value(_metric, Growth.SumOf(g.Within(At(i), At(i + 1)))))];
        // The EXP bonus of each hour: why one hour gave more than another.
        double? BonusAt(Growth g, int i) => g.Within(At(i), At(i + 1)).FirstOrDefault(h => h.Bonus != null)?.Bonus;
        string?[]? BonusOf(Growth g) => hourly && _metric == Metric.Exp ? [.. Enumerable.Range(0, bars).Select(i => BonusAt(g, i) is double b ? $"bonus %{b:0}" : null)] : null;
        string?[]? marks = hourly && _metric == Metric.Exp
            ? [.. Enumerable.Range(0, bars).Select(i => _all.Values.Max(g => BonusAt(g, i)) is >= BonusShown and var b ? $"+%{b:0}" : null)] : null;
        var names = Ordered();
        var series = names.Take(GrowthChart.Colors.Length).Select(n => new GrowthChart.Series(n, ColorOf(n), ValuesOf(_all[n]), BonusOf(_all[n]))).ToList();
        if (names.Count > GrowthChart.Colors.Length)
        {
            var rest = names.Skip(GrowthChart.Colors.Length).Select(n => ValuesOf(_all[n])).ToList();
            series.Add(new("Diğer", GrowthChart.OthersColor, [.. Enumerable.Range(0, bars).Select(i => rest.Sum(v => v[i]))]));
        }
        string what = _metric switch { Metric.Exp => "KAZANILAN EXP", Metric.Kills => "ÖLDÜRÜLEN MOB", Metric.Yang => "KAZANILAN YANG", Metric.Deaths => "ÖLÜM", _ => "FARM SÜRESİ" };
        _chartCard.Caption = what + " · " + by;
        bool week = _week && _metric is Metric.Exp or Metric.Kills or Metric.Yang;
        (_asChart.Selected, _asWeek.Selected) = (!week, week);
        _asChart.Visible = _asWeek.Visible = _metric is Metric.Exp or Metric.Kills or Metric.Yang;
        (_chart.Visible, _hours.Visible) = (!week, week);
        if (week)
        {
            _chartCard.Caption = what + " · HAFTANIN SAATLERİ, SON 30 GÜN";
            _hours.Show(HourTable.Of(_all.Values, h => _metric switch { Metric.Exp => h.Exp, Metric.Kills => h.Kills, _ => h.Yang }, now), v => Say(_metric, v),
                _metric switch { Metric.Exp => "EXP", Metric.Kills => "mob", _ => "yang" });
        }
        _chartCard.Invalidate();
        _chart.Show(labels, titles, [.. series], v => Say(_metric, v), _span == Growth.Span.Yesterday ? -1 : hourly ? now.Hour : bars - 1,
            _metric == Metric.Deaths && all.Kills > 0 ? "Bu sürede hiç ölünmemiş." : "Bu süre için kayıt yok.", whole: _metric is Metric.Deaths or Metric.Kills, marks: marks);
        if (_tab == Tab.Growth)
            Arrange();
    }

    // ── What the time went on (the "FARM SÜRESİ" box chosen) ──

    private ProTable.Column[] GainColumns = [];
    private static readonly ProTable.Column[] UseColumns = [new("KARAKTER", 130, Flex: true, Sorts: false), new("FARM SÜRESİ", 92, Right: true, Sorts: false),
        .. TimeUse.Names.Select((n, i) => new ProTable.Column(n.ToUpper(Tr), i == (int)TimeUse.Kind.Gather ? 100 : i == (int)TimeUse.Kind.Trip ? 88 : 78, Right: true, Sorts: false))];

    private string? UseTip(int row, int column)
    {
        if (row >= _whoRows.Count || column < 2 || _whoRows[row].Now is not { Use: { } use } now || now.Share((TimeUse.Kind)(column - 2)) == null)
            return column < 2 ? null : "PARDUS güncellendikten sonraki farmlardan ölçülür";
        string what = (TimeUse.Kind)(column - 2) switch
        {
            TimeUse.Kind.Fight => "Moblara vururken", TimeUse.Kind.Gather => "Mob gruplarına yürüyüp peşe takarken", TimeUse.Kind.Walk => "Tek moba ya da alana yürürken",
            TimeUse.Kind.Loot => "Yerdeki eşyaya giderken ve alırken", TimeUse.Kind.Wait => "Etrafta mob yokken", TimeUse.Kind.Trip => "Satıcıya gidiş, satış ve dönüş",
            _ => "Can doldurma, kaçış, eşya atma, mola, ölüm",
        };
        return $"{what}: {Span(use[column - 2])}";
    }

    private void DrawUse(Graphics g, double? share, Rectangle r)
    {
        if (share is not double s)
        {
            Cells.Line(g, "—", _body, r, Theme.Faint, right: true);
            return;
        }
        int bar = P(3), wide = Math.Min(r.Width, P(54)), y = r.Bottom - P(12);
        Cells.Line(g, $"%{s * 100:0}", _body, new Rectangle(r.X, r.Y - P(3), r.Width, r.Height), s >= 0.005 ? Theme.Text : Theme.Faint, right: true);
        using (var back = new SolidBrush(Theme.Border))
            g.FillRectangle(back, r.Right - wide, y, wide, bar);
        using var fill = new SolidBrush(Theme.Blue);
        g.FillRectangle(fill, r.Right - wide, y, (int)Math.Round(wide * Math.Min(1, s)), bar);
    }

    private void DrawWho(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _whoRows.Count)
            return;
        var w = _whoRows[row];
        switch (column)
        {
            case 0:
                Cells.Two(g, r, w.Name, _name, Theme.Text, (w.Now.Level > 0 ? $"Sv {w.Now.Level}" : "") + (w.Now.Market >= 10 ? $" · pazarda {Span(w.Now.Market)}" : "") + (w.Now.Fishing >= 10 ? $" · balıkta {Span(w.Now.Fishing)}" : ""), _small, Theme.Muted);
                break;
            case 1: Cells.Line(g, Span(w.Now.Farm), _body, r, Theme.Text, right: true); break;
            case > 1 when _metric == Metric.Hours: DrawUse(g, w.Now.Share((TimeUse.Kind)(column - 2)), r); break;
            case 2: Cells.Line(g, Short(w.Now.Exp), _name, r, Theme.Text, right: true); break;
            case 3: Cells.Line(g, w.Now.ExpHour is double e ? Short(e) : "—", _body, r, Theme.Text, right: true); break;
            case 4:
                if (w.Now.ExpHour is double a && w.Past.ExpHour is double b and > 0)
                {
                    double change = a / b - 1;
                    Cells.Pill(g, $"{(change >= 0 ? "▲" : "▼")} %{Math.Abs(change) * 100:0}", _pill, r, Math.Abs(change) < 0.05 ? Theme.Muted : change > 0 ? Theme.Green : Theme.Red, right: true);
                }
                else
                    Cells.Line(g, "—", _body, r, Theme.Faint, right: true);
                break;
            case 5: Cells.Line(g, w.Now.KillHour is double k ? k.ToString("N0", Tr) : "—", _body, r, Theme.Text, right: true); break;
            case 6: Cells.Line(g, Short(w.Now.Yang), _body, r, Theme.Text, right: true); break;
            case 7: Cells.Line(g, w.Now.YangHour is double y ? Short(y) : "—", _body, r, Theme.Text, right: true); break;
            case 8: Cells.Line(g, w.Potions is double p ? p.ToString("N0", Tr) : "—", _body, r, Theme.Text, right: true); break;
            default: Cells.Line(g, w.Now.Deaths.ToString(), _name, r, w.Now.Deaths > 0 ? Theme.Red : Theme.Faint, right: true); break;
        }
    }

    // ── Mobs ──

    private void FillMaps()
    {
        _filling = true;
        string? kept = _mobMap.SelectedItem as string;
        _mobMap.Items.Clear();
        _mobMap.Items.Add("Bütün haritalar");
        foreach (string map in _mobAll.GroupBy(m => m.Map).OrderByDescending(m => m.Sum(x => x.Kills)).Select(m => MapNames.Name(m.Key)).Distinct())
            _mobMap.Items.Add(map);
        _mobMap.SelectedIndex = Math.Max(0, kept == null ? 0 : _mobMap.Items.IndexOf(kept));
        _filling = false;
    }

    private void FillMobs(bool first = false)
    {
        if (PlacesShown)
        {
            FillPlaces();
            if (!first)
                return;
        }
        string find = _mobFind.Text.Trim();
        string? map = _mobMap.SelectedIndex > 0 ? _mobMap.SelectedItem as string : null;
        bool Has(string text) => Tr.CompareInfo.IndexOf(text, find, CompareOptions.IgnoreCase) >= 0;
        var rows = _mobAll.Where(m => (map == null || MapNames.Name(m.Map) == map) && (find.Length == 0 || Has(m.Name) || m.Drops.Any(d => Has(d.Name))));
        rows = _mobSort.SelectedIndex switch
        {
            1 => rows.OrderByDescending(m => m.Kills), 2 => rows.OrderByDescending(m => m.Exp), 3 => rows.OrderByDescending(m => m.Level),
            4 => rows.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase), _ => rows,
        };
        _mobRows = [.. rows];
        if (!PlacesShown)
            _mobCount.Text = $"{_mobRows.Count:N0} mob · {_mobRows.Sum(m => (long)m.Kills):N0} öldürme";
        _mobs.SetCount(_mobRows.Count, toTop: true);
        if (_mobRows.Count > 0)
            _mobs.Choose(_mob is { } m && !first ? Math.Max(0, _mobRows.IndexOf(m)) : 0);
        else
            Pick(null);
    }

    private void Pick(MobWorth.Mob? mob)
    {
        _mob = mob;
        _mobHead.Show(mob is not { } m ? null : new(m.Name, MapNames.Name(m.Map) + (m.Level > 0 ? $" · Sv {m.Level}" : "") + $" · {m.Kills.ToString("N0", Tr)} öldürme",
        [
            ("100 MOBDA", Short(m.Worth * 100), Theme.GoldLight), ("YANG / MOB", Short(m.Yang), Theme.Text),
            m.Exp > 0 ? ("EXP", m.Exp.ToString("N0", Tr), Theme.Text) : ("ÇEŞİT", m.Drops.Count.ToString(), Theme.Text),
        ]));
        _drops.SetCount(mob?.Drops.Count ?? 0, toTop: true);
    }

    private void DrawMob(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _mobRows.Count)
            return;
        var m = _mobRows[row];
        switch (column)
        {
            case 0: Cells.Two(g, r, m.Name, _name, Theme.Text, MapNames.Name(m.Map) + (m.Level > 0 ? $" · Sv {m.Level}" : ""), _small, Theme.Muted); break;
            case 1: Cells.Line(g, m.Kills.ToString("N0", Tr), _body, r, Theme.Muted, right: true); break;
            case 2: Cells.Line(g, m.Exp > 0 ? m.Exp.ToString("N0", Tr) : "—", _body, r, Theme.Text, right: true); break;
            case 3: Cells.Line(g, m.Sure ? Short(m.Worth * 100) : "az kayıt", m.Sure ? _name : _small, r, m.Sure ? Theme.GoldLight : Theme.Faint, right: true); break;
            default:
                if (m.Drops.FirstOrDefault() is { } best)
                    Cells.Two(g, new Rectangle(r.X + P(14), r.Y, r.Width - P(14), r.Height), best.Name, _body, Theme.Text, Odds(best.Chance), _small, Theme.Muted);
                break;
        }
    }

    /// <summary>A chance as people say it: "%12", "%0,8", or "1 / 1.250".</summary>
    internal static string Odds(double chance) => chance >= 0.005 ? "%" + (chance * 100).ToString(chance < 0.1 ? "0.#" : "0", Tr) : chance > 0 ? $"1 / {(1 / chance).ToString("N0", Tr)}" : "—";

    private void DrawDrop(Graphics g, int row, int column, Rectangle r)
    {
        if (_mob is not { } m || row >= m.Drops.Count)
            return;
        var d = m.Drops[row];
        switch (column)
        {
            case 0:
                int icon = P(30);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + (r.Height - icon) / 2f, icon, icon), d.Name, d.Vnum, false);
                Cells.Line(g, d.Name, _body, new Rectangle(r.X + icon + P(9), r.Y, r.Width - icon - P(9), r.Height), Theme.Text);
                break;
            case 1: Cells.Line(g, Odds(d.Chance), _small, r, Theme.Muted, right: true); break;
            default: Cells.Line(g, d.Price > 0 ? Short(d.Price) : "—", d.Market ? _name : _body, r, d.Market ? Theme.GoldLight : Theme.Muted, right: true); break;
        }
    }

    // ── Sales ──

    private void FillSales()
    {
        string find = _saleFind.Text.Trim();
        if (PlanShown)
        {
            FillPlan(find);
            return;
        }
        if (SellShown)
        {
            FillSell(find);
            return;
        }
        var rows = _saleAll.Where(s => find.Length == 0 || Tr.CompareInfo.IndexOf(s.Key, find, CompareOptions.IgnoreCase) >= 0);
        if (_salePace.SelectedIndex > 0)
            rows = rows.Where(s => (int)s.Pace == _salePace.SelectedIndex - 1);
        rows = _saleSort.SelectedIndex switch
        {
            1 => rows.OrderByDescending(s => s.Sales), 2 => rows.OrderBy(s => s.Days).ThenByDescending(s => s.Sales), 3 => rows.OrderByDescending(s => s.Price),
            4 => rows.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase), _ => rows,
        };
        _saleRows = [.. rows];
        _saleCount.Text = $"{_saleRows.Count:N0} eşya · {MarketServers.Current} · son 7 gün";
        _sales.SetCount(_saleRows.Count, toTop: true);
    }

    private static string DaysText(double days) => days < 0.05 ? "hemen" : days < 1 ? $"~{Math.Max(1, days * 24):0} saat" : days <= 60 ? $"~{days.ToString(days < 10 ? "0.#" : "0", Tr)} gün" : "2 aydan uzun";

    private void DrawSale(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _saleRows.Count)
            return;
        var s = _saleRows[row];
        switch (column)
        {
            case 0:
                int icon = P(32);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + (r.Height - icon) / 2f, icon, icon), s.Name, 0, s.Bonuses.Length > 0);
                Cells.Two(g, new Rectangle(r.X + icon + P(9), r.Y, r.Width - icon - P(9), r.Height), s.Name, _name, Theme.Text, s.Bonuses, _small, Color.FromArgb(196, 178, 255));
                break;
            case 1: Cells.Line(g, Short(s.Price), _name, r, Theme.GoldLight, right: true); break;
            case 2: Cells.Line(g, s.Cheapest is double c ? Short(c) : "ilan yok", _body, r, s.Cheapest == null ? Theme.Faint : Theme.Muted, right: true); break;
            case 3: Cells.Line(g, Short(s.Suggest), _name, r, Theme.Text, right: true); break;
            case 4: Cells.Line(g, s.PerDay.ToString(s.PerDay < 10 ? "0.#" : "N0", Tr), _body, r, Theme.Text, right: true); break;
            case 5: Cells.Line(g, s.Listings.ToString("N0", Tr), _body, r, Theme.Muted, right: true); break;
            default:
                Cells.Pill(g, DaysText(s.Days), _pill, r, s.Pace switch { SaleGuide.Pace.Fast => Theme.Green, SaleGuide.Pace.Normal => Theme.Yellow, _ => Theme.Red }, right: true);
                break;
        }
    }

    /// <summary>For a trial's pictures.</summary>
    internal void Try(int span, int metric, int bar)
    {
        (_span, _metric) = ((Growth.Span)span, (Metric)metric);
        ShowGrowth();
        _chart.Point(bar);
    }

    // ── Parts drawn by hand ──

    private sealed class HeadBar : Panel
    {
        internal const int SignFrom = 1000;

        public HeadBar() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float k = DeviceDpi / 96f;
            // Narrowest: the sign gives its room to the tabs as well.
            if (Width >= SignFrom * k)
            {
                var tile = new RectangleF(14 * k, 11 * k, 38 * k, 38 * k);
                using (var path = Theme.RoundRect(tile, 9 * k))
                {
                    using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(tile.X, tile.Y - 1, tile.Width, tile.Height + 2), Accent.Tint(245, 205, 110), Accent.Tint(212, 152, 46), 90f))
                        g.FillPath(fill, path);
                    Fx.Shine(g, path, tile, 70);
                }
                Icons.Draw(g, "trend", RectangleF.Inflate(tile, -9 * k, -9 * k), Theme.OnGold, 2.1f);
            }
            using var title = new Font("Segoe UI", 13f, FontStyle.Bold);
            using var sub = new Font("Segoe UI", 8.25f);
            int x = (int)(62 * k);
            // Narrow: the room is the tabs'.
            if (Width >= 1120 * k)
            {
                Cells.Line(g, "Analiz", title, new Rectangle(x, (int)(9 * k), (int)(130 * k), title.Height), Theme.Text);
                Cells.Line(g, "kazanç ve değer", sub, new Rectangle(x + 1, (int)(33 * k), (int)(130 * k), sub.Height + 2), Theme.Muted);
            }
            using var line = new Pen(Theme.Border);
            g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        }
    }
}
