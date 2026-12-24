using System.Drawing.Drawing2D;
using System.Globalization;
using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>
/// One item in a small window, opened from any list of items (the user, 2026-12-24: "herhangi bir listede eşyaya tıklayınca"):
/// its picture, what it sells for and how that went, the cheapest sales, what drops it, who has it.
/// </summary>
internal sealed class ItemCard : Form
{
    /// <summary>The market now, when the game is open (else the kept one is read).</summary>
    internal static Func<MarketBook?>? BookNow { get; set; }
    /// <summary>The bag here now: whose, what.</summary>
    internal static Func<(string Who, IEnumerable<(int Vnum, int Count)> Lots)?>? BagNow { get; set; }
    /// <summary>Opens the market window at an item.</summary>
    internal static Action<string>? OpenMarket { get; set; }

    private static ItemCard? _open;
    private static (ItemFacts.Market? Of, DateTime At) _market;
    private static readonly SemaphoreSlim Reading = new(1, 1);

    private readonly ItemCardView _view = new();
    private readonly ProButton _go = new() { Text = "Pazarda aç", Kind = ButtonKind.Gold }, _shut = new() { Text = "Kapat", Kind = ButtonKind.Ghost };
    private string _name = "";
    private int _turn;

    /// <summary>The card of <paramref name="name"/>, beside the mouse (or where it stands already).</summary>
    public static void Open(string name, string bonuses = "", bool onTop = false)
    {
        // "Büyük Balta+0  ✦ …" out of a price list: the name alone.
        name = MarketPrice.NameOf(name).Trim();
        if (name.Length == 0 || name.StartsWith("eşya #", StringComparison.Ordinal))
            return;
        bool fresh = _open is not { IsDisposed: false };
        var card = fresh ? _open = new ItemCard() : _open!;
        if (fresh)
            card.PlaceAt(Cursor.Position);
        card.TopMost = onTop || !fresh && card.TopMost;
        if (!card.Visible)
            card.Show();
        card.Activate();
        card.Fill(name, bonuses);
    }

