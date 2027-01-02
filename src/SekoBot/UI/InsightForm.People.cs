using System.Globalization;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>"Analiz": the players met (<see cref="PlayerBook"/>) and what every character is worth (<see cref="Wealth"/>).</summary>
internal sealed partial class InsightForm
{
    // ── Players ──
    private Card _playerFilters = null!, _playerCard = null!, _storyCard = null!;
    private TextBox _playerFind = null!;
    private Field _playerFindBox = null!;
    private ComboBox _playerKind = null!, _playerSort = null!;
    private Label _playerCount = null!;
    private ProTable _players = null!, _story = null!;
    private FactHead _playerHead = null!;
    private ProButton _listButton = null!;
    private PlayerBook _book = new();
    private List<(string Name, PlayerRecord Of)> _playerRows = [];
    private List<PlayerEvent> _storyRows = [];
    private string? _player;

    // ── Wealth ──
    private MarketStrip _wealthStrip = null!;
    private Card _holderCard = null!, _lotCard = null!;
    private ProTable _holders = null!, _lots = null!;
    private FactHead _holderHead = null!;
    private List<Wealth.Holder> _holderRows = [];
    private string? _holder;

    private void BuildPeople()
    {
        _playerFilters = new Card();
        Controls.Add(_playerFilters);
        (_playerFind, _playerFindBox) = Box(_playerFilters, "Oyuncu ya da mesaj ara…");
        _playerKind = Choice(_playerFilters);
        _playerKind.Items.AddRange(["Herkes", "Bizi öldürenler", "Saldıranlar", "Yazanlar", "Yanımızda duranlar", "Kara listem"]);
        _playerKind.SelectedIndex = 0;
        _playerSort = Choice(_playerFilters);
        _playerSort.Items.AddRange(["Son görülen", "En tehlikeli", "En çok yazan", "En çok karşılaşılan", "Ada göre"]);
        _playerSort.SelectedIndex = 0;
        _playerCount = Note(_playerFilters);
        _playerCard = new Card();
        Controls.Add(_playerCard);
        _players = new ProTable { EmptyIcon = "user", EmptyTitle = "Kimse yok", EmptyText = "Bizi öldüren, saldıran, yanımızda duran ya da yazan oyuncular burada toplanır." };
        _players.SetColumns(new("OYUNCU", 170, Flex: true, Sorts: false), new("ÖLDÜRDÜ", 82, Right: true, Sorts: false), new("SALDIRDI", 82, Right: true, Drop: 1, Sorts: false), new("YANIMIZDA", 88, Right: true, Drop: 3, Sorts: false),
            new("MESAJ", 66, Right: true, Drop: 2, Sorts: false), new("SON", 104, Right: true, Sorts: false));
        _players.Cell = DrawPlayer;
        _players.Mark = row => row < _playerRows.Count && BlackList.Has(_playerRows[row].Name) ? Theme.Red : null;
        _players.Tip = (row, _) => row < _playerRows.Count && BlackList.Has(_playerRows[row].Name) ? "Kara listende: farm botu onu görünce oyundan çıkar" : null;
        _players.Picked += row => PickPlayer(row < _playerRows.Count ? _playerRows[row].Name : null);
        _playerCard.Controls.Add(_players);
        _storyCard = new Card();
        Controls.Add(_storyCard);
        _playerHead = new FactHead();
        _storyCard.Controls.Add(_playerHead);
        _listButton = new ProButton { Font = new Font("Segoe UI", 9f, FontStyle.Bold), BackColor = Theme.Secondary, ForeColor = Theme.Text };
        _listButton.Click += (_, _) => ToggleListed();
        _storyCard.Controls.Add(_listButton);
        _story = new ProTable { EmptyIcon = "chat", EmptyTitle = "Olay yok", RowUnits = 40 };
        _story.SetColumns(new("NE OLDU", 180, Flex: true, Sorts: false), new("NE ZAMAN", 96, Right: true, Sorts: false));
        _story.Cell = DrawStory;
        _story.Tip = (row, _) => row < _storyRows.Count ? $"{_storyRows[row].At.ToString("d MMMM dddd HH:mm:ss", Tr)}\n{Told(_storyRows[row]).What}\n{Told(_storyRows[row]).Who}" : null;
        _storyCard.Controls.Add(_story);

        _wealthStrip = new MarketStrip();
        Controls.Add(_wealthStrip);
        _holderCard = new Card();
        Controls.Add(_holderCard);
        _holders = new ProTable { EmptyIcon = "coin", EmptyTitle = "Henüz bilgi yok", EmptyText = "Botlar yeni sürüme geçip oyuna girince yangları ve çantaları burada görünür." };
        _holders.SetColumns(new("KARAKTER", 150, Flex: true, Sorts: false), new("YANG", 88, Right: true, Sorts: false), new("24 SAATTE", 96, Right: true, Drop: 2, Sorts: false), new("ÇANTA", 88, Right: true, Sorts: false),
            new("ÜSTÜNDE", 88, Right: true, Drop: 1, Sorts: false), new("TOPLAM", 96, Right: true, Sorts: false));
        _holders.Cell = DrawHolder;
        _holders.Mark = row => row < _holderRows.Count ? ColorOf(_holderRows[row].Name) : null;
        _holders.Picked += row => PickHolder(row < _holderRows.Count ? _holderRows[row].Name : null);
        _holderCard.Controls.Add(_holders);
        _lotCard = new Card();
        Controls.Add(_lotCard);
        _holderHead = new FactHead();
        _lotCard.Controls.Add(_holderHead);
        _lots = new ProTable { EmptyIcon = "bag", EmptyTitle = "Çanta boş", RowUnits = 42 };
        _lots.SetColumns(new("EŞYA", 170, Flex: true, Sorts: false), new("TANESİ", 78, Right: true, Drop: 1, Sorts: false), new("DEĞERİ", 84, Right: true, Sorts: false));
        _lots.Cell = DrawLot;
        _lots.ItemOf = row => LotAt(row) is { } l ? (l.Name, l.Bonuses) : null;
        _lots.Tip = (row, column) => LotAt(row) is not { } l ? null : column == 0 ? (l.Bonuses.Length > 0 ? l.Name + "\n" + l.Bonuses.Replace(", ", "\n") : null) : l.From switch
        {
            Wealth.From.Sold => "Pazarda son 7 günde gerçekten satıldığı orta fiyat", Wealth.From.Asked => "Pazarda istenen fiyat (satış kaydı az)",
            Wealth.From.Estimate => "Efsunlarına göre tahmini fiyat", Wealth.From.Shop => "Satıcının (NPC) verdiği fiyat", _ => "Fiyatı bilinmiyor",
        };
        _lotCard.Controls.Add(_lots);

        _playerFind.TextChanged += (_, _) => { _typing.Stop(); _typing.Start(); };
        foreach (var box in new[] { _playerKind, _playerSort })
            box.SelectedIndexChanged += (_, _) => FillPlayers();
    }

