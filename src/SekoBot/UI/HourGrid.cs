using System.Drawing.Drawing2D;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// The week as a table of hours: blue where more than usual was earned, orange where less, grey as usual, empty where hardly
/// anything was farmed; each day's and each hour's own mean at the edges, the numbers in a box under the mouse.
/// </summary>
internal sealed class HourGrid : Drawn
{
    private static readonly string[] Names = ["Pazartesi", "Salı", "Çarşamba", "Perşembe", "Cuma", "Cumartesi", "Pazar"];
    internal static readonly Color Good = Color.FromArgb(0x4D, 0xA3, 0xFF), Bad = Color.FromArgb(0xF0, 0x7A, 0x33), Middle = Color.FromArgb(62, 70, 86);
    /// <summary>This far from the usual: the full colour.</summary>
    private const double Full = 0.4;

    private HourTable? _table;
    private Func<double, string> _format = v => v.ToString("N0");
    private string _what = "";
    private (int Day, int Hour) _over = (-1, -1);

    public void Show(HourTable table, Func<double, string> format, string what)
    {
        (_table, _format, _what) = (table, format, what);
        Invalidate();
    }

    /// <summary>For a trial's pictures.</summary>
    internal void Point(int day, int hour) { _over = (day, hour); Invalidate(); }

    private float K => DeviceDpi / 96f;

    // 8 rows (the days, then every day together) and 25 columns (the hours, then the day's mean), a gap before the means.
    private RectangleF Box(int day, int hour)
    {
        float left = 84 * K, top = 30 * K, gap = 6 * K, right = Width - 10 * K, bottom = Height - 24 * K;
        float mean = Math.Max(44 * K, (right - left) / 18), w = (right - left - gap - mean) / 24, h = (bottom - top - gap) / 8;
        return new(hour < 24 ? left + hour * w : right - mean, top + day * h + (day == 7 ? gap : 0), hour < 24 ? w : mean, h);
    }

    private HourTable.Cell? Of(int day, int hour) => _table is not { } t || day == 7 && hour == 24 ? null : day == 7 ? t.ByHour[hour] : hour == 24 ? t.ByDay[day] : t.Cells[day, hour];

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var over = (-1, -1);
        for (int d = 0; d < 8 && over.Item1 < 0; d++)
            for (int h = 0; h < 25; h++)
                if (Box(d, h).Contains(e.Location))
                {
                    over = (d, h);
                    break;
                }
        if (over != _over)
        {
            _over = over;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = (-1, -1); Invalidate(); }

    internal static Color ColorOf(double ratio)
    {
        double far = Math.Clamp((ratio - 1) / Full, -1, 1);
        var to = far >= 0 ? Good : Bad;
        double k = Math.Abs(far);
        return Color.FromArgb((int)(Middle.R + (to.R - Middle.R) * k), (int)(Middle.G + (to.G - Middle.G) * k), (int)(Middle.B + (to.B - Middle.B) * k));
    }

    private static string Change(double ratio) => Math.Abs(ratio - 1) < 0.005 ? "%0" : $"{(ratio > 1 ? "+" : "−")}%{Math.Abs(ratio - 1) * 100:0}";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var small = new Font("Segoe UI", 8.25f);
        using var bold = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        if (_table is not { Farm: > 0 })
        {
            Icons.Draw(g, "clock", new RectangleF(Width / 2f - 16 * K, Height / 2f - 36 * K, 32 * K, 32 * K), Theme.Faint, 2f);
            TextRenderer.DrawText(g, "Son 30 günde yeterli farm kaydı yok.", small, new Rectangle(0, Height / 2 + (int)(4 * K), Width, (int)(24 * K)), Theme.Muted, CenterMid);
            return;
        }
        if (Width < 300 * K || Height < 120 * K)
            return;

        // What the colours say.
        float x = 84 * K, bar = 120 * K;
        var scale = new RectangleF(x + 58 * K, 9 * K, bar, 8 * K);
        TextRenderer.DrawText(g, "daha az", small, new Rectangle((int)x, 2, (int)(54 * K), (int)(22 * K)), Theme.Muted, RightMid);
        for (int i = 0; i < 9; i++)
            using (var part = new SolidBrush(ColorOf(1 + Full * (i - 4) / 4)))
                g.FillRectangle(part, scale.X + i * bar / 9, scale.Y, bar / 9 - 1, scale.Height);
        TextRenderer.DrawText(g, "daha çok kazanılan saat", small, new Rectangle((int)(scale.Right + 6 * K), 2, (int)(150 * K), (int)(22 * K)), Theme.Muted, LeftMid);
        if (_table.Ends() is { } ends && Width >= 760 * K)
        {
            string text = $"En iyi saat {ends.Best:00}:00 ({Change(_table.ByHour[ends.Best].Ratio!.Value)}) · en kötü {ends.Worst:00}:00 ({Change(_table.ByHour[ends.Worst].Ratio!.Value)})";
            TextRenderer.DrawText(g, text, bold, new Rectangle((int)(Width - 390 * K), 2, (int)(380 * K), (int)(22 * K)), Theme.Text, RightMid);
        }

