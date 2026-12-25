using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>"Satış → Satış listesi": what each character is to put up in the market, how many now and at what price, changed
/// by the user in the bar under the list (<see cref="SellPlan"/>).</summary>
internal sealed partial class InsightForm
{
    private const string Everyone = "Bütün karakterler";
    private bool PlanShown => _saleView.SelectedIndex == 0;
    private ComboBox _planWho = null!;
    private ProTable _plan = null!;
    private TextBox _planCount = null!, _planPrice = null!;
    private Field _planCountField = null!, _planPriceField = null!;
    private Label _planItem = null!, _planTimes = null!, _planNote = null!;
    private ProButton _planSave = null!, _planOut = null!, _planReset = null!;
    private List<SellPlan.Row> _planRows = [];
    private IReadOnlyDictionary<string, SaleGuide.Row> _pace = new Dictionary<string, SaleGuide.Row>();
    private IReadOnlyDictionary<string, SellPlan.Pace> _planPace = new Dictionary<string, SellPlan.Pace>();
    private SellPlan.Row? _planPick;

    private void BuildPlan()
    {
        _planWho = Choice(_saleFilters);
        _planWho.Items.Add(Everyone);
        _planWho.SelectedIndex = 0;
        _planWho.SelectedIndexChanged += (_, _) => { if (!_filling) FillSales(); };
        _plan = new ProTable { EmptyIcon = "bag", EmptyTitle = "Satılacak eşya yok", EmptyText = "Karakterlerin çantasında pazarda para edecek bir şey görünmüyor." };
        _plan.SetColumns(new("EŞYA", 180, Flex: true, Sorts: false), new("KİMDE", 104, Drop: 2, Sorts: false), new("VAR", 58, Right: true, Sorts: false), new("ŞİMDİ KOY", 86, Right: true, Sorts: false),
            new("TANESİ", 96, Right: true, Sorts: false), new("EN UCUZ İLAN", 104, Right: true, Drop: 3, Sorts: false), new("HEPSİ KAÇ GÜNDE", 124, Right: true, Drop: 1, Sorts: false), new("ŞİMDİKİ TUTAR", 112, Right: true, Sorts: false));
        _plan.Cell = DrawPlan;
        _plan.ItemOf = row => row < _planRows.Count ? (_planRows[row].Name, _planRows[row].Bonuses) : null;
        _plan.Tip = (row, column) => row >= _planRows.Count ? null : _planRows[row] is var r && column switch
        {
            0 when r.Bonuses.Length > 0 => r.Name + "\n" + r.Bonuses.Replace(", ", "\n"),
            3 when r.Choice?.Count != null => $"Senin yazdığın (öneri {r.SuggestPut:N0})",
            3 => r.PerDay is double d ? $"Bu fiyattan günde ~{Pieces(d)} tane satabilirsin (temkinli tahmin): iki günde gidecek kadarı, karakterler arasında bölüşülmüş" : "Satış kaydı az: önce birkaç tane dene",
            4 when r.Choice?.Price != null => $"Senin yazdığın (öneri {Short(r.Suggest)})",
            4 => r.Sure ? "En ucuz ilanın hemen altı; en ucuz ilan çok uçuksa gerçekten satıldığı fiyat" : "Aynısını satan az: efsunlarına göre tahmin",
            6 => r.PerDay is double d ? $"Bütün karakterlerdekinin tamamı; bu fiyattan günde ~{Pieces(d)} tane (görülen satışların yarısı)" : "Son 7 günde yeterli satış görülmedi",
            _ => null,
        } is { } tip ? tip : null;
        _plan.Picked += row => PickPlan(row < _planRows.Count ? _planRows[row] : null, write: true);
        _saleCard.Controls.Add(_plan);

        _planItem = Note(_saleCard);
        _planItem.TextAlign = ContentAlignment.MiddleLeft;
        _planItem.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        _planItem.ForeColor = Theme.Text;
        (_planCount, _planCountField) = Box(_saleCard, "adet");
        _planTimes = Note(_saleCard);
        (_planTimes.Text, _planTimes.TextAlign) = ("adet ×", ContentAlignment.MiddleCenter);
        (_planPrice, _planPriceField) = Box(_saleCard, "tanesi, ör. 85 bin");
        _planNote = Note(_saleCard);
        _planNote.TextAlign = ContentAlignment.MiddleLeft;
        ProButton Button(string text, ButtonKind kind, string tip, Action click)
        {
            var button = new ProButton { Text = text, Kind = kind, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            button.Click += (_, _) => click();
            _saleCard.Controls.Add(button);
            _tips.SetToolTip(button, tip);
            return button;
        }
        _planSave = Button("Kaydet", ButtonKind.Gold, "Yazdığın adet ve fiyat bu karakter için hatırlanır (Enter)", SavePlan);
        _planOut = Button("Satma", ButtonKind.Ghost, "Bu eşya satılmasın; istersen sonra geri alırsın", () => SetPlan(p => p with { Out = !p.Out }));
        _planReset = Button("Öneriye dön", ButtonKind.Ghost, "Senin yazdıkların silinir, önerilen adet ve fiyat gelir", () => SetPlan(p => p with { Price = null, Count = null, Out = false }));
        foreach (var box in new[] { _planCount, _planPrice })
            box.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter)
                    return;
                e.SuppressKeyPress = true;
                SavePlan();
            };
    }

    private static string Pieces(double perDay) => perDay >= 10 ? perDay.ToString("N0", Tr) : perDay.ToString("0.#", Tr);

    /// <summary>The list with the bar to change the picked row under it.</summary>
    private void ArrangePlan(int w, int h)
    {
        bool shown = PlanShown;
        _planWho.Visible = _plan.Visible = shown;
        foreach (Control c in new Control[] { _planItem, _planCountField, _planTimes, _planPriceField, _planNote, _planSave, _planOut, _planReset })
            c.Visible = shown;
        if (!shown)
            return;
        Place(_planWho, P(482), P(10), P(160), P(34));
        int bar = P(78), y = h - bar;
        Place(_plan, P(6), P(6), w - P(12), y - P(10));
        Place(_planItem, P(16), y, w - P(32), P(24));
        y += P(28);
        int x = P(14);
        void Next(Control c, int wide) { Place(c, x, y, P(wide), P(34)); x += P(wide + 8); }
        Next(_planCountField, 74);
        Next(_planTimes, 44);
        Next(_planPriceField, 140);
        Next(_planSave, 86);
        Next(_planOut, 86);
        Next(_planReset, 112);
        Place(_planNote, x + P(4), y, w - x - P(18), P(34));
    }

    private void FillPlan(string find)
    {
        var all = SellPlan.Of(_holderRows, _sellBag, _planPace, _stats, SellPlan.Load(_folder));
        string[] who = [Everyone, .. all.Select(r => r.Who).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
        if (!who.SequenceEqual(_planWho.Items.Cast<string>()))
        {
            string? had = _planWho.SelectedItem as string;
            bool was = _filling;
            _filling = true;
            _planWho.Items.Clear();
            _planWho.Items.AddRange(who);
            _planWho.SelectedIndex = Math.Max(0, Array.IndexOf(who, had));
            _filling = was;
        }
        string of = _planWho.SelectedItem as string ?? Everyone;
        _planRows = [.. all.Where(r => (of == Everyone || r.Who == of) && (find.Length == 0
            || new[] { r.Name, r.Bonuses, r.Who }.Any(t => Tr.CompareInfo.IndexOf(t, find, System.Globalization.CompareOptions.IgnoreCase) >= 0)))];
        _saleCount.Text = $"{_planRows.Count(r => !r.Out):N0} eşya · şimdi koyulacak ~{Short(_planRows.Sum(r => r.Now))} · hepsi ~{Short(_planRows.Sum(r => r.All))}";
        int at = _planPick is { } pick ? _planRows.FindIndex(r => r.Who == pick.Who && r.Vnum == pick.Vnum && r.Bonuses == pick.Bonuses) : -1;
        _plan.SetCount(_planRows.Count, at);
        // What is being typed stays while the same row is read anew.
        PickPlan(at >= 0 ? _planRows[at] : null, write: at < 0);
    }

    private void PickPlan(SellPlan.Row? row, bool write)
    {
        _planPick = row;
        foreach (Control c in new Control[] { _planCount, _planPrice, _planSave, _planOut })
            c.Enabled = row != null;
        _planReset.Enabled = row?.Choice != null;
        _planItem.Text = row == null ? "Değiştirmek için listeden bir eşya seç" : $"{row.Name}{(row.Bonuses.Length > 0 ? " · " + row.Bonuses : "")} · {row.Who}";
        _planOut.Text = row?.Out == true ? "Geri al" : "Satma";
        if (!write)
            return;
        _planCount.Text = row?.Put.ToString(Tr) ?? "";
        _planPrice.Text = row?.Price.ToString("N0", Tr) ?? "";
        if (row != null && Warning(row) is { } odd)
            Tell(odd, Theme.Yellow);
        else
            Tell(row is { Usual: > 1 and var usual, Have: > 1, Out: false } ? $"Çoğu {usual:N0} adetlik yığınla satılıyor: {usual:N0} tanesi {Short(usual * row.Price)}" : "", Theme.Muted);
    }

    /// <summary>What is odd about a row's price (null: nothing).</summary>
    private static string? Warning(SellPlan.Row r) => r.Out ? null
        : r.Price < r.Suggest * 0.7 ? $"Öneriden çok ucuz (öneri {Short(r.Suggest)})"
        : r.Cheapest is double c && r.Price > c ? $"Pazarda daha ucuzu var: {Short(c)}" : null;

    private void Tell(string text, Color color) => (_planNote.ForeColor, _planNote.Text) = (color, text);

    private void SavePlan()
    {
        if (_planPick is not { } row)
            return;
        long? price = YangText.Parse(_planPrice.Text);
        if (!int.TryParse(_planCount.Text.Trim(), out int count) || count < 1 || count > row.Have)
        {
            Tell($"Adet 1 ile {row.Have:N0} arasında olmalı.", Theme.Yellow);
            _planCount.Focus();
            return;
        }
        if (price is not > 0)
        {
            Tell("Fiyat böyle yazılır: 85 bin, 1,2m, 250.000", Theme.Yellow);
            _planPrice.Focus();
            return;
        }
        // Left as suggested: goes on with the market.
        SetPlan(p => p with { Out = false, Price = price == (long)row.Suggest ? null : price, Count = count == row.SuggestPut ? null : count });
    }

    private void SetPlan(Func<SellChoice, SellChoice> change)
    {
        if (_planPick is not { } row)
            return;
        try { SellPlan.Set(_folder, change(row.Choice ?? new SellChoice { Who = row.Who, Vnum = row.Vnum, Bonuses = row.Bonuses })); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Tell("Kaydedilemedi: " + ex.Message, Theme.Red);
            return;
        }
        FillSales();
        PickPlan(_planPick, write: true);
        string? odd = _planPick is { } now ? Warning(now) : null;
        Tell("✓ Kaydedildi" + (odd != null ? " · " + odd : ""), odd != null ? Theme.Yellow : Theme.Green);
    }

    private void DrawPlan(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _planRows.Count)
            return;
        var s = _planRows[row];
        Color Ink(Color color) => s.Out ? Theme.Faint : color;
        switch (column)
        {
            case 0:
                int icon = P(32);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + (r.Height - icon) / 2f, icon, icon), s.Name, s.Vnum, s.Bonuses.Length > 0);
                Cells.Two(g, new Rectangle(r.X + icon + P(9), r.Y, r.Width - icon - P(9), r.Height), s.Name, _name, Ink(Theme.Text), s.Bonuses, _small, Ink(Color.FromArgb(196, 178, 255)));
                break;
            case 1: Cells.Line(g, s.Who, _small, r, Ink(Theme.Muted)); break;
            case 2: Cells.Line(g, s.Have.ToString("N0", Tr), _body, r, Ink(Theme.Muted), right: true); break;
            case 3: Cells.Line(g, s.Out ? "satma" : s.Put.ToString("N0", Tr), _name, r, Ink(s.Choice?.Count != null ? Theme.Blue : Theme.Text), right: true); break;
            case 4: Cells.Line(g, (s.Sure || s.Choice?.Price != null ? "" : "≈ ") + Short(s.Price), _name, r, Ink(s.Choice?.Price != null ? Theme.Blue : Theme.GoldLight), right: true); break;
            case 5: Cells.Line(g, s.Cheapest is double c ? Short(c) : "—", _body, r, Ink(Theme.Muted), right: true); break;
            case 6:
                if (s.Days is double days && !s.Out)
                    Cells.Pill(g, DaysText(days), _pill, r, days <= 2 ? Theme.Green : days <= 7 ? Theme.Yellow : Theme.Red, right: true);
                else
                    Cells.Line(g, s.Out ? "—" : "kayıt az", _small, r, Theme.Faint, right: true);
                break;
            default: Cells.Line(g, s.Out ? "—" : Short(s.Now), _name, r, Ink(Theme.Text), right: true); break;
        }
    }

    /// <summary>For a trial's pictures.</summary>
    internal void TryPlan(int view, int row)
    {
        _saleView.SelectedIndex = view;
        if (view == 0)
            _plan.Choose(row);
    }
}
