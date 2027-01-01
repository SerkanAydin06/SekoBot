using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>
/// The side panel's item search: over the panel's own place, a box to type in; under it who sells it, the cheapest first,
/// with the market price; the one chosen can be walked to, put among the wanted ones or looked at in the market window.
/// </summary>
internal sealed class ItemSearchForm : Form
{
    /// <param name="Where">Where the character stands on the market's map (null: not there).</param>
    /// <param name="Bag">How many of an item the character carries.</param>
    internal sealed record Source(MarketBook? Book, IReadOnlyDictionary<string, ItemStats> Stats, Vec3? Where, Func<int, int> Bag, string Note);

    private readonly Func<Source> _source;
    private readonly TextBox _box = new() { BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Text, Font = new Font("Segoe UI", 11f) };
    private readonly ProTable _list;
    private readonly ProButton _go = new() { Text = "Dükkâna götür", Kind = ButtonKind.Gold }, _want = new() { Text = "Arananlara ekle", Kind = ButtonKind.Ghost },
        _open = new() { Text = "Pazarda aç", Kind = ButtonKind.Quiet };
    private readonly System.Windows.Forms.Timer _late = new() { Interval = 120 };
    private Source? _now;
    private ItemSearch? _search;
    private List<MarketListing> _found = [];
    private int _all;
    private bool _closing;
    private string _told = "";
    private static string _last = "";
    private float K => DeviceDpi / 96f;

    /// <summary>The buttons under the list, for the sale chosen; each gives a line to show.</summary>
    public Func<MarketListing, string>? GoThere { get; set; }
    public Func<MarketListing, string>? WantIt { get; set; }
    public Action<MarketListing>? OpenIt { get; set; }

    public ItemSearchForm(Func<Source> source)
    {
        _source = source;
        Text = "PARDUS · Eşya ara";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        TopMost = true;
        BackColor = Theme.Surface;
        AutoScaleMode = AutoScaleMode.None;
        _list = new ProTable
        {
            Header = false, RowUnits = 48, TabStop = false, Font = new Font("Segoe UI", 9f), EmptyIcon = "search",
            EmptyTitle = "Pazarda eşya ara", EmptyText = Hint, Cell = DrawCell, Tip = (row, _) => row < _found.Count ? TipOf(_found[row]) : null,
        };
        _list.SetColumns(new("", 190, Flex: true), new("", 104, Right: true));
        _list.Picked += _ => { _told = ""; Buttons(); _box.Focus(); };
        _list.Opened += _ => Act(OpenChosen);
        _list.ItemOf = row => row < _found.Count ? (_found[row].Name, _found[row].Bonuses) : null;
        Controls.AddRange([_box, _list, _go, _want, _open]);
        _box.Text = _last;
        _box.SelectAll();
        _box.TextChanged += (_, _) => { _late.Stop(); _late.Start(); };
        _late.Tick += (_, _) => { _late.Stop(); Background.Step("Eşya arama", Search); };
        _go.Click += (_, _) => Act(() => Tell(GoThere, shut: true));
        _want.Click += (_, _) => Act(() => Tell(WantIt, shut: false));
        _open.Click += (_, _) => Act(OpenChosen);
        Deactivate += (_, _) => Shut();
        FormClosed += (_, _) => _late.Dispose();
    }

