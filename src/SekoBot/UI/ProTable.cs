using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// A long list drawn by hand (the market window): rows as cards of a table — the cells are painted by the owner, two lines
/// each when it likes — with a header to sort by, a chosen row, the wheel, the keys and a thin scroll bar to drag. Only the
/// rows in view are drawn, so tens of thousands cost nothing. Columns that don't fit are left out (the least needed first).
/// </summary>
internal sealed class ProTable : Drawn
{
    /// <param name="Width">At 96 dpi; the flexible column: at least this.</param>
    /// <param name="Drop">Left out when the list is narrow: the highest first; 0: never.</param>
    public sealed record Column(string Title, float Width, bool Right = false, bool Flex = false, int Drop = 0, bool Sorts = true);

    private readonly VScrollless _bar = new();
    private Column[] _columns = [];
    private int _count, _selected = -1, _over = -1, _overHead = -1, _overColumn = -1;
    private float _offset, _dragFrom, _dragOffset;
    private bool _dragging;
    private sealed class VScrollless { public RectangleF Thumb; }

    public ProTable()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Font = new Font("Segoe UI", 9.5f);
    }

    /// <summary>Row height at 96 dpi.</summary>
    public float RowUnits { get; set; } = 46;
    public bool Header { get; set; } = true;
    /// <summary>Shown in the middle when there are no rows.</summary>
    public string EmptyIcon { get; set; } = "cart";
    public string EmptyTitle { get => _emptyTitle; set { _emptyTitle = value; Invalidate(); } }
    private string _emptyTitle = "";
    public string EmptyText { get => _emptyText; set { _emptyText = value; Invalidate(); } }
    private string _emptyText = "";

    /// <summary>Paints a cell: row, column, its place.</summary>
    public Action<Graphics, int, int, Rectangle>? Cell { get; set; }
    /// <summary>A strip of this colour at the row's left edge (null: none).</summary>
    public Func<int, Color?>? Mark { get; set; }
    /// <summary>The tip of a cell (null: none).</summary>
    public Func<int, int, string?>? Tip { get; set; }
    /// <summary>Columns whose cells are buttons (a click there doesn't choose the row).</summary>
    public HashSet<int> Buttons { get; } = [];
    public event Action<int>? Picked;
    public event Action<int>? Opened;
    /// <summary>The item a row is about: its card opens with the right button (<see cref="ItemCard"/>).</summary>
    public Func<int, (string Name, string Bonuses)?>? ItemOf { get; set; }
    public event Action<int, int>? ButtonClicked;
    public event Action<int>? HeaderClicked;

    /// <summary>The column the list is ordered by (-1: none) and whether from the highest down.</summary>
    public (int Column, bool Down) Sort { get => _sort; set { _sort = value; Invalidate(); } }
    private (int Column, bool Down) _sort = (-1, false);

    private readonly ProTip _tip = new() { InitialDelay = 450, ReshowDelay = 100 };

    public void SetColumns(params Column[] columns)
    {
        _columns = columns;
        Invalidate();
    }

    public int Selected => _selected;
    /// <summary>The row and column under the mouse (-1: none), for buttons lit under it.</summary>
    public (int Row, int Column) Over => (_over, _overColumn);

    /// <summary>The number of rows; the place in the list stays unless <paramref name="toTop"/>.</summary>
    public void SetCount(int count, int selected = -1, bool toTop = false)
    {
        _count = count;
        _selected = selected < count ? selected : -1;
        _over = -1;
        _offset = toTop ? 0 : Math.Clamp(_offset, 0, Most);
        Invalidate();
    }

    public void Choose(int row, bool show = true)
    {
        if (row < 0 || row >= _count)
            return;
        _selected = row;
        if (show)
            Reveal(row);
        Invalidate();
        Picked?.Invoke(row);
    }

    /// <summary>The rows grow with the font (in the main window, whose zoom changes its controls' fonts).</summary>
    public bool FollowFont { get; init; }
    private float K => DeviceDpi / 96f * (FollowFont ? Font.Size / 9.5f : 1);
    private float RowH => MathF.Round(RowUnits * K);
    private int HeadH => Header ? (int)(30 * K) : 0;
    private float View => Math.Max(1, Height - HeadH - 2);
    private float Most => Math.Max(0, _count * RowH - View);
    private int BarW => (int)(12 * K);

    private void Reveal(int row)
    {
        float top = row * RowH;
        if (top < _offset || View < RowH)
            _offset = top;
        else if (top + RowH > _offset + View)
            _offset = Math.Min(Most, top + RowH - View);
    }

    /// <summary>The columns shown and where (index, x, width).</summary>
    private List<(int Index, int X, int Width)> Places()
    {
        float room = Width - BarW - 8 * K;
        var shown = _columns.Select((c, i) => (c, i)).ToList();
        while (shown.Sum(x => x.c.Width * K) > room && shown.Where(x => x.c.Drop > 0).OrderByDescending(x => x.c.Drop).FirstOrDefault() is { c: not null } least)
            shown.Remove(least);
        float extra = room - shown.Sum(x => x.c.Width * K);
        // The room left over: most of it to the flexible column, a little to each of the others (a wide window).
        float flex = extra > 0 ? extra * 0.62f : extra, rest = extra - flex;
        float fixedSum = Math.Max(1, shown.Where(x => !x.c.Flex).Sum(x => x.c.Width));
        bool onlyFlex = shown.All(x => x.c.Flex);
        var places = new List<(int, int, int)>();
        float at = 6 * K;
        foreach (var (c, i) in shown)
        {
            bool button = Buttons.Contains(i);
            float w = c.Width * K + (c.Flex ? (onlyFlex ? extra : flex) : button ? 0 : rest * c.Width / fixedSum);
            places.Add((i, (int)at, (int)w));
            at += w;
        }
        return places;
    }

    private int RowAt(int y) => y < HeadH || y >= Height - 1 ? -1 : (int)((y - HeadH + _offset) / RowH) is var r && r < _count ? r : -1;

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End or Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int page = Math.Max(1, (int)(View / RowH) - 1);
        int? to = e.KeyCode switch
        {
            Keys.Up => _selected - 1, Keys.Down => _selected + 1, Keys.PageUp => _selected - page, Keys.PageDown => _selected + page,
            Keys.Home => 0, Keys.End => _count - 1, _ => null,
        };
        if (to is int row && _count > 0)
        {
            Choose(Math.Clamp(row, 0, _count - 1));
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && _selected >= 0)
            Opened?.Invoke(_selected);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        ScrollTo(_offset - e.Delta / 120f * RowH * 3);
        Track(e.Location);
    }

    private void ScrollTo(float offset)
    {
        offset = Math.Clamp(offset, 0, Most);
        if (Math.Abs(offset - _offset) < 0.5f)
            return;
        _offset = offset;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _offset = Math.Clamp(_offset, 0, Most);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Right && e.X < Width - BarW && RowAt(e.Y) is >= 0 and var asked && ItemOf?.Invoke(asked) is { } item)
            ItemCard.Open(item.Name, item.Bonuses, FindForm()?.TopMost == true);
        if (e.Button != MouseButtons.Left)
            return;
        if (Most > 0 && e.X >= Width - BarW && e.Y > HeadH)
        {
            if (!_bar.Thumb.Contains(_bar.Thumb.X + 1, e.Y))
                ScrollTo((e.Y - HeadH - _bar.Thumb.Height / 2) / Math.Max(1, View - _bar.Thumb.Height) * Most);
            (_dragging, _dragFrom, _dragOffset) = (true, e.Y, _offset);
            return;
        }
        int column = ColumnAt(e.X);
        if (e.Y < HeadH)
        {
            if (column >= 0 && _columns[column].Sorts)
                HeaderClicked?.Invoke(column);
            return;
        }
        int row = RowAt(e.Y);
        if (row < 0)
            return;
        if (Buttons.Contains(column))
            ButtonClicked?.Invoke(row, column);
        else
            Choose(row);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.X < Width - BarW && RowAt(e.Y) is >= 0 and var row && !Buttons.Contains(ColumnAt(e.X)))
            if (Opened != null)
                Opened(row);
            else if (ItemOf?.Invoke(row) is { } item)
                ItemCard.Open(item.Name, item.Bonuses, FindForm()?.TopMost == true);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            ScrollTo(_dragOffset + (e.Y - _dragFrom) / Math.Max(1, View - _bar.Thumb.Height) * Most);
            return;
        }
        Track(e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        (_over, _overHead, _overColumn) = (-1, -1, -1);
        Invalidate();
    }

    private int ColumnAt(int x) => Places().Where(p => x >= p.X && x < p.X + p.Width).Select(p => p.Index).DefaultIfEmpty(-1).First();

    private void Track(Point at)
    {
        int column = at.X < Width - BarW ? ColumnAt(at.X) : -1;
        int head = at.Y < HeadH && column >= 0 && _columns[column].Sorts ? column : -1;
        int row = at.X < Width - BarW ? RowAt(at.Y) : -1;
        if ((row, head, column) == (_over, _overHead, _overColumn))
            return;
        (_over, _overHead, _overColumn) = (row, head, column);
        Cursor = head >= 0 || row >= 0 ? Cursors.Hand : Cursors.Default;
        string tip = row >= 0 && column >= 0 ? Tip?.Invoke(row, column) ?? "" : "";
        if (row >= 0 && column == 0 && ItemOf?.Invoke(row) != null)
            tip += (tip.Length > 0 ? "\n" : "") + (Opened == null ? "Çift tık ya da sağ tık: eşya kartı" : "Sağ tık: eşya kartı");
        if (_tip.GetToolTip(this) != tip)
            _tip.SetToolTip(this, tip);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _tip.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var places = Places();
        if (Header)
        {
            using var head = Sized(0.84f, FontStyle.Bold);
            foreach (var (i, x, w) in places)
            {
                var c = _columns[i];
                bool on = _sort.Column == i;
                var color = on ? Theme.GoldLight : _overHead == i ? Theme.Text : Theme.Muted;
                int arrow = on ? (int)(12 * K) : 0;
                var r = new Rectangle(x + (int)(8 * K), 0, w - (int)(16 * K), HeadH);
                int tw = Math.Min(r.Width - arrow, TextRenderer.MeasureText(g, c.Title, head, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width);
                int tx = c.Right ? r.Right - tw - arrow : r.X;
                TextRenderer.DrawText(g, c.Title, head, new Rectangle(tx, 0, tw + 2, HeadH), color, LeftMid | TextFormatFlags.NoPadding);
                if (on)
                {
                    float ax = tx + tw + 7 * K, ay = HeadH / 2f, s = 3 * K, d = _sort.Down ? 1 : -1;
                    using var pen = new Pen(Theme.Gold, 1.5f * K) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawLines(pen, [new PointF(ax - s, ay - d * s / 2), new PointF(ax, ay + d * s / 2), new PointF(ax + s, ay - d * s / 2)]);
                }
            }
            using var line = new Pen(Theme.BorderStrong);
            g.DrawLine(line, 0, HeadH - 1, Width, HeadH - 1);
        }
        if (_count == 0)
        {
            DrawEmpty(g);
            return;
        }
        var state = g.Save();
        g.SetClip(new Rectangle(0, HeadH, Width, Height - HeadH));
        int first = (int)(_offset / RowH);
        using var rule = new Pen(Color.FromArgb(150, Theme.Border));
        for (int row = first; row < _count; row++)
        {
            float y = HeadH + row * RowH - _offset;
            if (y >= Height)
                break;
            var r = new RectangleF(1, y + 1, Width - BarW - 2, RowH - 2);
            bool chosen = row == _selected, over = row == _over;
            if (chosen || over)
            {
                using var path = Theme.RoundRect(r, 7 * K);
                if (chosen)
                {
                    using var fill = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y, r.Width + 2, r.Height), Color.FromArgb(46, Theme.Gold), Color.FromArgb(14, Theme.Gold), 0f);
                    g.FillPath(fill, path);
                    using var pen = new Pen(Color.FromArgb(110, Theme.Gold));
                    g.DrawPath(pen, path);
                }
                else
                {
                    using var fill = new SolidBrush(Color.FromArgb(14, 255, 255, 255));
                    g.FillPath(fill, path);
                }
            }
            else
                g.DrawLine(rule, r.X + 6 * K, y + RowH - 0.5f, r.Right - 6 * K, y + RowH - 0.5f);
            if (Mark?.Invoke(row) is { } mark)
            {
                using var bar = Theme.RoundRect(new RectangleF(r.X + 1, y + RowH * 0.24f, 3 * K, RowH * 0.52f), 1.5f * K);
                using var fill = new SolidBrush(mark);
                g.FillPath(fill, bar);
            }
            foreach (var (i, x, w) in places)
                Cell?.Invoke(g, row, i, new Rectangle(x + (int)(8 * K), (int)y, w - (int)(16 * K), (int)RowH));
        }
        g.Restore(state);
        if (Most > 0)
        {
            float h = Math.Max(28 * K, View * View / (_count * RowH)), at = HeadH + 2 + (View - h - 2) * _offset / Most;
            _bar.Thumb = new RectangleF(Width - BarW + 4 * K, at, 5 * K, h);
            using var path = Theme.RoundRect(_bar.Thumb, 2.5f * K);
            using var fill = new SolidBrush(_dragging ? Theme.Gold : Color.FromArgb(62, 74, 100));
            g.FillPath(fill, path);
        }
    }

    private void DrawEmpty(Graphics g)
    {
        if (_emptyTitle.Length == 0 && _emptyText.Length == 0)
            return;
        using var bold = Sized(1.15f, FontStyle.Bold);
        using var small = Sized(0.95f);
        int w = Math.Min(Width - (int)(24 * K), (int)(460 * K)), x = (Width - w) / 2;
        int textH = TextRenderer.MeasureText(_emptyText, small, new Size(w, 1000), TextFormatFlags.WordBreak).Height;
        float icon = 40 * K, total = icon + 12 * K + bold.Height + 6 * K + textH;
        bool withIcon = Height - HeadH > total + 8 * K;
        if (!withIcon)
            total -= icon + 12 * K;
        float y = HeadH + Math.Max(0, (Height - HeadH - total) / 2);
        if (withIcon)
        {
            Icons.Draw(g, EmptyIcon, new RectangleF((Width - icon) / 2, y, icon, icon), Color.FromArgb(72, 84, 108), 1.5f);
            y += icon + 12 * K;
        }
        TextRenderer.DrawText(g, _emptyTitle, bold, new Rectangle(x, (int)y, w, bold.Height + 2), Theme.Text, CenterMid);
        TextRenderer.DrawText(g, _emptyText, small, new Rectangle(x, (int)(y + bold.Height + 6 * K), w, textH + 4), Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }
}

