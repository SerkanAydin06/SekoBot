using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// The market window's "Arananlar": on the left a form for one wanted item (its price, up to two bonuses, how many to buy by
/// itself) and how the watch tells; on the right every wanted item with what the market has of it now.
/// </summary>
internal sealed partial class MarketForm
{
    /// <summary>A wanted item against the market now: sales at its price or cheaper, the cheapest one of all.</summary>
    internal sealed record WantRow(MarketWant Want, int Hits, double? Cheapest, string Seller, int Vnum);

    private Card _formCard = null!, _tellCard = null!, _wantedCard = null!;
    private Label _formNote = null!, _tellNote = null!;
    private readonly List<Label> _captions = [];
    private TextBox _wName = null!, _wMax = null!, _wMin1 = null!, _wMin2 = null!, _wBuy = null!;
    private Field _wNameBox = null!, _wMaxBox = null!, _wMin1Box = null!, _wMin2Box = null!, _wBuyBox = null!;
    private ComboBox _wBonus1 = null!, _wBonus2 = null!;
    private ProButton _wAdd = null!, _wCancel = null!;
    private Toggle _tDeals = null!, _tNotify = null!;
    private Slider _tPercent = null!, _tMinutes = null!;
    private ProTable _wantedList = null!;
    private List<WantRow> _wantRows = [];
    private MarketWant? _editing;

    private const string NoBonus = "Efsun şartı yok";

