using System.Drawing.Drawing2D;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// Bars over time, each split by character (the same colour for a character in every view): a thin baseline, three quiet grid
/// lines, the legend on top, and the numbers of the bar under the mouse in a small box.
/// </summary>
internal sealed class GrowthChart : Drawn
{
    /// <summary>The characters' colours on the dark surface, in fixed order (checked for colour-blind eyes); more characters
    /// than these go together as "Diğer".</summary>
    public static readonly Color[] Colors =
    [
        Color.FromArgb(0x33, 0x8C, 0xED), Color.FromArgb(0xE7, 0x66, 0x24), Color.FromArgb(0x00, 0xA8, 0x88), Color.FromArgb(0xD2, 0x8E, 0x05),
        Color.FromArgb(0xE2, 0x4D, 0x8B), Color.FromArgb(0x0A, 0xAC, 0x23), Color.FromArgb(0x98, 0x87, 0xEF), Color.FromArgb(0xEB, 0x62, 0x63),
    ];
    /// <summary>
    /// Who gets a colour: those who played last, by name; the rest after them. By name alone characters that hadn't played for
    /// weeks held the colours, and the one who earned most today was "Diğer".
    /// </summary>
    internal static List<string> Order(IReadOnlyDictionary<string, Growth> all)
    {
        var playing = all.Select(a => (a.Key, Hours: a.Value.Hours.Where(h => h.Farm + h.Other > 0).ToList())).Where(a => a.Hours.Count > 0)
            .OrderByDescending(a => a.Hours.Max(h => h.At.Date)).ThenByDescending(a => a.Hours.Sum(h => h.Farm + h.Other))
            .Take(Colors.Length).Select(a => a.Key).ToHashSet();
        return [.. all.Keys.OrderBy(n => !playing.Contains(n)).ThenBy(n => n, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static readonly Color OthersColor = Color.FromArgb(120, 130, 148);

    /// <param name="Notes">A word beside a bar's number in the box ("+%60"); null: none.</param>
    internal sealed record Series(string Name, Color Color, double[] Values, string?[]? Notes = null)
    {
        public string Called(int i) => Notes?[i] is { } note ? $"{Name}  ·  {note}" : Name;
    }

    private string[] _labels = [], _titles = [];
    private Series[] _series = [];
    private Func<double, string> _format = v => v.ToString("N0");
    private int _over = -1, _now = -1;
    private string _empty = "";
    /// <summary>Things counted: no grid line between two whole numbers.</summary>
    private bool _whole;
    /// <summary>A few letters over a bar; null: none.</summary>
    private string?[]? _marks;

    /// <param name="labels">Under the bars. <paramref name="titles"/>: the box's first line.</param>
    /// <param name="now">The bar still filling (its label lit), -1: none.</param>
    public void Show(string[] labels, string[] titles, Series[] series, Func<double, string> format, int now, string empty, bool whole = false, string?[]? marks = null)
    {
        _marks = marks;
        (_labels, _titles, _series, _format, _now, _empty, _whole) = (labels, titles, series, format, now, empty, whole);
        if (_over >= labels.Length)
            _over = -1;
        Invalidate();
    }

    /// <summary>Drawn this much bigger (a picture for the phone).</summary>
    public float Zoom { get; init; } = 1;
    private float K => DeviceDpi / 96f * Zoom;
    private Rectangle Plot => Rectangle.FromLTRB((int)(62 * K), (int)(34 * K), Width - (int)(12 * K), Height - (int)(26 * K));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = Plot;
        int over = _labels.Length > 0 && e.X >= p.Left && e.X < p.Right ? Math.Clamp((int)((e.X - p.Left) / ((float)p.Width / _labels.Length)), 0, _labels.Length - 1) : -1;
        if (over != _over)
        {
            _over = over;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = -1; Invalidate(); }

    /// <summary>For a trial's pictures.</summary>
    internal void Point(int bar) { _over = bar; Invalidate(); }

    /// <summary>The next round number of 1, 2, 2,5 or 5 times a power of ten.</summary>
    internal static double Round(double v)
    {
        if (v <= 0)
            return 1;
        double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
        return new[] { 1, 2, 2.5, 5, 10 }.First(m => m * p >= v * 0.9999) * p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (Parent == null)
            g.Clear(BackColor); // on a picture, not in a window
        else
            Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var small = new Font("Segoe UI", 8.25f * Zoom);
        using var bold = new Font("Segoe UI", 8.75f * Zoom, FontStyle.Bold);
        var p = Plot;
        int n = _labels.Length;
        double most = n == 0 ? 0 : Enumerable.Range(0, n).Max(i => _series.Sum(s => s.Values[i]));
        if (p.Width < 40 || p.Height < 30)
            return;
        if (most <= 0)
        {
            Icons.Draw(g, "trend", new RectangleF(Width / 2f - 16 * K, Height / 2f - 36 * K, 32 * K, 32 * K), Theme.Faint, 2f);
            TextRenderer.DrawText(g, _empty, small, new Rectangle(0, Height / 2 + (int)(4 * K), Width, (int)(40 * K)), Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }

        // Legend: only who has something here, as many as there is room for.
        int x = p.Left;
        foreach (var s in _series.Where(s => s.Values.Any(v => v > 0)))
        {
            int w = TextRenderer.MeasureText(g, s.Name, small, Size.Empty, TextFormatFlags.NoPadding).Width;
            if (x + w + 16 * K > p.Right)
                break;
            using (var fill = new SolidBrush(s.Color))
            using (var dot = Theme.RoundRect(new RectangleF(x, 11 * K, 9 * K, 9 * K), 2.5f * K))
                g.FillPath(fill, dot);
            TextRenderer.DrawText(g, s.Name, small, new Rectangle(x + (int)(14 * K), (int)(6 * K), w + 4, (int)(19 * K)), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            x += w + (int)(30 * K);
        }

        double step = Math.Max(Round(most / 3), _whole ? 1 : 0);
        double top = step * Math.Ceiling(most / step - 1e-9);
        using (var grid = new Pen(Color.FromArgb(34, 41, 55)))
            for (double v = step; v <= top * 1.0001; v += step)
            {
                float y = (float)(p.Bottom - p.Height * v / top);
                g.DrawLine(grid, p.Left, y, p.Right, y);
                TextRenderer.DrawText(g, _format(v), small, new Rectangle(0, (int)(y - 10 * K), p.Left - (int)(8 * K), (int)(20 * K)), Theme.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

        float slot = (float)p.Width / n, bar = Math.Min(34 * K, slot * 0.68f);
        if (_over >= 0)
            using (var light = new SolidBrush(Color.FromArgb(14, 255, 255, 255)))
                g.FillRectangle(light, p.Left + _over * slot, p.Top, slot, p.Height);
        int labelW = _labels.Max(l => TextRenderer.MeasureText(g, l, small, Size.Empty, TextFormatFlags.NoPadding).Width) + (int)(10 * K);
        int every = Math.Max(1, (int)Math.Ceiling(labelW / slot));
        for (int i = 0; i < n; i++)
        {
            float cx = p.Left + (i + 0.5f) * slot, y = p.Bottom;
            var parts = _series.Where(s => s.Values[i] > 0).ToList();
            for (int j = 0; j < parts.Count; j++)
            {
                float h = (float)(p.Height * parts[j].Values[i] / top), gap = j > 0 ? 2 : 0;
                if (h - gap < 0.8f)
                {
                    y -= h;
                    continue;
                }
                var r = RectangleF.FromLTRB(cx - bar / 2, y - h, cx + bar / 2, y - gap);
                using var fill = new SolidBrush(_over < 0 || _over == i ? parts[j].Color : Fx.Mix(parts[j].Color, Theme.Surface, 0.35f));
                if (j == parts.Count - 1 && r.Height > 4 && r.Width > 6)
                {
                    using var path = TopRound(r, Math.Min(4 * K, r.Height));
                    g.FillPath(fill, path);
                }
                else
                    g.FillRectangle(fill, r);
                y -= h;
            }
            // Over a bar: the hour's bonus where it was high.
            if (_marks?[i] is { } mark && y - 17 * K >= p.Top - 4 * K && TextRenderer.MeasureText(g, mark, small, Size.Empty, TextFormatFlags.NoPadding).Width <= slot + 2)
                TextRenderer.DrawText(g, mark, small, new Rectangle((int)(cx - slot), (int)(y - 17 * K), (int)(slot * 2), (int)(16 * K)), Theme.GoldLight,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (i % every == 0)
                TextRenderer.DrawText(g, _labels[i], small, new Rectangle((int)(cx - labelW), p.Bottom + (int)(5 * K), labelW * 2, (int)(18 * K)), i == _now ? Theme.GoldLight : Theme.Faint,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }
        using (var line = new Pen(Theme.BorderStrong))
            g.DrawLine(line, p.Left, p.Bottom, p.Right, p.Bottom);
        if (_over >= 0)
            DrawBox(g, _over, p, slot, small, bold);
    }

    private static GraphicsPath TopRound(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        path.CloseFigure();
        return path;
    }

    private void DrawBox(Graphics g, int i, Rectangle p, float slot, Font small, Font bold)
    {
        var parts = _series.Where(s => s.Values[i] > 0).OrderByDescending(s => s.Values[i]).ToList();
        int row = (int)(18 * K), pad = (int)(10 * K);
        int Wide(string t, Font f) => TextRenderer.MeasureText(g, t, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        string total = parts.Count == 0 ? "yok" : _format(parts.Sum(s => s.Values[i]));
        int w = Math.Max(Wide(_titles[i], small) + Wide(total, bold) + (int)(24 * K), parts.Select(s => Wide(s.Called(i), small) + Wide(_format(s.Values[i]), bold) + (int)(44 * K)).DefaultIfEmpty(0).Max()) + 2 * pad;
        int h = row * (1 + parts.Count) + 2 * pad - (int)(4 * K) + (parts.Count > 0 ? (int)(4 * K) : 0);
        float cx = p.Left + (i + 0.5f) * slot;
        int x = cx + slot / 2 + 8 + w < Width ? (int)(cx + slot / 2 + 8) : (int)(cx - slot / 2 - 8 - w);
        var box = new Rectangle(Math.Clamp(x, 2, Math.Max(2, Width - w - 2)), Math.Clamp(p.Top + 4, 2, Math.Max(2, Height - h - 2)), w, h);
        using (var path = Theme.RoundRect(box, 7 * K))
        {
            using var fill = new SolidBrush(Color.FromArgb(246, 22, 27, 37));
            g.FillPath(fill, path);
            using var pen = new Pen(Theme.BorderStrong);
            g.DrawPath(pen, path);
        }
        int y = box.Y + pad - (int)(2 * K), inner = w - 2 * pad;
        TextRenderer.DrawText(g, _titles[i], small, new Rectangle(box.X + pad, y, inner, row), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, total, bold, new Rectangle(box.X + pad, y, inner, row), parts.Count == 0 ? Theme.Muted : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.Right);
        y += row + (int)(4 * K);
        foreach (var s in parts)
        {
            using (var fill = new SolidBrush(s.Color))
            using (var dot = Theme.RoundRect(new RectangleF(box.X + pad, y + (row - 8 * K) / 2, 8 * K, 8 * K), 2 * K))
                g.FillPath(fill, dot);
            TextRenderer.DrawText(g, s.Called(i), small, new Rectangle(box.X + pad + (int)(14 * K), y, inner, row), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, _format(s.Values[i]), bold, new Rectangle(box.X + pad, y, inner, row), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.Right);
            y += row;
        }
    }
}