    internal ItemCard()
    {
        Text = "PARDUS · Eşya";
        AppIcon.Use(this);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Surface;
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(P(440), P(640));
        Controls.AddRange([_view, _go, _shut]);
        _go.Click += (_, _) => { if (_name.Length > 0) OpenMarket?.Invoke(_name); };
        _shut.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Load += (_, _) => Fx.Polish(this);
        // The market's lists are big: not kept once the card is shut.
        FormClosed += (_, _) => _market = default;
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private void PlaceAt(Point at)
    {
        var work = Screen.FromPoint(at).WorkingArea;
        Height = Math.Min(Height, work.Height);
        int x = at.X + P(24) + Width <= work.Right ? at.X + P(24) : at.X - P(24) - Width;
        Location = new Point(Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - Width)), Math.Clamp(at.Y - Height / 3, work.Top, Math.Max(work.Top, work.Bottom - Height)));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int pad = P(16), foot = P(34), w = ClientSize.Width - 2 * pad, top = ClientSize.Height - pad - foot;
        _view.SetBounds(pad, pad, w, Math.Max(10, top - P(10) - pad));
        _go.SetBounds(pad, top, w - P(110), foot);
        _shut.SetBounds(pad + w - P(100), top, P(100), foot);
    }

    private async void Fill(string name, string bonuses)
    {
        int turn = ++_turn;
        _name = name;
        _view.Show(name, bonuses, null);
        try
        {
            var facts = await Task.Run(() => ReadAsync(name, bonuses));
            if (!IsDisposed && turn == _turn)
                Use(facts);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!IsDisposed && turn == _turn)
                _view.Failed("Bilgiler okunamadı; birazdan yeniden dene.");
        }
        catch (Exception e) { Background.Fault("Eşya kartı", e); }
    }

    internal void Use(ItemFacts facts)
    {
        _name = facts.Name;
        _view.Show(facts.Name, facts.Bonuses, facts);
        // As tall as what there is to tell, on the screen it stands on.
        var work = Screen.FromControl(this).WorkingArea;
        int frame = Height - ClientSize.Height, tall = _view.Needed() + 2 * P(16) + P(44);
        ClientSize = new Size(ClientSize.Width, Math.Min(tall, work.Height - frame));
        if (Bottom > work.Bottom)
            Top = Math.Max(work.Top, work.Bottom - Height);
    }

    private static async Task<ItemFacts> ReadAsync(string name, string bonuses)
    {
        await Reading.WaitAsync();
        try
        {
            if (DateTime.Now - _market.At > TimeSpan.FromMinutes(3))
                _market = (ReadMarket(), DateTime.Now);
        }
        finally { Reading.Release(); }
        var drops = DropJournal.Load(Path.Combine(ProfileStore.Directory, "dusme-kaydi.json")).Maps;
        var bags = new List<(string, IEnumerable<(int, int)>)>();
        var here = BagNow?.Invoke();
        if (here is { } mine)
            bags.Add((mine.Who, mine.Lots));
        if (Directory.Exists(AllLogs.HostFolder))
            foreach (string file in Directory.EnumerateFiles(AllLogs.HostFolder, "*" + Wealth.FileEnd))
                if (Path.GetFileName(file)[..^Wealth.FileEnd.Length] is var who && who != here?.Who && Wealth.Load(file) is { } note)
                    bags.Add((who, note.Lots.Select(l => (l.Vnum, l.Count))));
        return ItemFacts.Of(name, bonuses, _market.Of, drops, MobBook.Load(), bags);
    }

    internal static ItemFacts.Market? ReadMarket()
    {
        string? map = BookNow?.Invoke()?.Map ?? BotEngine.LatestMarketMap();
        if (map == null)
            return null;
        var book = BookNow?.Invoke() ?? MarketBook.Load(BotEngine.MarketFolder, map);
        var sold = new Dictionary<string, MarketSales.SoldItem>(MarketBook.NameComparer);
        foreach (var s in MarketSales.Load(BotEngine.MarketFolder, map).SoldSince(DateTime.Now))
            sold.TryAdd(s.Key, s);
        return new(book, book.Stats().DistinctBy(s => s.Name, MarketBook.NameComparer).ToDictionary(s => s.Name, MarketBook.NameComparer),
            MarketHistory.Load(BotEngine.MarketFolder, map), sold);
    }
}

/// <summary>The card itself, drawn by hand.</summary>
internal sealed class ItemCardView : Drawn
{
    private const int MostRows = 5;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private string _name = "", _bonuses = "", _note = "";
    private ItemFacts? _facts;
    private RectangleF _plot;
    private int _day = -1;

    public void Show(string name, string bonuses, ItemFacts? facts)
    {
        (_name, _bonuses, _facts, _note, _day) = (name, bonuses, facts, facts == null ? "Bilgiler okunuyor…" : "", -1);
        Invalidate();
    }

    public void Failed(string note) { _note = note; Invalidate(); }

    private float K => DeviceDpi / 96f;
    private int P(float units) => (int)MathF.Round(units * K);

    private const float HeadU = 66, BoxesU = 112, ChartU = 138, TitleU = 28, RowU = 23, NoteU = 24;

    private static int Lines(int count) => Math.Clamp(count, 0, MostRows);

    /// <summary>The height everything takes.</summary>
    public int Needed() => _facts is not { } f ? P(500)
        : P(HeadU + BoxesU + (f.Days.Count > 1 ? ChartU : TitleU + NoteU) + TitleU + (f.Sales.Count > 0 ? RowU * Lines(f.Sales.Count) : NoteU)
            + TitleU + (f.From.Count > 0 ? RowU * Lines(f.From.Count) : NoteU) + (f.Held.Count > 0 ? TitleU + NoteU : 0) + 4);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int day = _facts is { Days.Count: > 1 } f && _plot.Width > 0 && RectangleF.Inflate(_plot, 6, 12).Contains(e.Location)
            ? Math.Clamp((int)Math.Round((e.X - _plot.X) / _plot.Width * (f.Days.Count - 1)), 0, f.Days.Count - 1) : -1;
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