    private void ArrangePeople(int gap, int y, int inner, int bottom, int w)
    {
        bool players = _tab == Tab.Players, wealth = _tab == Tab.Wealth;
        _playerFilters.Visible = _playerCard.Visible = _storyCard.Visible = players;
        _wealthStrip.Visible = _holderCard.Visible = _lotCard.Visible = wealth;
        int right = Math.Clamp(inner * 38 / 100, P(340), P(560));
        if (players)
        {
            _playerFilters.SetBounds(gap, y, inner, P(54));
            Place(_playerFindBox, P(12), P(10), P(270), P(34));
            Place(_playerKind, P(292), P(10), P(170), P(34));
            Place(_playerSort, P(472), P(10), P(180), P(34));
            Place(_playerCount, P(666), P(10), inner - P(680), P(34));
            y += P(54) + gap;
            _playerCard.SetBounds(gap, y, inner - right - gap, bottom - y);
            Place(_players, P(6), P(6), _playerCard.Width - P(12), _playerCard.Height - P(12));
            _storyCard.SetBounds(w - gap - right, y, right, bottom - y);
            Place(_playerHead, P(14), P(12), right - P(28), P(112));
            Place(_listButton, P(14), P(132), right - P(28), P(32));
            _listButton.Visible = _player != null;
            Place(_story, P(6), P(172), right - P(12), _storyCard.Height - P(178));
        }
        else if (wealth)
        {
            _wealthStrip.SetBounds(gap, y, inner, P(62));
            y += P(62) + gap;
            _holderCard.SetBounds(gap, y, inner - right - gap, bottom - y);
            Place(_holders, P(6), P(6), _holderCard.Width - P(12), _holderCard.Height - P(12));
            _lotCard.SetBounds(w - gap - right, y, right, bottom - y);
            Place(_holderHead, P(14), P(12), right - P(28), P(112));
            Place(_lots, P(6), P(130), right - P(12), _lotCard.Height - P(136));
        }
    }

    // ── Players ──