    private const string Hint = "Adını yaz: \"dolunay +8\", \"kutsama\".\nEfsunuyla: \"küpe max hp\".\nFiyat sınırı: \"inci <5m\".";

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ClassStyle |= 0x00020000; // a shadow under it
            return p;
        }
    }

    /// <summary>Over the side panel, the market's list read meanwhile.</summary>
    public void ShowOver(Form panel)
    {
        int most = (int)(620 * panel.DeviceDpi / 96f);
        Bounds = new Rectangle(panel.Left, panel.Top, panel.Width, Math.Min(panel.Height, Math.Max(most, panel.Height * 3 / 4)));
        Buttons();
        Show();
        Activate();
        _box.Focus();
        Task.Run(() =>
        {
            var source = _source();
            return (source, new ItemSearch(source.Book?.AllListings() ?? []));
        }).ContinueWith(task =>
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            BeginInvoke(() =>
            {
                if (task.IsCompletedSuccessfully)
                    Use(task.Result.source, task.Result.Item2);
                else
                    _told = "Pazar listesi okunamadı.";
                Invalidate();
            });
        }, TaskScheduler.Default);
    }

    internal void Use(Source source, ItemSearch search)
    {
        (_now, _search) = (source, search);
        Search();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_list == null)
            return;
        int pad = (int)(12 * K), head = Head, foot = (int)(36 * K), sum = Sum;
        _box.Bounds = new Rectangle((int)(40 * K), (head - _box.PreferredHeight) / 2, Math.Max(10, Width - (int)(84 * K)), _box.PreferredHeight);
        int bottom = Height - pad - 2 * foot - (int)(6 * K);
        _list.Bounds = new Rectangle((int)(6 * K), head + sum, Width - (int)(12 * K), Math.Max(10, bottom - head - sum - (int)(26 * K)));
        int w = Width - 2 * pad, half = (w - (int)(6 * K)) / 2;
        _go.Bounds = new Rectangle(pad, bottom, w, foot);
        _want.Bounds = new Rectangle(pad, bottom + foot + (int)(6 * K), half, foot);
        _open.Bounds = new Rectangle(pad + w - half, _want.Top, half, foot);
    }

    private int Head => (int)(46 * K);
    /// <summary>The strip under the box: the item's market price and what we carry.</summary>
    private int Sum => (int)(48 * K);

    private MarketListing? Chosen => _list.Selected is >= 0 and var row && row < _found.Count ? _found[row] : null;

    private void Search()
    {
        _last = _box.Text;
        (_found, _all) = _search?.Find(_box.Text) ?? ([], 0);
        bool typed = _box.Text.Trim().Length > 0;
        _list.EmptyTitle = _search == null ? "Pazar listesi okunuyor…" : _search.Count == 0 ? "Pazar listesi boş" : typed ? "Satan yok" : "Pazarda eşya ara";
        _list.EmptyText = _search is { Count: 0 } ? "Önce pazar haritasında tarama ya da takip çalışmalı." : typed && _search != null ? "Okunan dükkânlarda bu eşya yok.\nAranana eklemek için Pazar penceresini kullan." : Hint;
        _told = "";
        _list.SetCount(_found.Count, _found.Count > 0 ? 0 : -1, toTop: true);
        Buttons();
        Invalidate();
    }

    private void Buttons()
    {
        bool there = _now?.Where != null;
        _go.Visible = _want.Visible = _open.Visible = Chosen != null;
        _go.Enabled = there;
        _go.Kind = there ? ButtonKind.Gold : ButtonKind.Quiet;
        _go.Text = there ? "Dükkâna götür" : "Götürmek için pazar haritasında ol";
        Invalidate();
    }

    private void Tell(Func<MarketListing, string>? what, bool shut)
    {
        if (Chosen is not { } sale || what == null)
            return;
        _told = what(sale);
        Invalidate();
        if (shut)
            Shut();
    }

    private void OpenChosen()
    {
        if (Chosen is not { } sale || OpenIt is not { } open)
            return;
        Shut();
        open(sale);
    }

    private static void Act(Action what) => Background.Step("Eşya arama", what);

    private void Shut()
    {
        if (_closing)
            return;
        _closing = true;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
                Shut();
                return true;
            case Keys.Enter:
                Act(OpenChosen);
                return true;
            case Keys.Down or Keys.Up or Keys.PageDown or Keys.PageUp when _found.Count > 0:
                int step = keyData switch { Keys.Down => 1, Keys.Up => -1, Keys.PageDown => 6, _ => -6 };
                _list.Choose(Math.Clamp(_list.Selected + step, 0, _found.Count - 1));
                Buttons();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private ItemStats? StatsOf(MarketListing sale) => _now?.Stats.GetValueOrDefault(MarketPrice.Key(sale.Name, sale.Bonuses));

    private string Away(MarketListing sale) => _now?.Where is Vec3 at && (sale.X != 0 || sale.Y != 0)
        ? $"{new Vec3(sale.X, sale.Y, at.Z).DistanceXY(at) / 100:0} m" : "";

    private string TipOf(MarketListing sale) =>
        $"{sale.Name}{(sale.Bonuses.Length > 0 ? $"\n{sale.Bonuses}" : "")}\n{sale.Owner} (Sv {sale.Level}) · {MarketForm.Ago(sale.Seen)} okundu";

    private void DrawCell(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _found.Count)
            return;
        var sale = _found[row];
        using var name = new Font("Segoe UI", 9f, FontStyle.Bold);
        using var small = new Font("Segoe UI", 8f);
        if (column == 0)
        {
            int icon = r.Height - (int)(14 * K);
            Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + 7 * K + 0.5f, icon, icon), sale.Name, sale.Vnum, sale.Bonuses.Length > 0);
            r = new Rectangle(r.X + icon + (int)(8 * K), r.Y, Math.Max(1, r.Width - icon - (int)(8 * K)), r.Height);
            string where = string.Join(" · ", new[] { sale.Owner, Away(sale), MarketForm.Ago(sale.Seen) }.Where(t => t.Length > 0));
            Cells.Two(g, r, sale.Name, name, Theme.Text, sale.Bonuses.Length > 0 ? sale.Bonuses : where, small, sale.Bonuses.Length > 0 ? Color.FromArgb(184, 166, 240) : Theme.Muted);
            return;
        }
        double usual = StatsOf(sale) is { Sure: true, Average: > 0 } stats ? stats.Average : 0;
        double off = usual > 0 ? 1 - sale.UnitPrice / usual : 0;
        string under = off >= 0.1 ? $"%{off * 100:0} ucuz" : sale.Count > 1 ? $"{sale.Count:N0} adet" : sale.Bonuses.Length > 0 ? sale.Owner : "";
        Cells.Two(g, r, MarketBoard.Short(sale.UnitPrice), name, off >= 0.1 ? Theme.Green : Theme.GoldLight, under, small, off >= 0.1 ? Theme.Green : Theme.Faint, right: true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int head = Head, pad = (int)(12 * K);
        Icons.Draw(g, "search", new RectangleF(14 * K, (head - 16 * K) / 2, 16 * K, 16 * K), Theme.GoldLight, 1.8f * K);
        using var small = new Font("Segoe UI", 8f);
        using var bold = new Font("Segoe UI", 9f, FontStyle.Bold);
        const TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        const TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, "Esc", small, new Rectangle(Width - (int)(48 * K), 0, (int)(36 * K), head), Theme.Faint, right);
        using var line = new Pen(Theme.Border);
        g.DrawLine(line, 0, head, Width, head);
        var top = new Rectangle(pad, head + (int)(6 * K), Width - 2 * pad, (int)(18 * K));
        var under = top with { Y = top.Bottom + (int)(1 * K) };
        if (Chosen is { } sale)
        {
            var stats = StatsOf(sale);
            string usual = stats is { Sure: true, Average: > 0 } ? $"piyasa {MarketBoard.Short(stats.Average)}" : "piyasa fiyatı belirsiz";
            int w = TextRenderer.MeasureText(g, usual, bold).Width;
            TextRenderer.DrawText(g, usual, bold, top, Theme.GoldLight, right);
            TextRenderer.DrawText(g, sale.Name, bold, top with { Width = Math.Max(1, top.Width - w - (int)(6 * K)) }, Theme.Text, left);
            int bag = _now?.Bag(sale.Vnum) ?? 0;
            string rest = string.Join(" · ", new[] { stats is { } s ? $"{s.Shops} satıcı" : "", stats is { Min: > 0 } low ? $"en ucuz {MarketBoard.Short(low.Min)}" : "",
                bag > 0 ? $"çantanda {bag:N0} adet" : "" }.Where(t => t.Length > 0));
            TextRenderer.DrawText(g, rest, small, under, Theme.Muted, left);
        }
        else
            TextRenderer.DrawText(g, _now?.Note ?? "", small, top, Theme.Muted, left);
        string foot = _told.Length > 0 ? _told : _all > _found.Count ? $"{_all:N0} satış var, en ucuz {_found.Count} tanesi" : _found.Count > 0 ? $"{_found.Count} satış" : "";
        TextRenderer.DrawText(g, foot, small, new Rectangle(pad, _list.Bottom, Width - 2 * pad, (int)(24 * K)), _told.Length > 0 ? Theme.Green : Theme.Faint, left);
        using var edge = new Pen(Tones.Soft(Theme.Gold, 110));
        g.SmoothingMode = SmoothingMode.None;
        g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
    }
}