/// <summary>The cells' parts: two lines of text, coloured pills, item pictures.</summary>
internal static class Cells
{
    private const TextFormatFlags Base = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

    public static void Line(Graphics g, string text, Font font, Rectangle r, Color color, bool right = false) =>
        TextRenderer.DrawText(g, text, font, r, color, Base | (right ? TextFormatFlags.Right : TextFormatFlags.Left));

    /// <summary>Two lines in the middle of the cell (an empty second: the first alone).</summary>
    public static void Two(Graphics g, Rectangle r, string top, Font topFont, Color topColor, string bottom, Font bottomFont, Color bottomColor, bool right = false)
    {
        if (bottom.Length == 0)
        {
            Line(g, top, topFont, r, topColor, right);
            return;
        }
        int h1 = topFont.Height, h2 = bottomFont.Height, y = r.Y + (r.Height - h1 - h2) / 2;
        Line(g, top, topFont, new Rectangle(r.X, y, r.Width, h1), topColor, right);
        Line(g, bottom, bottomFont, new Rectangle(r.X, y + h1, r.Width, h2), bottomColor, right);
    }

    /// <summary>A rounded tag; gives its width.</summary>
    public static int Pill(Graphics g, string text, Font font, Rectangle r, Color color, bool right = false)
    {
        int w = Math.Min(r.Width, TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + (int)(font.Height * 0.95f));
        int h = (int)(font.Height * 1.4f);
        var box = new Rectangle(right ? r.Right - w : r.X, r.Y + (r.Height - h) / 2, w, h);
        using (var path = Theme.RoundRect(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), h / 2f))
        {
            using var fill = new SolidBrush(Color.FromArgb(34, color));
            g.FillPath(fill, path);
            using var pen = new Pen(Color.FromArgb(80, color));
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, text, font, box, color, Base | TextFormatFlags.HorizontalCenter);
        return w;
    }

    /// <summary>A small line of prices, oldest first; its colour tells where it went (green cheaper, red dearer).</summary>
    public static void Curve(Graphics g, RectangleF r, IReadOnlyList<double>? prices, float width)
    {
        if (prices is not { Count: >= 2 })
            return;
        double low = prices.Min(), high = prices.Max(), way = prices[0] > 0 ? prices[^1] / prices[0] - 1 : 0;
        // Hardly moved: a flat line, not every yang of it blown up.
        if (high - low < high * 0.1)
            (low, high) = ((low + high) / 2 - high * 0.05 - 1, (low + high) / 2 + high * 0.05 + 1);
        var tone = way < -0.02 ? Theme.Green : way > 0.02 ? Theme.Red : Theme.Muted;
        var points = prices.Select((v, i) => new PointF(r.X + i * (r.Width - 2 * width) / (prices.Count - 1), (float)(r.Bottom - (v - low) / (high - low) * r.Height))).ToArray();
        var smooth = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Color.FromArgb(210, tone), width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLines(pen, points);
        using (var dot = new SolidBrush(tone))
            g.FillEllipse(dot, points[^1].X - 1.5f * width, points[^1].Y - 1.5f * width, 3 * width, 3 * width);
        g.SmoothingMode = smooth;
    }

    /// <summary>The item's picture in a small list line (no slot around it), or a faint sign for its kind.</summary>
    public static void Small(Graphics g, RectangleF r, string name)
    {
        if (ItemArt.Picture(name) is { } picture)
        {
            float k = Math.Min(r.Width / picture.Width, r.Height / picture.Height), w = picture.Width * k, h = picture.Height * k;
            var mode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(picture, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            g.InterpolationMode = mode;
            return;
        }
        float s = r.Height * 0.66f;
        Icons.Draw(g, ItemArt.Sign(name, 0), new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s), Theme.Faint, 1.4f);
    }

    /// <summary>A dark slot with the item's picture, or a sign for its kind when no picture of it is kept.</summary>
    public static void Item(Graphics g, RectangleF r, string name, int vnum, bool bonused)
    {
        using var path = Theme.RoundRect(r, r.Height * 0.2f);
        using (var fill = new SolidBrush(Theme.Inset))
            g.FillPath(fill, path);
        if (ItemArt.Picture(name) is { } picture)
        {
            float k = Math.Min((r.Width - 6) / picture.Width, (r.Height - 6) / picture.Height), w = picture.Width * k, h = picture.Height * k;
            var mode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(picture, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            g.InterpolationMode = mode;
        }
        else
        {
            float s = r.Height * 0.54f;
            Icons.Draw(g, ItemArt.Sign(name, vnum), new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s), bonused ? Color.FromArgb(200, Theme.Violet) : Color.FromArgb(120, 134, 162), 1.7f);
        }
        using var pen = new Pen(bonused ? Color.FromArgb(130, Theme.Violet) : Theme.BorderStrong);
        g.DrawPath(pen, path);
    }
}