    private void FillPlayers()
    {
        string find = _playerFind.Text.Trim();
        bool Has(string text) => Tr.CompareInfo.IndexOf(text, find, CompareOptions.IgnoreCase) >= 0;
        var rows = _book.Players.Select(p => (Name: p.Key, Of: p.Value));
        rows = _playerKind.SelectedIndex switch
        {
            1 => rows.Where(p => p.Of.Of(PlayerDid.Kill) > 0), 2 => rows.Where(p => p.Of.Danger > 0), 3 => rows.Where(p => p.Of.Of(PlayerDid.Whisper) > 0),
            4 => rows.Where(p => p.Of.Of(PlayerDid.Near) > 0), 5 => rows.Where(p => BlackList.Has(p.Name)), _ => rows,
        };
        if (find.Length > 0)
            rows = rows.Where(p => Has(p.Name) || Has(p.Of.About) || p.Of.Events.Any(e => Has(e.Text)));
        rows = _playerSort.SelectedIndex switch
        {
            1 => rows.OrderByDescending(p => p.Of.Danger).ThenByDescending(p => p.Of.Last), 2 => rows.OrderByDescending(p => p.Of.Of(PlayerDid.Whisper)).ThenByDescending(p => p.Of.Last),
            3 => rows.OrderByDescending(p => p.Of.Times.Values.Sum()).ThenByDescending(p => p.Of.Last), 4 => rows.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => rows.OrderByDescending(p => p.Of.Last),
        };
        _playerRows = [.. rows];
        _playerCount.Text = $"{_playerRows.Count:N0} oyuncu · {_playerRows.Sum(p => p.Of.Of(PlayerDid.Kill)):N0} öldürme";
        int at = _playerRows.FindIndex(p => p.Name == _player);
        _players.SetCount(_playerRows.Count, at, toTop: at < 0);
        if (at >= 0)
            PickPlayer(_player);
        else if (_playerRows.Count > 0)
            _players.Choose(0);
        else
            PickPlayer(null);
    }

    private void PickPlayer(string? name)
    {
        bool other = name != _player;
        _player = name;
        var p = name != null ? _book.Players.GetValueOrDefault(name) : null;
        _storyRows = p == null ? [] : [.. p.Events.OrderByDescending(e => e.At)];
        _playerHead.Show(p == null ? null : new(name!, string.Join(" · ", new[] { p.Level > 0 ? $"Sv {p.Level}" : "", p.About, p.First.Date == p.Last.Date ? "" : $"ilk {Ago(p.First)}", $"son {Ago(p.Last)}" }.Where(t => t.Length > 0)),
        [
            ("ÖLDÜRDÜ", p.Of(PlayerDid.Kill).ToString("N0", Tr), p.Of(PlayerDid.Kill) > 0 ? Theme.Red : Theme.Muted), ("SALDIRDI", p.Of(PlayerDid.Attack).ToString("N0", Tr), p.Of(PlayerDid.Attack) > 0 ? Theme.Yellow : Theme.Muted),
            ("MESAJ", (p.Of(PlayerDid.Whisper) + p.Of(PlayerDid.Sent)).ToString("N0", Tr), Theme.Text),
        ]));
        bool listed = name != null && BlackList.Has(name);
        _listButton.Text = listed ? "✓  Kara listemde — çıkar" : "Kara listeye ekle";
        _listButton.ForeColor = listed ? Theme.Red : Theme.Text;
        _tips.SetToolTip(_listButton, "Kara listedeki oyuncu görülünce farm botu saldıranları bitirip oyundan çıkar,\nbir süre bekleyip yeniden girer. Bütün bilgisayarlarda geçerlidir.");
        _listButton.Visible = name != null && _tab == Tab.Players;
        _listButton.Invalidate();
        _story.SetCount(_storyRows.Count, toTop: other);
    }

    private void ToggleListed()
    {
        if (_player is not { } name)
            return;
        bool listed = BlackList.Has(name);
        if (!listed && AskBox.Ask(this, "Kara liste", $"{name} kara listeye eklensin mi?",
                "Farm botlarından biri onu görünce saldıranları bitirip oyundan çıkar, bir süre bekleyip yeniden girer. Bütün bilgisayarlarda geçerli olur.", "Ekle", "Vazgeç"))
            return;
        BlackList.Set(name, !listed);
        PickPlayer(name);
        _players.Invalidate();
    }

    internal static string Ago(DateTime at)
    {
        var now = DateTime.Now;
        return at.Date == now.Date ? at.ToString("HH:mm", Tr) : at.Date == now.Date.AddDays(-1) ? "dün " + at.ToString("HH:mm", Tr) : at.ToString("d MMM HH:mm", Tr);
    }

