using System.Drawing.Drawing2D;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// The panel's live chart: EXP, mobs or yang an hour over the last three hours (five minutes a point), with the deaths, the
/// levels and the trips to the shop marked on the time they happened. Under the pointer: that five minutes' numbers.
/// </summary>
internal sealed class LiveChart : Drawn
{
    internal const int Points = 36;
    private static readonly string[] Names = ["EXP", "Mob", "Yang"];
    private readonly RectangleF[] _tabs = new RectangleF[Names.Length];
    private RunCurve.Step?[] _steps = [];
    private DateTime _end;
    private int _what, _over = -1;

    public LiveChart() => AccessibleName = "Canlı grafik";

    public void Show(RunCurve.Step?[] steps, DateTime now)
    {
        _steps = steps;
        _end = now;
        Invalidate();
    }

    private static double Of(RunCurve.Step s, int what) => what switch { 0 => s.Exp, 1 => s.Kills, _ => s.Yang };

    /// <summary>A point's pace an hour (the last one is still filling: over the minutes gone, two at least).</summary>
    private double Pace(int i)
    {
        if (_steps[i] is not { } s)
            return 0;
        double minutes = i == _steps.Length - 1 ? Math.Clamp((_end - s.At).TotalMinutes, 2, RunCurve.StepMinutes) : RunCurve.StepMinutes;
        return Of(s, _what) * 60 / minutes;
    }

    private RectangleF Plot => RectangleF.FromLTRB(1, 27 * U, Width - 1, Height - 15 * U);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var plot = Plot;
        int over = _steps.Length > 1 && plot.Contains(e.Location) ? (int)Math.Round((e.X - plot.X) / plot.Width * (_steps.Length - 1)) : -1;
        Cursor = _tabs.Any(t => t.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
        if (over == _over)
            return;
        _over = over;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = -1; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int at = Array.FindIndex(_tabs, t => t.Contains(e.Location));
        if (at < 0 || at == _what)
            return;
        _what = at;
        Invalidate();
    }