    private void BuildWanted()
    {
        _formCard = new Card { Caption = "YENİ ARANAN ÜRÜN" };
        _tellCard = new Card { Caption = "BİLDİRİM VE TAKİP" };
        _wantedCard = new Card { Caption = "ARANAN ÜRÜNLER" };
        Controls.AddRange([_formCard, _tellCard, _wantedCard]);
        foreach (string text in new[] { "Eşya adı", "Tanesi en fazla", "Kendisi alsın (en çok)", "Efsun şartı", "en az" })
        {
            var caption = Note(_formCard);
            caption.Text = text;
            _captions.Add(caption);
        }
        (_wName, _wNameBox) = Box(_formCard, "ör. Kavrama Taşı+4", 10f);
        _wName.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        _wName.AutoCompleteSource = AutoCompleteSource.CustomSource;
        _wName.Enter += (_, _) =>
        {
            if (_wName.AutoCompleteCustomSource.Count == 0 && Memory.ItemBook.Count > 0)
                _wName.AutoCompleteCustomSource.AddRange([.. Memory.ItemBook.All().Select(i => i.Name).Where(n => n.Length > 0).Distinct()]);
        };
        (_wMax, _wMaxBox) = PriceBox(_formCard, "her fiyat");
        (_wBuy, _wBuyBox) = Box(_formCard, "0 = haber ver");
        _wBonus1 = BonusPick();
        _wBonus2 = BonusPick();
        (_wMin1, _wMin1Box) = Box(_formCard, "0");
        (_wMin2, _wMin2Box) = Box(_formCard, "0");
        _wAdd = Button(_formCard, "Listeye ekle", "plus", ButtonKind.Gold);
        _wCancel = Button(_formCard, "Vazgeç", "x", ButtonKind.Ghost);
        _wCancel.Visible = false;
        _formNote = Note(_formCard);
        _formNote.AutoEllipsis = false;
        _formNote.TextAlign = ContentAlignment.TopLeft;
        _formNote.Text = "Fiyatı \"4,5m\", \"500 bin\" gibi yazabilirsin. Adet yazarsan bot, bu fiyata ya da daha ucuza bulunca dükkândan kendisi satın alır.";
        _wAdd.Click += (_, _) => AddWanted();
        _wCancel.Click += (_, _) => ClearWanted();
        foreach (var box in new[] { _wName, _wMax, _wBuy, _wMin1, _wMin2 })
            box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddWanted(); } };

        _tDeals = Switch(_tellCard, "Kelepirleri haber ver", _profile.MarketDeals);
        _tNotify = Switch(_tellCard, "Bulunanları Telegram'a da yaz", _profile.MarketNotify);
        _tPercent = new Slider { Minimum = 10, Maximum = 90, Step = 5, Value = Math.Clamp(_profile.MarketDealPercent, 10, 90), Font = new Font("Segoe UI", 9f) };
        _tMinutes = new Slider { Minimum = 5, Maximum = 1440, Step = 5, Value = Math.Clamp(_profile.MarketRefreshMinutes, 5, 1440), Font = new Font("Segoe UI", 9f) };
        _tellCard.Controls.AddRange([_tPercent, _tMinutes]);
        foreach (string text in new[] { "Kelepir sınırı (% ucuz)", "Yeniden okuma (dk)" })
        {
            var caption = Note(_tellCard);
            caption.Text = text;
            _captions.Add(caption);
        }
        _tellNote = Note(_tellCard);
        _tellNote.AutoEllipsis = false;
        _tellNote.TextAlign = ContentAlignment.TopLeft;
        _tellNote.Text = $"Piyasa fiyatı için en az {MarketPrice.SureSellers} farklı satıcı aranır; uçuk fiyatlar sayılmaz. Yeni açılan dükkânlar her zaman hemen okunur.";
        _tDeals.CheckedChanged += (_, _) => { _profile.MarketDeals = _tDeals.Checked; _save(); };
        _tNotify.CheckedChanged += (_, _) => { _profile.MarketNotify = _tNotify.Checked; _save(); };
        _tPercent.ValueChanged += (_, _) => { _profile.MarketDealPercent = (int)_tPercent.Value; _save(); _typing.Stop(); _typing.Start(); };
        _tMinutes.ValueChanged += (_, _) => { _profile.MarketRefreshMinutes = (int)_tMinutes.Value; _save(); };

        _wantedList = new ProTable
        {
            RowUnits = 54, EmptyIcon = "target", EmptyTitle = "Henüz aranan ürün yok",
            EmptyText = "Soldan bir ürün ekle ya da İlanlar'da bir satışı seçip \"Bu fiyatı takip et\"e bas. Pazarda çıkınca haber verilir.",
        };
        _wantedList.SetColumns(new("EŞYA", 190, Flex: true, Sorts: false), new("İSTENEN FİYAT", 108, Right: true, Sorts: false), new("ŞU AN PAZARDA", 150, Sorts: false),
            new("OTOMATİK ALIM", 112, Drop: 1, Sorts: false), new("", 40, Sorts: false), new("", 40, Sorts: false));
        _wantedList.Buttons.Add(4);
        _wantedList.Buttons.Add(5);
        _wantedList.Cell = DrawWanted;
        _wantedList.Mark = row => row < _wantRows.Count && _wantRows[row].Hits > 0 ? Theme.Green : null;
        _wantedList.Tip = (_, column) => column switch { 4 => "Pazarda göster", 5 => "Listeden çıkar", _ => "Tıkla: düzenle" };
        _wantedList.Picked += row => { if (row < _wantRows.Count) EditWanted(_wantRows[row].Want); };
        _wantedList.ButtonClicked += (row, column) =>
        {
            if (row >= _wantRows.Count)
                return;
            var want = _wantRows[row].Want;
            if (column == 4)
                ShowInMarket(want);
            else
            {
                _profile.MarketWanted.Remove(want);
                _save();
                if (ReferenceEquals(_editing, want))
                    ClearWanted();
                ShowWanted();
                Tell($"Listeden çıkarıldı: {want.Label()}");
            }
        };
        _wantedCard.Controls.Add(_wantedList);
        ShowWanted();
    }

    private ComboBox BonusPick()
    {
        var box = Choice(_formCard);
        box.DropDownWidth = 280;
        box.Items.Add(NoBonus);
        box.SelectedIndex = 0;
        box.DropDown += (_, _) => FillPick(box);
        return box;
    }

    private static void FillPick(ComboBox box)
    {
        foreach (string name in BonusBook.Shared.Names().Order(StringComparer.CurrentCulture))
            if (!box.Items.Contains(name))
                box.Items.Add(name);
    }

    private void ArrangeWanted(int gap, int y, int inner, int bottom)
    {
        _formCard.Visible = _tellCard.Visible = _wantedCard.Visible = _tab == Tab.Wanted;
        if (_tab != Tab.Wanted)
            return;
        int left = Math.Clamp((int)(inner * 0.32f), P(340), P(430)), pad = P(16), w = left - 2 * pad, g = P(8), rowH = P(32);
        int room = bottom - y - gap;
        // A low window: the explaining lines left out.
        bool notes = room >= P(620);
        int formH = P(notes ? 368 : 312), tellH = P(notes ? 214 : 166);
        // Filled down to the bottom beside the list; what is left over goes between the lines of the lower card.
        _formCard.SetBounds(gap, y, left, formH);
        int cy = P(34);
        void Caption(int i, int x, int width) => Place(_captions[i], x - 3, cy, width, P(18));
        Caption(0, pad, w);
        Place(_wNameBox, pad, cy + P(18), w, rowH);
        cy += P(18) + rowH + g;
        int half = (w - g) / 2;
        Caption(1, pad, half);
        Caption(2, pad + half + g, half);
        Place(_wMaxBox, pad, cy + P(18), half, rowH);
        Place(_wBuyBox, pad + half + g, cy + P(18), w - half - g, rowH);
        cy += P(18) + rowH + g;
        int least = P(76);
        Caption(3, pad, w - least);
        Caption(4, pad + w - least, least);
        Place(_wBonus1, pad, cy + P(18), w - least - g, rowH);
        Place(_wMin1Box, pad + w - least, cy + P(18), least, rowH);
        cy += P(18) + rowH + g;
        Place(_wBonus2, pad, cy, w - least - g, rowH);
        Place(_wMin2Box, pad + w - least, cy, least, rowH);
        cy += rowH + P(12);
        bool editing = _editing != null;
        _wCancel.Visible = editing;
        Place(_wAdd, pad, cy, editing ? w - P(110) - g : w, P(36));
        Place(_wCancel, pad + w - P(110), cy, P(110), P(36));
        cy += P(36) + P(10);
        _formNote.Visible = _tellNote.Visible = notes;
        Place(_formNote, pad - 3, cy, w + 6, P(50));

        int ty = y + formH + gap;
        _tellCard.SetBounds(gap, ty, left, bottom - ty);
        int spare = Math.Clamp((_tellCard.Height - tellH) / 5, 0, P(12)), line = P(30) + spare;
        cy = P(36) + spare / 2;
        int sliderW = Math.Min(P(170), w / 2);
        Place(_tDeals, pad, cy, w, P(28));
        cy += line;
        Place(_captions[5], pad - 3, cy, w - sliderW, P(28));
        Place(_tPercent, pad + w - sliderW, cy, sliderW, P(28));
        cy += line;
        Place(_captions[6], pad - 3, cy, w - sliderW, P(28));
        Place(_tMinutes, pad + w - sliderW, cy, sliderW, P(28));
        cy += line;
        Place(_tNotify, pad, cy, w, P(28));
        cy += line + P(4);
        Place(_tellNote, pad - 3, cy, w + 6, P(50));

        _wantedCard.SetBounds(gap + left + gap, y, inner - left - gap, bottom - y);
        _wantedList.SetBounds(P(8), P(32), _wantedCard.Width - P(14), _wantedCard.Height - P(40));
    }

    /// <summary>Each wanted item against the sales of the list.</summary>
    private List<WantRow> WantedNow(IReadOnlyList<MarketListing> all) =>
        [.. _profile.MarketWanted.ToArray().Select(w =>
        {
            int hits = 0, vnum = 0;
            MarketListing? low = null;
            foreach (var l in all)
            {
                if (!w.Matches(l.Name, l.Bonuses) || OwnCharacters.Has(l.Owner))
                    continue;
                vnum = l.Vnum;
                if (w.MaxPrice <= 0 || l.UnitPrice <= w.MaxPrice)
                    hits++;
                if (low == null || l.UnitPrice < low.UnitPrice)
                    low = l;
            }
            return new WantRow(w, hits, low?.UnitPrice, low?.Owner ?? "", vnum);
        })];

    /// <summary>The wanted items shown again (after a change: against the market on a worker).</summary>
    private void ShowWanted()
    {
        var known = _wantRows.Concat(_data?.Wanted ?? []).GroupBy(r => r.Want).ToDictionary(r => r.Key, r => r.Last());
        void Fill(IReadOnlyList<WantRow> rows)
        {
            _wantRows = [.. rows];
            _wantedList.SetCount(_wantRows.Count, _wantRows.FindIndex(r => ReferenceEquals(r.Want, _editing)));
            _wantedCard.CaptionRight = _wantRows.Count == 0 ? "" : $"{_wantRows.Count} ürün · {_wantRows.Count(r => r.Hits > 0)} tanesinin fiyatı uygun";
        }
        Fill([.. _profile.MarketWanted.Select(w => known.GetValueOrDefault(w) ?? new WantRow(w, 0, null, "", 0))]);
        if (!_started || _profile.MarketWanted.Count == 0)
        {
            if (_data != null)
                _data = _data with { Wanted = _wantRows };
            return;
        }
        var engine = _engine();
        Task.Run(() => Read(engine, again: false) is { } data
            ? (data, Rows: WantedNow(data.Book.Find(new MarketQuery(""), BonusBook.Shared, int.MaxValue, allowEmpty: true)))
            : (null, Rows: [])).ContinueWith(task =>
        {
            if (IsDisposed || task.IsFaulted || task.Result.data == null)
                return;
            // Only those still wanted (one may have been taken out meanwhile).
            var now = task.Result.Rows.Where(r => _profile.MarketWanted.Contains(r.Want)).ToList();
            if (now.Count != _profile.MarketWanted.Count)
                return;
            Fill(now);
            _data = (_data ?? task.Result.data) with { Wanted = now };
            ShowNumbers();
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void AddWanted()
    {
        string name = _wName.Text.Trim();
        if (name.Length == 0)
        {
            Tell("Önce eşyanın adını yaz.");
            _wName.Focus();
            return;
        }
        if (YangText.Parse(_wMax.Text) is not long max)
        {
            Tell("Fiyat okunamadı; \"4,5m\", \"500 bin\" ya da \"1.250.000\" gibi yaz.");
            _wMax.Focus();
            return;
        }
        if (Whole(_wBuy.Text) is not int buy || buy < 0 || Whole(_wMin1.Text) is not int min1 || Whole(_wMin2.Text) is not int min2)
        {
            Tell("Adet ve efsun değeri yalnız rakam olmalı.");
            return;
        }
        if (buy > 0 && max <= 0)
        {
            Tell("Kendisi alsın diye adet yazdın; \"Tanesi en fazla\" fiyatını da yaz.");
            _wMax.Focus();
            return;
        }
        var want = new MarketWant
        {
            Name = name, MaxPrice = max, BuyMost = buy,
            Bonuses = [.. new[] { (Kind: _wBonus1.SelectedIndex > 0 ? (string)_wBonus1.SelectedItem! : "", Min: min1), (Kind: _wBonus2.SelectedIndex > 0 ? (string)_wBonus2.SelectedItem! : "", Min: min2) }
                .Where(b => b.Kind.Length > 0).DistinctBy(b => b.Kind).Select(b => new MarketBonus { Name = b.Kind, Min = b.Min })],
        };
        int at = _editing == null ? -1 : _profile.MarketWanted.IndexOf(_editing);
        if (at >= 0)
        {
            // Changed, not new: what was bought so far still counts, and bonuses past the form's two stay.
            want.Bought = _editing!.Bought;
            want.Bonuses.AddRange(_editing.Bonuses.Skip(2).Where(b => want.Bonuses.All(o => o.Name != b.Name)));
            _profile.MarketWanted[at] = want;
            for (int i = _profile.MarketWanted.Count - 1; i >= 0; i--)
                if (!ReferenceEquals(_profile.MarketWanted[i], want) && want.SameAs(_profile.MarketWanted[i]))
                    _profile.MarketWanted.RemoveAt(i);
        }
        else
        {
            _profile.MarketWanted.RemoveAll(want.SameAs);
            _profile.MarketWanted.Add(want);
        }
        _save();
        Tell($"{(at >= 0 ? "Değiştirildi" : "Eklendi")}: {want.Label()}{(max > 0 ? $" · tanesi en fazla {BotEngine.MarketYang(max)}" : "")}{(buy > 0 ? $" · en çok {buy:N0} tane kendisi alacak" : "")}");
        ClearWanted();
        ShowWanted();
        _wName.Focus();
    }

    private static int? Whole(string text) => text.Trim().Length == 0 ? 0 : int.TryParse(text.Trim().Replace(".", ""), out int v) ? v : null;

    private void EditWanted(MarketWant want)
    {
        _editing = want;
        _wName.Text = want.Name;
        _wMax.Text = YangText.Show(want.MaxPrice);
        _wBuy.Text = want.BuyMost > 0 ? want.BuyMost.ToString() : "";
        (ComboBox Box, TextBox Min)[] fields = [(_wBonus1, _wMin1), (_wBonus2, _wMin2)];
        for (int i = 0; i < fields.Length; i++)
        {
            var (box, min) = fields[i];
            var bonus = i < want.Bonuses.Count ? want.Bonuses[i] : null;
            if (bonus != null && !box.Items.Contains(bonus.Name))
                box.Items.Add(bonus.Name);
            box.SelectedIndex = bonus == null ? 0 : box.Items.IndexOf(bonus.Name);
            min.Text = bonus == null || bonus.Min == 0 ? "" : bonus.Min.ToString();
        }
        _formCard.Caption = "ARANANI DÜZENLE";
        _wAdd.Text = "Değişikliği kaydet";
        _wAdd.Icon = "check";
        _formCard.Invalidate(true);
        Arrange();
    }

    private void ClearWanted()
    {
        _editing = null;
        _wName.Text = _wMax.Text = _wBuy.Text = _wMin1.Text = _wMin2.Text = "";
        _wBonus1.SelectedIndex = _wBonus2.SelectedIndex = 0;
        _formCard.Caption = "YENİ ARANAN ÜRÜN";
        _wAdd.Text = "Listeye ekle";
        _wAdd.Icon = "plus";
        _wantedList.SetCount(_wantRows.Count);
        _formCard.Invalidate(true);
        Arrange();
    }

    private void ShowInMarket(MarketWant w)
    {
        ClearFilters();
        _filling = true;
        _find.Text = w.Name;
        // The search takes one bonus: the first asked for.
        if (w.Bonuses.FirstOrDefault() is { } bonus)
        {
            FillBonuses();
            _filling = true;
            if (_bonus.Items.IndexOf(bonus.Name) is > 0 and var at)
            {
                _bonus.SelectedIndex = at;
                _least.Text = bonus.Min == 0 ? "" : bonus.Min.ToString();
            }
        }
        _sort.SelectedIndex = (int)Order.Cheapest;
        _filling = false;
        _tab = Tab.Wanted;
        Show(Tab.Sales);
    }

    private void DrawWanted(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _wantRows.Count)
            return;
        var (want, hits, cheapest, seller, vnum) = _wantRows[row];
        switch (column)
        {
            case 0:
                int icon = r.Height - P(16);
                Cells.Item(g, new RectangleF(r.X + P(4) + 0.5f, r.Y + P(8) + 0.5f, icon, icon), want.Name, vnum, want.Bonuses.Count > 0);
                r = new Rectangle(r.X + icon + P(14), r.Y, r.Width - icon - P(14), r.Height);
                Cells.Two(g, r, want.Name.Trim(), _name, Theme.Text, string.Join(" · ", want.Bonuses.Select(b => b.Min == 0 ? b.Name : $"{b.Name} en az {b.Min}")), _small, Color.FromArgb(184, 166, 240));
                break;
            case 1:
                Cells.Two(g, r, want.MaxPrice > 0 ? BotEngine.MarketYang(want.MaxPrice) : "her fiyat", _name, want.MaxPrice > 0 ? Theme.GoldLight : Theme.Muted,
                    want.MaxPrice > 0 ? "ya da ucuzu" : "", _small, Theme.Faint, right: true);
                break;
            case 2:
                int h = _pill.Height * 14 / 10, top = r.Y + (r.Height - h - _small.Height) / 2;
                var (text, color) = hits > 0 ? ($"{hits:N0} ilan uygun", Theme.Green) : cheapest != null ? ("daha pahalı", Theme.Yellow) : ("satan yok", Theme.Muted);
                if (cheapest == null)
                {
                    Cells.Pill(g, text, _pill, r, color);
                    break;
                }
                Cells.Pill(g, text, _pill, new Rectangle(r.X, top, r.Width, h), color);
                Cells.Line(g, $"en ucuz {MarketBoard.Short(cheapest.Value)} · {seller}", _small, new Rectangle(r.X + P(5), top + h, r.Width - P(5), _small.Height), Theme.Muted);
                break;
            case 3:
                if (want.BuyMost > 0 && want.MaxPrice > 0)
                {
                    Cells.Two(g, new Rectangle(r.X, r.Y, r.Width, r.Height - P(6)), $"{want.Bought:N0} / {want.BuyMost:N0} alındı", _body, want.BuyLeft == 0 ? Theme.Green : Theme.Text, "", _small, Theme.Muted);
                    float w = Math.Min(r.Width, P(96)), y = r.Y + r.Height / 2f + P(9);
                    using (var track = Theme.RoundRect(new RectangleF(r.X, y, w, P(4)), P(2)))
                    using (var fill = new SolidBrush(Theme.BorderStrong))
                        g.FillPath(fill, track);
                    float done = w * Math.Clamp(want.Bought / (float)want.BuyMost, 0, 1);
                    if (done >= P(4))
                    {
                        using var bar = Theme.RoundRect(new RectangleF(r.X, y, done, P(4)), P(2));
                        using var fill = new SolidBrush(Theme.Gold);
                        g.FillPath(fill, bar);
                    }
                }
                else
                    Cells.Line(g, "yalnız haber", _small, r, Theme.Faint);
                break;
            case 4:
            case 5:
                bool over = _wantedList.Over == (row, column);
                float s = P(17);
                Icons.Draw(g, column == 4 ? "search" : "x", new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s),
                    over ? column == 4 ? Theme.GoldLight : Theme.Red : Theme.Muted, 2f);
                break;
        }
    }
}