    /// <summary>What happened, and to or by which of our characters: two lines, as one was cut off in the narrow card.</summary>
    internal static (string What, string Who) Told(PlayerEvent e) => e.Did switch
    {
        PlayerDid.Kill => ("Karakterimizi öldürdü", e.Bot), PlayerDid.Attack => ("Karakterimize saldırdı", e.Bot), PlayerDid.Near => ("10 sn yanımızda durdu", $"{e.Bot} · video"),
        PlayerDid.Whisper => (e.Text, $"{e.Bot} karakterine yazdı"), PlayerDid.Sent => (e.Text, $"{e.Bot} (biz) yazdı"), PlayerDid.Request => (e.Text, e.Bot),
        _ => ("Görüldü, oyundan çıkıldı", e.Bot),
    };

    private void DrawPlayer(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _playerRows.Count)
            return;
        var (name, p) = _playerRows[row];
        void Count(PlayerDid did, Color color) => Cells.Line(g, p.Of(did) > 0 ? p.Of(did).ToString("N0", Tr) : "—", p.Of(did) > 0 ? _name : _body, r, p.Of(did) > 0 ? color : Theme.Faint, right: true);
        switch (column)
        {
            case 0: Cells.Two(g, r, name, _name, Theme.Text, string.Join(" · ", new[] { p.Level > 0 ? $"Sv {p.Level}" : "", p.About }.Where(t => t.Length > 0)), _small, Theme.Muted); break;
            case 1: Count(PlayerDid.Kill, Theme.Red); break;
            case 2: Count(PlayerDid.Attack, Theme.Yellow); break;
            case 3: Count(PlayerDid.Near, Theme.Text); break;
            case 4: Count(PlayerDid.Whisper, Theme.Blue); break;
            default: Cells.Line(g, Ago(p.Last), _small, r, Theme.Muted, right: true); break;
        }
    }

    private void DrawStory(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _storyRows.Count)
            return;
        var e = _storyRows[row];
        if (column == 1)
        {
            Cells.Line(g, Ago(e.At), _small, r, Theme.Faint, right: true);
            return;
        }
        var (icon, color) = e.Did switch
        {
            PlayerDid.Kill => ("skull", Theme.Red), PlayerDid.Attack => ("sword", Theme.Yellow), PlayerDid.Near => ("film", Theme.Muted), PlayerDid.Whisper => ("chat", Theme.Blue),
            PlayerDid.Sent => ("chat", Theme.Gold), PlayerDid.Request => ("user", Theme.Violet), _ => ("shield", Theme.Red),
        };
        float s = P(17);
        Icons.Draw(g, icon, new RectangleF(r.X, r.Y + (r.Height - s) / 2, s, s), color, 1.7f);
        var text = new Rectangle(r.X + P(26), r.Y, r.Width - P(26), r.Height);
        var (what, who) = Told(e);
        Cells.Two(g, text, what, _body, Theme.Text, who, _small, Theme.Muted);
    }

    // ── Wealth ──

    private void FillWealth()
    {
        double money = _holderRows.Sum(h => (double)h.Money), bag = _holderRows.Sum(h => h.Bag), worn = _holderRows.Sum(h => h.Worn);
        var known = _holderRows.Where(h => h.DayAgo != null).ToList();
        double day = known.Sum(h => (double)(h.Money - h.DayAgo!.Value));
        _wealthStrip.Show(new("gem", "TOPLAM SERVET", Short(money + bag + worn), $"{_holderRows.Count} karakter", Theme.GoldLight),
            new("coin", "YANG", Short(money), known.Count > 0 ? $"24 saatte {Signed(day)}" : "", Theme.Gold),
            new("bag", "ÇANTALAR", Short(bag), "", Theme.Blue), new("shield", "ÜSTÜNDEKİLER", Short(worn), "", Theme.Violet));
        int at = _holderRows.FindIndex(h => h.Name == _holder);
        _holders.SetCount(_holderRows.Count, at);
        if (at >= 0)
            PickHolder(_holder);
        else if (_holderRows.Count > 0)
            _holders.Choose(0);
        else
            PickHolder(null);
    }

    private static string Signed(double v) => (v < 0 ? "−" : "+") + Short(Math.Abs(v));

    private Wealth.Holder? HolderNow => _holderRows.Find(h => h.Name == _holder);
    private Wealth.Line? LotAt(int row) => HolderNow is { } h && row >= 0 && row < h.Lines.Count ? h.Lines[row] : null;

    private void PickHolder(string? name)
    {
        bool other = name != _holder;
        _holder = name;
        var h = HolderNow;
        _holderHead.Show(h == null ? null : new(h.Name, $"{h.Lines.Count} çeşit eşya · son bilgi {Ago(h.At)}",
            [("YANG", Short(h.Money), Theme.GoldLight), ("ÇANTA", Short(h.Bag), Theme.Text), ("ÜSTÜNDE", Short(h.Worn), Theme.Text)]));
        _lots.SetCount(h?.Lines.Count ?? 0, toTop: other);
    }

    private void DrawHolder(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _holderRows.Count)
            return;
        var h = _holderRows[row];
        switch (column)
        {
            case 0: Cells.Two(g, r, h.Name, _name, Theme.Text, "son bilgi " + Ago(h.At), _small, Theme.Muted); break;
            case 1: Cells.Line(g, Short(h.Money), _body, r, Theme.Text, right: true); break;
            case 2: Cells.Line(g, h.DayAgo is long before ? Signed(h.Money - before) : "—", _body, r, h.DayAgo is long b && h.Money != b ? h.Money > b ? Theme.Green : Theme.Red : Theme.Faint, right: true); break;
            case 3: Cells.Line(g, Short(h.Bag), _body, r, Theme.Text, right: true); break;
            case 4: Cells.Line(g, Short(h.Worn), _body, r, Theme.Text, right: true); break;
            default: Cells.Line(g, Short(h.All), _name, r, Theme.GoldLight, right: true); break;
        }
    }

    private void DrawLot(Graphics g, int row, int column, Rectangle r)
    {
        if (LotAt(row) is not { } l)
            return;
        bool market = l.From is Wealth.From.Sold or Wealth.From.Asked or Wealth.From.Estimate;
        switch (column)
        {
            case 0:
                int icon = P(30);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + (r.Height - icon) / 2f, icon, icon), l.Name, l.Vnum, l.Bonuses.Length > 0);
                string sub = string.Join(" · ", new[] { l.Worn ? "üstünde" : l.Count > 1 ? $"{l.Count.ToString("N0", Tr)} adet" : "", l.Bonuses }.Where(t => t.Length > 0));
                Cells.Two(g, new Rectangle(r.X + icon + P(9), r.Y, r.Width - icon - P(9), r.Height), l.Name, _body, Theme.Text, sub, _small, l.Worn ? Theme.Violet : Theme.Muted);
                break;
            case 1: Cells.Line(g, l.Price > 0 ? (l.From == Wealth.From.Estimate ? "≈ " : "") + Short(l.Price) : "—", _small, r, Theme.Muted, right: true); break;
            default: Cells.Line(g, l.Worth > 0 ? Short(l.Worth) : "—", market ? _name : _body, r, market ? Theme.GoldLight : Theme.Muted, right: true); break;
        }
    }

    /// <summary>A name, a line under it, three numbers.</summary>
    private sealed class FactHead : Drawn
    {
        internal sealed record Facts(string Title, string Sub, (string Label, string Value, Color Color)[] Boxes);
        private Facts? _facts;
        public void Show(Facts? facts) { _facts = facts; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Clear(g);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (_facts is not { } f)
                return;
            float k = DeviceDpi / 96f;
            using var title = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            using var small = new Font("Segoe UI", 8.25f);
            using var tiny = new Font("Segoe UI", 7.25f, FontStyle.Bold);
            using var value = new Font("Segoe UI", 11f, FontStyle.Bold);
            Cells.Line(g, f.Title, title, new Rectangle(0, 0, Width, title.Height), Theme.Text);
            Cells.Line(g, f.Sub, small, new Rectangle(0, title.Height, Width, small.Height + 2), Theme.Muted);
            float gap = 8 * k, w = (Width - gap * (f.Boxes.Length - 1)) / f.Boxes.Length, y = title.Height + small.Height + 10 * k, h = Height - y - 2;
            for (int i = 0; i < f.Boxes.Length; i++)
            {
                var r = new RectangleF(i * (w + gap) + 0.5f, y, w - 1, h);
                using (var path = Theme.RoundRect(r, 8 * k))
                    Fx.Surface(g, path, r, Theme.Secondary);
                Cells.Two(g, Rectangle.Inflate(Rectangle.Round(r), -(int)(9 * k), 0), f.Boxes[i].Label, tiny, Theme.Faint, f.Boxes[i].Value, value, f.Boxes[i].Color);
            }
        }
    }
}