/// <summary>The pictures of items kept on the disk (out of the shops, or cut out of the inventory), and a sign for the others.</summary>
internal static class ItemArt
{
    private static readonly Dictionary<string, (Bitmap? Picture, DateTime Look)> Cache = [];

    /// <summary>The picture collected from the shops (<see cref="Bot.ItemPictures"/>), else the one cut out of the bag;
    /// looked for again now and then: they are still being collected.</summary>
    public static Bitmap? Picture(string name)
    {
        string plain = Bot.ItemPictures.FileOf(name);
        if (plain.Length == 0)
            return null;
        var now = DateTime.Now;
        if (Cache.TryGetValue(plain, out var kept) && now < kept.Look)
            return kept.Picture;
        Bitmap? picture = kept.Picture;
        string root = Config.ProfileStore.Directory;
        string? file = Bot.ItemPictures.Find(Path.Combine(root, Bot.ItemPictures.FolderName), name);
        if (file == null && File.Exists(Path.Combine(root, "gorunum-esya-gorselleri", plain + ".png")))
            file = Path.Combine(root, "gorunum-esya-gorselleri", plain + ".png");
        try
        {
            if (file != null)
            {
                using var stream = new MemoryStream(File.ReadAllBytes(file));
                using var read = new Bitmap(stream);
                picture = new Bitmap(read);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
        Cache[plain] = (picture, now + (picture == null ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(15)));
        return picture;
    }

    /// <summary>The icon standing for the item's kind.</summary>
    public static string Sign(string name, int vnum)
    {
        string kind = Memory.ItemBook.Get(vnum)?.SubType ?? "";
        if (kind.StartsWith("WEAPON", StringComparison.Ordinal))
            return "sword";
        if (kind is "ARMOR_WRIST" or "ARMOR_NECK" or "ARMOR_EAR")
            return "ring";
        if (kind.StartsWith("ARMOR", StringComparison.Ordinal) || kind.StartsWith("COSTUME", StringComparison.Ordinal))
            return "shield";
        bool Has(params string[] words) => words.Any(w => name.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        return Has("kitab", "kitap", "parşömen", "tavsiye", "kağıd") ? "book"
             : Has("iksir", "şurub", "özüt", "suyu", "çiy", "punç") ? "flask"
             : Has("taş", "inci", "elmas", "kristal", "yakut", "cevher") ? "gem"
             : Has("sandı", "kutu", "kese") ? "box"
             : Has("kılıç", "balta", "bıçak", "mızrak", "yay", "yelpaze") ? "sword"
             : Has("zırh", "kalkan", "kask", "ayakkabı") ? "shield"
             : Has("yüzük", "kolye", "küpe", "bilezik") ? "ring"
             : "bag";
    }
}
