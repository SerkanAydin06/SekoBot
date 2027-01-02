using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>"Hedefler": what each character is to reach and when it would; "Etkinlik": every special item, how many were got and
/// lost, how many are held now and what they'd bring.</summary>
internal sealed partial class InsightForm
{
    // ── Goals ──

    private Card _goalBar = null!, _goalCard = null!;
    private ComboBox _goalWho = null!, _goalKind = null!;
    private TextBox _goalText = null!;
    private Field _goalField = null!;
    private ProButton _goalAdd = null!;
    private Label _goalNote = null!;
    private ProTable _goals = null!;
    private List<Goals.State> _goalRows = [];

    private void BuildGoals()
    {
        _goalBar = new Card();
        Controls.Add(_goalBar);
        _goalWho = Choice(_goalBar);
        _goalKind = Choice(_goalBar);
        _goalKind.Items.AddRange(["Seviye", "Yang"]);
        _goalKind.SelectedIndex = 0;
        (_goalText, _goalField) = Box(_goalBar, "ör. 30");
        _goalKind.SelectedIndexChanged += (_, _) => _goalText.PlaceholderText = _goalKind.SelectedIndex == 0 ? "ör. 30" : "ör. 10m";
        _goalAdd = new ProButton { Text = "Hedef ekle", Kind = ButtonKind.Gold, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        _goalAdd.Click += (_, _) => AddGoal();
        _goalText.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter)
                return;
            e.SuppressKeyPress = true;
            AddGoal();
        };
        _goalBar.Controls.Add(_goalAdd);
        _goalNote = Note(_goalBar);
        _goalCard = new Card();
        Controls.Add(_goalCard);
        _goals = new ProTable
        {
            EmptyIcon = "target", EmptyTitle = "Henüz hedef yok", EmptyText = "Yukarıdan karakteri seç, \"30\" seviye ya da \"10m\" yang gibi bir hedef yaz. Varılınca Telegram'a haber gelir.", RowUnits = 54,
        };
        _goals.SetColumns(new("KARAKTER", 130, Sorts: false), new("HEDEF", 130, Sorts: false), new("NE KADARI TAMAM", 190, Flex: true, Sorts: false), new("KALAN", 96, Right: true, Drop: 1, Sorts: false),
            new("SAATTE", 92, Right: true, Drop: 2, Sorts: false), new("NE ZAMAN", 190, Right: true, Sorts: false), new("", 40, Sorts: false));
        _goals.Buttons.Add(6);
        _goals.Cell = DrawGoal;
        _goals.Mark = row => row < _goalRows.Count ? ColorOf(_goalRows[row].Goal.Name) : null;
        _goals.Tip = (row, column) => row >= _goalRows.Count ? null : (column, _goalRows[row]) switch
        {
            (3, { Guessed: true }) => "Bu seviyelerin EXP'sini henüz hiçbir bot görmedi: önceki seviyelere bakılarak tahmin edildi",
            (4, { Goal.Yang: true }) => "Son 12 saatlik farmda cebindeki yangın saatte ne kadar arttığı (iksir ve alışveriş düşülmüş)",
            (4, _) => "Son 12 saatlik farmın ortalaması",
            (5, { Hours: not null }) => "Bu hızla ve hiç durmadan farm yaparsa",
            (6, _) => "Hedefi sil",
            _ => null,
        };
        _goals.ButtonClicked += (row, _) =>
        {
            if (row >= _goalRows.Count)
                return;
            var goal = _goalRows[row].Goal;
            if (goal.ReachedAt == null && AskBox.Ask(this, "Hedef", "Bu hedef silinsin mi?", $"{goal.Name}: {Goals.Words(goal)}", "Sil", "Vazgeç", AskBox.Kind.Danger) != true)
                return;
            Goals.Remove(_folder, goal);
            FillGoals();
        };
        _goalCard.Controls.Add(_goals);
    }

    private void AddGoal()
    {
        bool yang = _goalKind.SelectedIndex == 1;
        string text = _goalText.Text.Trim().TrimEnd('.');
        long? target = yang ? YangText.Parse(text) : int.TryParse(text, out int level) && level is > 0 and <= 250 ? level : null;
        string? wrong = _goalWho.SelectedItem is not string ? "Önce karakter seç." : target is not > 0 ? yang ? "Yang böyle yazılır: 10m, 500 bin, 2.500.000" : "Seviyeyi sayı olarak yaz: 30" : null;
        if (wrong == null && Goals.Now(_folder).GetValueOrDefault((string)_goalWho.SelectedItem!) is { } now && (yang ? now.Money >= target : now.Level >= target))
            wrong = yang ? $"Cebinde zaten {Short(now.Money!.Value)} yang var." : $"Zaten {now.Level}. seviyede.";
        if (wrong != null)
        {
            (_goalNote.ForeColor, _goalNote.Text) = (Theme.Yellow, wrong);
            _goalText.Focus();
            return;
        }
        Goals.Add(_folder, new Goal { Name = (string)_goalWho.SelectedItem!, Yang = yang, Target = target!.Value, SetAt = DateTime.Now });
        Goals.Tick(_folder, DateTime.Now); // where it begins
        _goalText.Clear();
        FillGoals();
    }

    internal void FillGoals()
    {
        if (_goalWho.Items.Count != _all.Count || _goalWho.Items.Cast<string>().Except(_all.Keys).Any())
        {
            string? had = _goalWho.SelectedItem as string;
            _goalWho.Items.Clear();
            _goalWho.Items.AddRange([.. _all.Keys]);
            _goalWho.SelectedItem = had;
            if (_goalWho.SelectedIndex < 0 && _goalWho.Items.Count > 0)
                _goalWho.SelectedIndex = 0;
        }
        _goalRows = Goals.Of(Goals.Load(_folder), Goals.Now(_folder), _all, Goals.Levels(_folder), DateTime.Now);
        (_goalNote.ForeColor, _goalNote.Text) = (Theme.Muted, "Varılınca Telegram'a haber gelir.");
        _goals.SetCount(_goalRows.Count);
    }

    private static string WhenText(double hours, DateTime now)
    {
        if (hours > 24 * 60)
            return "2 aydan uzun";
        var at = now.AddHours(hours);
        return at.Date == now.Date ? $"bugün {at:HH:mm}" : at.Date == now.Date.AddDays(1) ? $"yarın {at:HH:mm}" : at.ToString("d MMMM dddd", Tr);
    }

    private void DrawGoal(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _goalRows.Count)
            return;
        var s = _goalRows[row];
        switch (column)
        {
            case 0:
                Cells.Two(g, r, s.Goal.Name, _name, Theme.Text, s.Now is { } now ? $"Sv {now.Level}" + (s.Away ? " · oyunda değil" : now.Money is long m ? $" · {Short(m)} yang" : "") : "oyunda değil", _small, Theme.Muted);
                break;
            case 1: Cells.Two(g, r, s.Goal.Yang ? Short(s.Goal.Target) + " yang" : s.Goal.Target + ". seviye", _name, Theme.GoldLight, "konduğu gün: " + s.Goal.SetAt.ToString("d MMM", Tr), _small, Theme.Faint); break;
            case 2:
                if (s.Done is not double done)
                {
                    Cells.Line(g, "Karakter oyuna girince görünecek", _small, r, Theme.Faint);
                    break;
                }
                int text = P(46), h = P(8);
                var bar = new RectangleF(r.X, r.Y + (r.Height - h) / 2f, Math.Max(P(20), r.Width - text - P(8)), h);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var path = Theme.RoundRect(bar, h / 2f))
                using (var back = new SolidBrush(Theme.Inset))
                    g.FillPath(back, path);
                if (done > 0)
                    using (var path = Theme.RoundRect(bar with { Width = Math.Max(h, bar.Width * (float)done) }, h / 2f))
                    using (var fill = new SolidBrush(s.Reached ? Theme.Green : Theme.Gold))
                        g.FillPath(fill, path);
                Cells.Line(g, $"%{Math.Floor(done * 100):0}", _name, new Rectangle(r.Right - text, r.Y, text, r.Height), s.Reached ? Theme.Green : Theme.Text, right: true);
                break;
            case 3: Cells.Line(g, s.Reached ? "—" : s.Missing is double left ? (s.Guessed ? "≈ " : "") + Short(left) : "—", _body, r, Theme.Text, right: true); break;
            case 4: Cells.Line(g, s.PerHour is double speed ? Short(Math.Max(0, speed)) : "—", _body, r, Theme.Muted, right: true); break;
            case 5:
                if (s.Reached)
                    Cells.Two(g, r, "Varıldı", _name, Theme.Green, s.Goal.ReachedAt!.Value.ToString("d MMM HH:mm", Tr), _small, Theme.Muted, right: true);
                else if (s.Hours is double hours)
                {
                    string farm = (hours >= 100 ? $"{hours.ToString("N0", Tr)} sa" : Span(hours * 60)) + " farm";
                    // No clock for one that isn't farming now.
                    Cells.Two(g, r, (s.Guessed ? "≈ " : "") + (s.Away ? farm : WhenText(hours, DateTime.Now)), _name, Theme.Text, s.Away ? "oyuna girince" : farm, _small, Theme.Muted, right: true);
                }
                else
                    Cells.Line(g, s.PerHour is <= 0 ? "Yang artmıyor" : s.Missing == null ? "—" : "Farm kaydı az", _small, r, Theme.Faint, right: true);
                break;
            default:
                int x = P(14);
                Icons.Draw(g, "x", new RectangleF(r.X + (r.Width - x) / 2f, r.Y + (r.Height - x) / 2f, x, x), _goals.Over == (row, column) ? Theme.Red : Theme.Muted, 1.8f);
                break;
        }
    }

    // ── Event items ──

    private Card _eventBar = null!, _eventCard = null!;
    private MarketStrip _eventStrip = null!;
    private ComboBox _eventWhich = null!, _eventSort = null!, _eventSpan = null!;
    private Label _eventNote = null!;
    private ProTable _events = null!;
    private EventBook _eventBook = new();

    private sealed record EventRow(string Name, int Vnum, int Got, int Missed, int Others, int Held, double Price, Wealth.From From, string Who, string HeldBy)
    {
        public double Worth => Held * Price;
    }
    private List<EventRow> _eventRows = [];

    private void BuildEvents()
    {
        _eventStrip = new MarketStrip { Units = 76 };
        Controls.Add(_eventStrip);
        _eventBar = new Card();
        Controls.Add(_eventBar);
        ComboBox Pick(params string[] items)
        {
            var box = Choice(_eventBar);
            box.Items.AddRange(items);
            box.SelectedIndex = 0;
            box.SelectedIndexChanged += (_, _) => FillEvents(toTop: true);
            return box;
        }
        _eventWhich = Pick("Etkinlik eşyaları", "Bütün özel eşyalar");
        _eventSpan = Pick("Son 7 gün", "Bugün", "Son 30 gün", "Son 90 gün");
        _eventSort = Pick("En çok alınan", "En çok kaçan", "Eldekinin değeri", "Tanesi en pahalı", "Ada göre");
        _eventNote = Note(_eventBar);
        _eventCard = new Card();
        Controls.Add(_eventCard);
        _events = new ProTable
        {
            EmptyIcon = "spark", EmptyTitle = "Bu sürede etkinlik eşyası görülmedi", EmptyText = "Botlar yerde etkinlik eşyası gördükçe burada sayılır.",
            ItemOf = row => row < _eventRows.Count ? (_eventRows[row].Name, "") : null,
        };
        _events.SetColumns(new("EŞYA", 190, Flex: true, Sorts: false), new("ALINAN", 76, Right: true, Sorts: false), new("KAÇAN", 84, Right: true, Sorts: false), new("ŞU AN ELDE", 88, Right: true, Drop: 1, Sorts: false),
            new("TANESİ", 88, Right: true, Sorts: false), new("ELDEKİNİN DEĞERİ", 130, Right: true, Sorts: false));
        _events.Cell = DrawEvent;
        _events.Tip = (row, column) => row >= _eventRows.Count ? null : (column, _eventRows[row]) switch
        {
            (1, var e) => e.Who,
            (2, { Others: > 0 } e) => $"Ayrıca {e.Others} tanesi başkasınındı",
            (3, { Held: > 0 } e) => e.HeldBy,
            (4, var e) => e.From switch
            {
                Wealth.From.Sold => "Pazarda son 7 günde gerçekten satıldığı orta fiyat", Wealth.From.Asked or Wealth.From.Estimate => "Pazarda istenen fiyat (satış kaydı az)",
                Wealth.From.Shop => "Satıcının (NPC) verdiği fiyat", _ => "Fiyatı bilinmiyor",
            },
            _ => null,
        };
        _eventCard.Controls.Add(_events);
    }

    /// <summary>The names of the game's event items (its rewards include swords; those aren't what one collects).</summary>
    private static Dictionary<string, int> EventNames()
    {
        var names = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        foreach (int vnum in Loot.AllEventItems)
            if (Loot.KindOf(vnum) != LootKind.Equipment && ItemBook.NameOf(vnum) is { Length: > 0 } name)
                names.TryAdd(name, vnum);
        return names;
    }

    internal void FillEvents(bool toTop = false)
    {
        var now = DateTime.Now;
        var from = _eventSpan.SelectedIndex switch { 0 => now.Date.AddDays(-6), 1 => now.Date, 2 => now.Date.AddDays(-29), _ => now.Date.AddDays(-89) };
        var events = EventNames();
        bool all = _eventWhich.SelectedIndex == 1;
        var seen = _eventBook.Bots.Keys.SelectMany(b => _eventBook.Within(b, from, now).Select(i => (Bot: b, Name: i.Key, Of: i.Value))).ToLookup(i => i.Name, StringComparer.CurrentCultureIgnoreCase);
        var held = _holderRows.SelectMany(h => h.Lines.Where(l => !l.Worn).Select(l => (h.Name, Line: l))).ToLookup(l => l.Line.Name, StringComparer.CurrentCultureIgnoreCase);
        var names = seen.Select(s => s.Key).Where(n => all || events.ContainsKey(n)).Concat(events.Keys.Where(held.Contains)).Distinct(StringComparer.CurrentCultureIgnoreCase);
        var rows = names.Select(n =>
        {
            int vnum = events.GetValueOrDefault(n) is > 0 and var known ? known : held[n].Select(h => h.Line.Vnum).FirstOrDefault();
            var bots = seen[n].OrderByDescending(s => s.Of.Got).ToList();
            var (price, source) = _junk(n) ? (0, Wealth.From.None) : Wealth.Price(n, "", vnum > 0 ? ItemBook.Get(vnum)?.Sell ?? 0 : 0, _stats, _sold);
            return new EventRow(n, vnum, bots.Sum(b => b.Of.Got), bots.Sum(b => b.Of.Missed), bots.Sum(b => b.Of.Others), held[n].Sum(h => h.Line.Count), price, source,
                string.Join("\n", bots.Select(b => $"{b.Bot}: {b.Of.Got} alındı" + (b.Of.Missed > 0 ? $", {b.Of.Missed} kaçtı" : ""))),
                string.Join("\n", held[n].GroupBy(h => h.Name).Select(h => $"{h.Key}: {h.Sum(x => x.Line.Count)}")));
        });
        _eventRows = [.. (_eventSort.SelectedIndex switch
        {
            0 => rows.OrderByDescending(e => e.Got), 1 => rows.OrderByDescending(e => e.Missed), 2 => rows.OrderByDescending(e => e.Worth), 3 => rows.OrderByDescending(e => e.Price),
            _ => rows.OrderBy(e => e.Name, StringComparer.CurrentCulture),
        }).ThenByDescending(e => e.Worth).ThenBy(e => e.Name, StringComparer.CurrentCulture)];
        int got = _eventRows.Sum(e => e.Got), missed = _eventRows.Sum(e => e.Missed);
        double farm = _all.Values.SelectMany(g => g.Within(from, now)).Sum(h => h.Farm) / 60;
        _eventStrip.Show(
            new("gem", "ALINAN", got.ToString("N0", Tr), farm >= 1 ? $"farmda saatte {(got / farm).ToString("0.0", Tr)}" : "", Theme.Green),
            new("alert", "KAÇAN", missed.ToString("N0", Tr), got + missed > 0 ? $"kaçma oranı %{(100.0 * missed / (got + missed)).ToString("0.#", Tr)}" : "", missed > 0 ? Theme.Red : Theme.Muted),
            new("bag", "ŞU AN ELDE", _eventRows.Sum(e => e.Held).ToString("N0", Tr), "botların çantasında", Theme.Text),
            new("coin", "ELDEKİNİN DEĞERİ", _marketRead ? Short(_eventRows.Sum(e => e.Worth)) : "…", "pazar fiyatıyla", Theme.Gold));
        _eventNote.Text = $"{_eventRows.Count:N0} çeşit eşya";
        _events.SetCount(_eventRows.Count, toTop ? -1 : _events.Selected, toTop);
    }

    private void DrawEvent(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _eventRows.Count)
            return;
        var e = _eventRows[row];
        switch (column)
        {
            case 0:
                int icon = P(32);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + (r.Height - icon) / 2f, icon, icon), e.Name, e.Vnum, false);
                Cells.Line(g, e.Name, _name, new Rectangle(r.X + icon + P(9), r.Y, r.Width - icon - P(9), r.Height), Theme.Text);
                break;
            case 1: Cells.Line(g, e.Got.ToString("N0", Tr), _name, r, e.Got > 0 ? Theme.Text : Theme.Faint, right: true); break;
            case 2:
                if (e.Missed == 0)
                    Cells.Line(g, "0", _body, r, Theme.Faint, right: true);
                else
                    Cells.Two(g, r, e.Missed.ToString("N0", Tr), _name, Theme.Red, $"%{(100.0 * e.Missed / (e.Got + e.Missed)).ToString("0.#", Tr)}", _small, Theme.Muted, right: true);
                break;
            case 3: Cells.Line(g, e.Held.ToString("N0", Tr), _body, r, e.Held > 0 ? Theme.Text : Theme.Faint, right: true); break;
            case 4: Cells.Line(g, e.Price > 0 ? Short(e.Price) : "—", _body, r, Theme.Muted, right: true); break;
            default: Cells.Line(g, e.Worth > 0 ? Short(e.Worth) : "—", _name, r, e.Worth > 0 ? Theme.GoldLight : Theme.Faint, right: true); break;
        }
    }

    private void ArrangeGoals(int gap, int y, int inner, int bottom)
    {
        bool goals = _tab == Tab.Goals, events = _tab == Tab.Events;
        _goalBar.Visible = _goalCard.Visible = goals;
        _eventStrip.Visible = _eventBar.Visible = _eventCard.Visible = events;
        if (goals)
        {
            _goalBar.SetBounds(gap, y, inner, P(54));
            Place(_goalWho, P(12), P(10), P(170), P(34));
            Place(_goalKind, P(192), P(10), P(110), P(34));
            Place(_goalField, P(312), P(10), P(160), P(34));
            Place(_goalAdd, P(482), P(10), P(120), P(34));
            Place(_goalNote, P(616), P(10), inner - P(630), P(34));
            y += P(54) + gap;
            _goalCard.SetBounds(gap, y, inner, bottom - y);
            Place(_goals, P(6), P(6), inner - P(12), _goalCard.Height - P(12));
        }
        else if (events)
        {
            _eventStrip.SetBounds(gap, y, inner, P(76));
            y += P(76) + gap;
            _eventBar.SetBounds(gap, y, inner, P(54));
            Place(_eventWhich, P(12), P(10), P(180), P(34));
            Place(_eventSpan, P(202), P(10), P(130), P(34));
            Place(_eventSort, P(342), P(10), P(170), P(34));
            Place(_eventNote, P(526), P(10), inner - P(540), P(34));
            y += P(54) + gap;
            _eventCard.SetBounds(gap, y, inner, bottom - y);
            Place(_events, P(6), P(6), inner - P(12), _eventCard.Height - P(12));
        }
    }
}