    /// <summary>For the trial pictures.</summary>
    internal void TryDay(int day) { _day = day; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        _plot = default;
        using var body = new Font("Segoe UI", 9f);
        using var small = new Font("Segoe UI", 8.25f);
        using var bold = new Font("Segoe UI", 9f, FontStyle.Bold);
        int w = Width, icon = P(54);

        // ── The item ──
        Cells.Item(g, new RectangleF(0.5f, 0.5f, icon, icon), _name, _facts?.Vnum ?? 0, _bonuses.Length > 0);
        int tx = icon + P(12), y = P(_bonuses.Length > 0 ? 0 : 7);
        using (var name = new Font("Segoe UI", 13f, FontStyle.Bold))
        {
            Cells.Line(g, _name, name, new Rectangle(tx, y, w - tx, name.Height), Theme.Text);
            y += name.Height;
        }
        var about = new List<string>();
        if (_facts?.Info is { } info)
        {
            if (info.Level > 0)
                about.Add($"{info.Level} seviyelik");
            about.Add(info.Sell > 0 ? $"satıcı (NPC) {info.Sell.ToString("N0", Tr)} yang verir" : "satıcı (NPC) para vermez");
        }
        if (about.Count > 0)
            Cells.Line(g, string.Join(" · ", about), small, new Rectangle(tx, y, w - tx, P(17)), Theme.Muted);
        if (_bonuses.Length > 0)
            Cells.Line(g, _bonuses, small, new Rectangle(tx, y + P(17), w - tx, P(17)), Color.FromArgb(184, 166, 240));
        y = P(HeadU);
        if (_facts is not { } f)
        {
            TextRenderer.DrawText(g, _note, body, new Rectangle(0, y, w, P(80)), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            return;
        }

        // ── The numbers ──
        var s = f.Stats;
        int sellers = s == null ? 0 : s.Sellers > 0 ? s.Sellers : s.Shops, held = f.Held.Sum(h => h.Count);
        string Price(double v) => v > 0 ? MarketBoard.Short(v) : "—";
        (string Label, string Value, Color Color)[] boxes =
        [
            ("GERÇEKTEN SATILDIĞI", f.Sold is { } sold ? Price(sold.Price) : "—", Theme.GoldLight),
            ("PİYASADA İSTENEN", s is { Agreed: true } ? Price(s.Average) : s is { Estimate: > 0 } ? "≈ " + Price(s.Estimate) : "—", Theme.Text),
            ("EN UCUZ İLAN", f.Sales.Count > 0 ? Price(f.Sales[0].UnitPrice) : "—", Theme.Green),
            ("SATAN", sellers > 0 ? $"{sellers} satıcı" : "yok", Theme.Text),
            ("7 GÜNDE SATILAN", f.Sold is { } sum ? $"{sum.Pieces.ToString("N0", Tr)} adet" : "—", Theme.Text),
            ("ÇANTALARDA", held > 0 ? held.ToString("N0", Tr) + " adet" : "yok", held > 0 ? Theme.Blue : Theme.Text),
        ];
        using (var tiny = new Font("Segoe UI", 7f, FontStyle.Bold))
        using (var value = new Font("Segoe UI", 11f, FontStyle.Bold))
        {
            float gap = P(8), bw = (w - 2 * gap) / 3f, bh = P(48);
            for (int i = 0; i < boxes.Length; i++)
            {
                var r = new RectangleF(i % 3 * (bw + gap) + 0.5f, y + i / 3 * (bh + P(6)) + 0.5f, bw - 1, bh - 1);
                using (var path = Theme.RoundRect(r, P(8)))
                    Fx.Surface(g, path, r, Theme.Secondary);
                bool none = boxes[i].Value is "—" or "yok";
                Cells.Two(g, Rectangle.Inflate(Rectangle.Round(r), -P(8), 0), boxes[i].Label, tiny, Theme.Muted, boxes[i].Value, value, none ? Theme.Faint : boxes[i].Color);
            }
        }
        y += P(BoxesU);

        // ── How the price went ──
        string note = _day >= 0 && _day < f.Days.Count
            ? $"{MarketForm.DayName(f.Days[_day].Day)}: piyasa {MarketBoard.Short(f.Days[_day].Average)} · en ucuz {MarketBoard.Short(f.Days[_day].Min)}"
            : f.Days.Count > 1 ? $"son {f.Days.Count} gün" : "";
        if (f.Days.Count > 1)
        {
            Title(g, "FİYAT GEÇMİŞİ", note, y, small);
            Chart(g, f.Days, new Rectangle(0, y + P(TitleU), w, P(ChartU - TitleU - 6)), small);
            y += P(ChartU);
        }
        else
            y = Empty(g, "FİYAT GEÇMİŞİ", f.MarketRead ? "Pazarda en az iki gün görülünce çizilir." : "Kayıtlı pazar listesi yok.", y, small);

        // ── Where it is sold, what drops it ──
        int left = Height - y - P(2 * TitleU + 4) - (f.Held.Count > 0 ? P(TitleU + NoteU) : 0) - (f.Sales.Count == 0 ? P(NoteU) : 0) - (f.From.Count == 0 ? P(NoteU) : 0);
        int room = Math.Max(0, left / P(RowU)), sales = Lines(f.Sales.Count), mobs = Lines(f.From.Count);
        while (sales + mobs > room && sales + mobs > 0)
            if (sales >= mobs) sales--; else mobs--;
        if (f.Sales.Count == 0)
            y = Empty(g, "EN UCUZ İLANLAR", f.MarketRead ? "Şu an pazarda satan yok." : "Kayıtlı pazar listesi yok.", y, small);
        else
        {
            Title(g, "EN UCUZ İLANLAR", f.Sales.Count > sales ? $"toplam {f.Sales.Count} ilan" : "", y, small);
            y += P(TitleU);
            for (int i = 0; i < sales; i++, y += P(RowU))
            {
                var l = f.Sales[i];
                Stripe(g, i, y);
                Cells.Line(g, MarketForm.Each(l.UnitPrice), bold, new Rectangle(P(6), y, P(100), P(RowU)), i == 0 ? Theme.Green : Theme.GoldLight);
                Cells.Line(g, l.Count > 1 ? $"{l.Count} adet" : "", small, new Rectangle(P(108), y, P(62), P(RowU)), Theme.Muted);
                Cells.Line(g, l.Owner, body, new Rectangle(P(172), y, w - P(172) - P(94), P(RowU)), Theme.Text);
                Cells.Line(g, MarketForm.Ago(l.Seen), small, new Rectangle(w - P(96), y, P(90), P(RowU)), Theme.Muted, right: true);
            }
        }
        if (f.From.Count == 0)
            y = Empty(g, "HANGİ MOBDAN DÜŞÜYOR", "Bot bunu bir mobdan düşerken henüz görmedi.", y, small);
        else
        {
            Title(g, "HANGİ MOBDAN DÜŞÜYOR", "botun gördükleri", y, small);
            y += P(TitleU);
            for (int i = 0; i < mobs; i++, y += P(RowU))
            {
                var d = f.From[i];
                Stripe(g, i, y);
                Cells.Line(g, d.Mob + (d.Level > 0 ? $"  Sv {d.Level}" : ""), body, new Rectangle(P(6), y, w / 2 - P(6), P(RowU)), Theme.Text);
                Cells.Line(g, d.Map, small, new Rectangle(w / 2 + P(4), y, w / 2 - P(134), P(RowU)), Theme.Muted);
                Cells.Line(g, $"{d.Kills.ToString("N0", Tr)} mobda {d.Seen.ToString("N0", Tr)}", small, new Rectangle(w - P(136), y, P(130), P(RowU)),
                    d.Kills >= MobWorth.SureKills ? Theme.GoldLight : Theme.Muted, right: true);
            }
        }
        if (f.Held.Count > 0)
        {
            Title(g, "KİMDE VAR", "", y, small);
            Cells.Line(g, string.Join("   ·   ", f.Held.Select(h => $"{h.Who} ×{h.Count.ToString("N0", Tr)}")), body, new Rectangle(P(6), y + P(TitleU), w - P(12), P(NoteU)), Theme.Text);
        }
    }

    private void Stripe(Graphics g, int row, int y)
    {
        if (row % 2 == 1)
            return;
        using var path = Theme.RoundRect(new RectangleF(0, y + 0.5f, Width - 1, P(RowU) - 1), P(5));
        using var fill = new SolidBrush(Color.FromArgb(12, 255, 255, 255));
        g.FillPath(fill, path);
    }

    private int Empty(Graphics g, string title, string text, int y, Font small)
    {
        Title(g, title, "", y, small);
        Cells.Line(g, text, small, new Rectangle(P(6), y + P(TitleU), Width - P(12), P(NoteU)), Theme.Faint);
        return y + P(TitleU) + P(NoteU);
    }

    private void Title(Graphics g, string text, string right, int y, Font small)
    {
        using var font = new Font("Segoe UI", 7.75f, FontStyle.Bold);
        y += P(9);
        Fx.CaptionMark(g, 0, y + font.Height / 2f, font.Height * 0.78f);
        int tw = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
        Cells.Line(g, text, font, new Rectangle(P(9), y, tw + 4, font.Height), Theme.Muted);
        Cells.Line(g, right, small, new Rectangle(P(20) + tw, y - 1, Width - P(20) - tw, small.Height), Theme.Muted, right: true);
    }

    private void Chart(Graphics g, List<DayPrice> days, Rectangle box, Font small)
    {
        double top = days.Max(d => d.Average), low = days.Min(d => Math.Min(d.Min, d.Average));
        if (top - low < top * 0.05)
            (top, low) = (top * 1.05 + 1, low * 0.95);
        int labels = P(50);
        var plot = _plot = new RectangleF(labels, box.Y + P(5), box.Width - labels - P(6), box.Height - P(24));
        PointF At(int i, double v) => new(plot.X + i * plot.Width / (days.Count - 1), (float)(plot.Bottom - (v - low) / (top - low) * plot.Height));
        using (var grid = new Pen(Theme.Border))
            for (int i = 0; i < 3; i++)
            {
                float gy = plot.Y + i * plot.Height / 2;
                g.DrawLine(grid, plot.X, gy, plot.Right, gy);
                Cells.Line(g, MarketBoard.Short(top - (top - low) * i / 2), small, new Rectangle(0, (int)gy - P(8), labels - P(6), P(16)), Theme.Faint, right: true);
            }
        var average = days.Select((d, i) => At(i, d.Average)).ToArray();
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
        int ty = (int)plot.Bottom + P(3);
        Cells.Line(g, MarketForm.DayName(days[0].Day), small, new Rectangle((int)plot.X, ty, P(70), P(15)), Theme.Faint);
        Cells.Line(g, MarketForm.DayName(days[^1].Day), small, new Rectangle((int)plot.Right - P(70), ty, P(70), P(15)), Theme.Faint, right: true);
        // The two lines named, between the dates.
        float mid = plot.X + plot.Width / 2;
        foreach (var (text, color, at) in new[] { ("piyasa", Theme.Gold, mid - P(74)), ("en ucuz", Theme.Green, mid + P(6)) })
        {
            using var pen = new Pen(color, 2f * K) { DashStyle = color == Theme.Green ? DashStyle.Dash : DashStyle.Solid };
            g.DrawLine(pen, at, ty + P(8), at + P(14), ty + P(8));
            Cells.Line(g, text, small, new Rectangle((int)at + P(18), ty, P(56), P(15)), Theme.Muted);
        }
    }
}