    /// <summary>For a trial's pictures.</summary>
    internal void Point(int at, int what) { (_over, _what) = (at, what); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var small = Sized(0.92f);
        using var bold = Sized(1f, FontStyle.Bold);
        // Which number: three small buttons.
        float x = 0, tabH = 20 * U;
        for (int i = 0; i < Names.Length; i++)
        {
            float w = TextRenderer.MeasureText(g, Names[i], small, Size.Empty, CenterMid).Width + 12 * U;
            var r = _tabs[i] = new RectangleF(x + 0.5f, 0.5f, w, tabH);
            bool on = i == _what;
            if (on)
            {
                using var path = Theme.RoundRect(r, 6 * U);
                using var fill = new SolidBrush(Color.FromArgb(48, Theme.Gold));
                g.FillPath(fill, path);
                using var pen = new Pen(Color.FromArgb(150, Theme.Gold));
                g.DrawPath(pen, path);
            }
            TextRenderer.DrawText(g, Names[i], small, Rectangle.Round(r), on ? Theme.GoldLight : Theme.Muted, CenterMid);
            x += w + 4 * U;
        }
        var plot = Plot;
        int n = _steps.Length;
        if (n < 2 || _steps.Count(s => s != null) < 2)
        {
            TextRenderer.DrawText(g, "Bot çalıştıkça kazancın burada çizilir.", small, Rectangle.Round(plot), Theme.Faint, CenterMid);
            return;
        }
        var pace = Enumerable.Range(0, n).Select(Pace).ToArray();
        double top = Math.Max(1, pace.Max()) * 1.12;
        PointF At(int i) => new(plot.X + i * plot.Width / (n - 1), (float)(plot.Bottom - pace[i] / top * plot.Height));
        // What it says on the right: the point under the pointer, else the last half hour's pace.
        string say;
        if (_over >= 0 && _over < n)
            say = Told(_over, RunCurve.StepOf(_end).AddMinutes(-RunCurve.StepMinutes * (n - 1 - _over)), pace[_over]);
        else
        {
            var recent = Enumerable.Range(Math.Max(0, n - 7), Math.Min(6, n - 1)).Where(i => _steps[i] != null).ToList();
            say = recent.Count > 0 ? $"son 30 dk: {MarketBoard.Short(recent.Average(i => pace[i]))}/sa" : "";
        }
        TextRenderer.DrawText(g, say, _over >= 0 ? bold : small, Rectangle.Round(RectangleF.FromLTRB(x, 0, Width, tabH)), _over >= 0 ? Theme.Text : Theme.Muted, RightMid | TextFormatFlags.EndEllipsis);
        // Two quiet lines, and the hours under.
        using (var grid = new Pen(Color.FromArgb(120, Theme.Border)))
        {
            g.DrawLine(grid, plot.X, plot.Bottom, plot.Right, plot.Bottom);
            g.DrawLine(grid, plot.X, plot.Y + plot.Height / 2, plot.Right, plot.Y + plot.Height / 2);
        }
        for (int i = 0; i < n; i++)
        {
            var at = RunCurve.StepOf(_end).AddMinutes(-RunCurve.StepMinutes * (n - 1 - i));
            if (at.Minute != 0 && at.Minute != 30 || At(i).X < 14 * U || At(i).X > Width - 14 * U)
                continue;
            TextRenderer.DrawText(g, at.ToString("HH:mm"), small, Rectangle.Round(new RectangleF(At(i).X - 24 * U, plot.Bottom + U, 48 * U, 14 * U)), Theme.Faint, CenterMid);
        }
        // Each stretch the bot ran: a filled curve.
        for (int from = 0; from < n; from++)
        {
            if (_steps[from] == null)
                continue;
            int to = from;
            while (to + 1 < n && _steps[to + 1] != null)
                to++;
            if (to == from)
                using (var one = new SolidBrush(Theme.Gold))
                    g.FillEllipse(one, At(from).X - 1.5f * U, At(from).Y - 1.5f * U, 3 * U, 3 * U);
            else
            {
                var line = Enumerable.Range(from, to - from + 1).Select(At).ToArray();
                using (var area = new GraphicsPath())
                {
                    area.AddLines([new(line[0].X, plot.Bottom), .. line, new(line[^1].X, plot.Bottom)]);
                    using var fade = new LinearGradientBrush(RectangleF.Inflate(plot, 1, 1), Color.FromArgb(96, Theme.Gold), Color.FromArgb(6, Theme.Gold), 90f);
                    g.FillPath(fade, area);
                }
                using var pen = new Pen(Theme.Gold, 1.8f * U) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLines(pen, line);
            }
            from = to;
        }
        // What happened: a sign on the curve, a thin line down to its time.
        for (int i = 0; i < n; i++)
        {
            if (_steps[i] is not { } s || Sign(s) is not { } sign)
                continue;
            float d = 13 * U, mx = Math.Clamp(At(i).X, d / 2, Width - d / 2), my = Math.Max(plot.Y + d / 2, At(i).Y - d * 0.8f);
            using (var down = new Pen(Color.FromArgb(70, sign.Color)) { DashStyle = DashStyle.Dot })
                g.DrawLine(down, mx, my + d / 2, mx, plot.Bottom);
            using (var back = new SolidBrush(Theme.Background))
                g.FillEllipse(back, mx - d / 2, my - d / 2, d, d);
            using (var ring = new Pen(sign.Color, 1.1f * U))
                g.DrawEllipse(ring, mx - d / 2, my - d / 2, d, d);
            Icons.Draw(g, sign.Icon, new RectangleF(mx - d * 0.31f, my - d * 0.31f, d * 0.62f, d * 0.62f), sign.Color, 1.3f);
        }
        if (_over >= 0 && _over < n)
        {
            var p = At(_over);
            using (var line = new Pen(Color.FromArgb(120, Theme.Muted)))
                g.DrawLine(line, p.X, plot.Y, p.X, plot.Bottom);
            using var dot = new SolidBrush(Theme.GoldLight);
            g.FillEllipse(dot, p.X - 3 * U, p.Y - 3 * U, 6 * U, 6 * U);
        }
    }

    private static (string Icon, Color Color)? Sign(RunCurve.Step s) =>
        s.Deaths > 0 ? ("skull", Theme.Red) : s.Levels > 0 ? ("spark", Theme.Green) : s.Sales > 0 ? ("cart", Theme.Blue) : null;

    private string Told(int i, DateTime at, double pace)
    {
        if (_steps[i] is not { } s)
            return $"{at:HH:mm} · bot çalışmıyordu";
        var parts = new List<string> { $"{at:HH:mm}", $"{MarketBoard.Short(pace)}/sa" };
        if (s.Deaths > 0) parts.Add($"{s.Deaths} ölüm");
        if (s.Levels > 0) parts.Add("seviye atladı");
        if (s.Sales > 0) parts.Add("satış");
        return string.Join(" · ", parts);
    }
}
