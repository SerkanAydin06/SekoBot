using System.Drawing.Drawing2D;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// The delay to the game's server over time, a line a bot (its colour of every other view); a gap where the bot wasn't in the
/// game. One chosen: the others fade, and how far it swayed shows as a band. Under the axis a red mark: thrown out of the game.
/// </summary>
internal sealed class PingChart : Drawn
{
    internal sealed record Series(string Name, Color Color, LinkStep?[] Steps);

    private Series[] _series = [];
    private DateTime[] _at = [];
    private int _over = -1, _minutes = 5;
    private string? _chosen;

    public PingChart() => AccessibleName = "Ping grafiği";

    /// <param name="at">Where each stretch begins (local time).</param>
    public void Show(Series[] series, DateTime[] at, int minutes, string? chosen)
    {
        (_series, _at, _minutes, _chosen) = (series, at, minutes, chosen);
        if (_over >= at.Length)
            _over = -1;
        Invalidate();
    }

    public static Color Tint(double ms) => Native.ConnectionWatch.Quality((int)ms).Level switch { 0 => Theme.Green, 1 => Theme.Text, 2 => Theme.Yellow, _ => Theme.Red };

    private float K => DeviceDpi / 96f;
    private RectangleF Plot => RectangleF.FromLTRB(58 * K, 12 * K, Width - 14 * K, Height - 32 * K);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = Plot;
        int over = _at.Length > 1 && e.X >= p.Left - 4 && e.X <= p.Right + 4 ? Math.Clamp((int)Math.Round((e.X - p.Left) / p.Width * (_at.Length - 1)), 0, _at.Length - 1) : -1;
        if (over == _over)
            return;
        _over = over;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = -1; Invalidate(); }

    /// <summary>For a trial's pictures.</summary>
    internal void Point(int at) { _over = at; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var small = new Font("Segoe UI", 8.25f);
        using var bold = new Font("Segoe UI", 8.75f, FontStyle.Bold);
        var p = Plot;
        int n = _at.Length;
        if (n < 2 || !_series.Any(s => s.Steps.Any(x => x?.Mean != null)))
        {
            TextRenderer.DrawText(g, "Botlar yeni sürümle oyuna girdikçe ping'leri burada çizilir.", small, ClientRectangle, Theme.Faint, CenterMid | TextFormatFlags.WordBreak);
            return;
        }
        // The band of the chosen one may go over the top: one bad second doesn't flatten the lines.
        double top = GrowthChart.Round(Math.Max(40, _series.SelectMany(s => s.Steps).Max(x => x?.Mean ?? 0) * 1.15));
        float X(int i) => p.X + i * p.Width / (n - 1);
        float Y(double v) => (float)(p.Bottom - Math.Min(1, v / top) * p.Height);
        using (var grid = new Pen(Color.FromArgb(110, Theme.Border)))
            for (int i = 0, parts = top / 250 is var t && Math.Log10(t) % 1 == 0 || Math.Log10(top / 50) % 1 == 0 ? 5 : 4; i <= parts; i++)
            {
                float y = Y(top * i / parts);
                g.DrawLine(grid, p.X, y, p.Right, y);
                TextRenderer.DrawText(g, $"{top * i / parts:0} ms", small, Rectangle.Round(new RectangleF(0, y - 9 * K, p.X - 7 * K, 18 * K)), Theme.Faint, RightMid);
            }
        // The time under it: round hours, or days, as many as fit.
        double span = _minutes * (n - 1) / 60.0;
        int every = new[] { 1, 2, 3, 4, 6, 12, 24, 48, 72, 120, 168 }.First(h => h == 168 || span / h * 52 * K <= p.Width);
        for (int i = 0; i < n; i++)
        {
            var at = _at[i];
            if (at.TimeOfDay.TotalMinutes % 60 >= _minutes || (every <= 24 ? at.Hour % every != 0 : at.Hour >= Math.Max(1, _minutes / 60) || (at.Date - DateTime.MinValue).Days % (every / 24) != 0) || X(i) < p.X + 14 * K || X(i) > p.Right - 14 * K)
                continue;
            if (every == 24 && at.Hour >= Math.Max(1, _minutes / 60))
                continue;
            TextRenderer.DrawText(g, at.Hour < Math.Max(1, _minutes / 60) ? at.ToString("d MMM") : at.ToString("HH:mm"), small, Rectangle.Round(new RectangleF(X(i) - 30 * K, p.Bottom + 12 * K, 60 * K, 18 * K)), Theme.Faint, CenterMid);
        }
        // The chosen one last, over the others.
        foreach (var s in _series.OrderBy(s => s.Name == _chosen))
        {
            bool quiet = _chosen != null && s.Name != _chosen, lit = s.Name == _chosen;
            var color = Color.FromArgb(quiet ? 60 : 255, s.Color);
            foreach (var (from, to) in Runs(s.Steps))
            {
                var line = Enumerable.Range(from, to - from + 1).Select(i => new PointF(X(i), Y(s.Steps[i]!.Mean!.Value))).ToArray();
                if (lit)
                {
                    var band = Enumerable.Range(from, to - from + 1).Select(i => new PointF(X(i), Y(s.Steps[i]!.Max)))
                        .Concat(Enumerable.Range(from, to - from + 1).Reverse().Select(i => new PointF(X(i), Y(s.Steps[i]!.Min)))).ToArray();
                    using var fill = new SolidBrush(Color.FromArgb(44, s.Color));
                    if (line.Length > 1)
                        g.FillPolygon(fill, band);
                }
                if (line.Length == 1)
                {
                    using var one = new SolidBrush(color);
                    g.FillEllipse(one, line[0].X - 2 * K, line[0].Y - 2 * K, 4 * K, 4 * K);
                    continue;
                }
                using var pen = new Pen(color, (lit ? 2.4f : 1.8f) * K) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLines(pen, line);
            }
            if (!quiet)
                for (int i = 0; i < n; i++)
                    if (s.Steps[i] is { Drops: > 0 })
                    {
                        using var mark = new SolidBrush(Theme.Red);
                        float x = X(i), y = p.Bottom + 3 * K;
                        g.FillPolygon(mark, new PointF[] { new(x, y), new(x - 4.5f * K, y + 8 * K), new(x + 4.5f * K, y + 8 * K) });
                    }
        }
        if (_over < 0 || _over >= n)
            return;
        using (var line = new Pen(Color.FromArgb(120, Theme.Muted)))
            g.DrawLine(line, X(_over), p.Y, X(_over), p.Bottom);
        var rows = _series.Where(s => s.Steps[_over] != null).OrderBy(s => s.Steps[_over]!.Mean ?? 9999).Select(s =>
        {
            var x = s.Steps[_over]!;
            string text = x.Mean is double m ? $"{m:0} ms  ({x.Min}–{x.Max})" : x.Lost > 0 ? "cevap yok" : "";
            if (x.N > 0 && x.Lost > 0)
                text += $" · %{100.0 * x.Lost / (x.N + x.Lost):0.#} cevapsız";
            if (x.Drops > 0)
                text += " · oyundan düştü";
            if (x.Moves > 0)
                text += " · IP değişti";
            return (s, Text: text.TrimStart(' ', '·'));
        }).ToList();
        var at0 = _at[_over];
        string head = at0.ToString(_minutes >= 60 ? "d MMMM HH:mm" : "HH:mm") + "–" + at0.AddMinutes(_minutes).ToString("HH:mm");
        if (rows.Count == 0)
            head += " · kimse oyunda değildi";
        int Wide(string t, Font f) => TextRenderer.MeasureText(g, t, f, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        float nameW = rows.Count == 0 ? 0 : rows.Max(r => Wide(r.s.Name, bold)), wide = Math.Max(Wide(head, small), rows.Count == 0 ? 0 : nameW + 26 * K + rows.Max(r => Wide(r.Text, small))) + 24 * K;
        var box = new RectangleF(X(_over) + 12 * K, p.Y + 4 * K, wide, (30 + 18 * rows.Count) * K);
        if (box.Right > Width - 4)
            box.X = Math.Max(2, X(_over) - 12 * K - wide);
        using (var path = Theme.RoundRect(box, 7 * K))
        using (var fill = new SolidBrush(Color.FromArgb(244, Theme.Inset)))
        using (var edge = new Pen(Theme.Border))
        {
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }
        TextRenderer.DrawText(g, head, small, Rectangle.Round(new RectangleF(box.X + 11 * K, box.Y + 5 * K, box.Width, 18 * K)), Theme.Muted, LeftMid);
        for (int i = 0; i < rows.Count; i++)
        {
            float y = box.Y + (25 + 18 * i) * K;
            using (var dot = new SolidBrush(rows[i].s.Color))
                g.FillEllipse(dot, box.X + 11 * K, y + 5 * K, 8 * K, 8 * K);
            TextRenderer.DrawText(g, rows[i].s.Name, bold, Rectangle.Round(new RectangleF(box.X + 24 * K, y, nameW + 4, 18 * K)), Theme.Text, LeftMid);
            TextRenderer.DrawText(g, rows[i].Text, small, Rectangle.Round(new RectangleF(box.X + nameW + 34 * K, y, box.Width, 18 * K)), Theme.Text, LeftMid);
        }
    }

    /// <summary>The stretches measured one after the other.</summary>
    internal static IEnumerable<(int From, int To)> Runs(LinkStep?[] steps)
    {
        for (int i = 0; i < steps.Length; i++)
        {
            if (steps[i]?.Mean == null)
                continue;
            int to = i;
            while (to + 1 < steps.Length && steps[to + 1]?.Mean != null)
                to++;
            yield return (i, to);
            i = to;
        }
    }
}