        // The numbers in the cells: all of them or none.
        var one = Box(0, 0);
        bool numbers = one.Height >= 16 * K && one.Width >= TextRenderer.MeasureText("+%100", small, Size.Empty, TextFormatFlags.NoPadding).Width + 2;
        for (int d = 0; d < 8; d++)
        {
            var row = Rectangle.Round(Box(d, 0));
            string name = d == 7 ? "Her gün" : Names[d];
            TextRenderer.DrawText(g, name, d == 7 || d == HourTable.DayOf(DateTime.Now) ? bold : small, new Rectangle(0, row.Y, (int)(76 * K), row.Height), d == 7 ? Theme.Text : Theme.Muted, RightMid);
            for (int h = 0; h < 25; h++)
            {
                if (Of(d, h) is not { } cell)
                    continue;
                var box = Box(d, h);
                box = new(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2);
                using var path = Theme.RoundRect(box, Math.Min(4 * K, box.Height / 4));
                if (cell.Ratio is { } ratio)
                {
                    var color = ColorOf(ratio);
                    using (var fill = new SolidBrush(color))
                        g.FillPath(fill, path);
                    string text = Change(ratio);
                    if (numbers || h == 24 && box.Height >= 12 * K)
                        TextRenderer.DrawText(g, text, d == 7 || h == 24 ? bold : small, Rectangle.Round(box), color.GetBrightness() > 0.55 ? Color.FromArgb(14, 18, 26) : Theme.Text, CenterMid | TextFormatFlags.NoPadding);
                }
                else
                    using (var pen = new Pen(Theme.Border))
                        g.DrawPath(pen, path);
                if (_over == (d, h))
                    using (var pen = new Pen(Theme.Text, 1.6f))
                        g.DrawPath(pen, path);
            }
        }
        var last = Box(7, 0);
        for (int h = 0; h < 25; h++)
        {
            if (h < 24 && Box(0, h).Width < 22 * K && h % 2 == 1)
                continue;
            var b = Box(7, h);
            TextRenderer.DrawText(g, h == 24 ? "Gün" : h.ToString("00"), small, new Rectangle((int)(b.X - 8 * K), (int)last.Bottom + 2, (int)(b.Width + 16 * K), (int)(20 * K)), h == DateTime.Now.Hour ? Theme.Text : Theme.Muted, CenterMid);
        }

        if (Of(_over.Day, _over.Hour) is not { } at)
            return;
        string when = _over.Day == 7 ? $"Her gün {_over.Hour:00}:00 – {(_over.Hour + 1) % 24:00}:00" : _over.Hour == 24 ? Names[_over.Day] + ", bütün gün" : $"{Names[_over.Day]} {_over.Hour:00}:00 – {(_over.Hour + 1) % 24:00}:00";
        string[] lines = at.Ratio is { } r
            ? [Math.Abs(r - 1) < 0.005 ? "Her zamanki kadar" : $"Her zamankinden %{Math.Abs(r - 1) * 100:0} {(r > 1 ? "çok" : "az")}", $"Saatte {_format(at.PerHour)} {_what}", $"{InsightForm.Span(at.Farm)} farm kaydı"]
            : [at.Farm > 0 ? "Çok az farm yapılmış" : "Bu saatte farm yapılmamış"];
        int wide = Math.Max(TextRenderer.MeasureText(when, bold).Width, lines.Max(l => TextRenderer.MeasureText(l, small).Width)) + (int)(20 * K), line = (int)(18 * K), tall = line * (lines.Length + 1) + (int)(14 * K);
        var cellAt = Box(_over.Day, _over.Hour);
        int bx = (int)Math.Clamp(cellAt.Right + 8 * K + wide > Width ? cellAt.X - 8 * K - wide : cellAt.Right + 8 * K, 2, Math.Max(2, Width - wide - 2)), by = (int)Math.Clamp(cellAt.Y, 2, Math.Max(2, Height - tall - 2));
        using (var path = Theme.RoundRect(new RectangleF(bx, by, wide, tall), 7 * K))
        using (var back = new SolidBrush(Color.FromArgb(24, 30, 42)))
        using (var pen = new Pen(Theme.BorderStrong))
        {
            g.FillPath(back, path);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, when, bold, new Rectangle(bx + (int)(10 * K), by + (int)(6 * K), wide, line), Theme.Text, LeftMid);
        for (int i = 0; i < lines.Length; i++)
            TextRenderer.DrawText(g, lines[i], small, new Rectangle(bx + (int)(10 * K), by + (int)(8 * K) + line * (i + 1), wide, line), i == 0 ? Theme.Text : Theme.Muted, LeftMid);
    }
}
