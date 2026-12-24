using System.Drawing.Drawing2D;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>The last day on the map: where the character died, where dear and event items lay, where it got stuck.</summary>
internal sealed partial class LiveMap
{
    private RectangleF _eventsButton;
    private Point? _mouseAt;
    private readonly List<(PointF At, float R, List<MapEvent> Of)> _eventMarks = [];

    /// <summary>"Olaylar" was turned on or off (kept in the settings).</summary>
    public event Action? EventsToggled;
    /// <summary>For the trial pictures: other events than the ones kept.</summary>
    internal MapEvents? EventsFrom { get; set; }

    private bool EventsShown(MapScene scene) => !scene.Screen && scene.Map.Length > 0 && _profile().MapEvents;

    private static (string Icon, Color Color) SignOf(MapEvent e) => e.Kind switch
    {
        MapEvent.Kinds.Death => ("skull", Theme.Red),
        MapEvent.Kinds.Stuck => ("walk", Theme.Blue),
        _ => ("gem", e.Missed == true ? Theme.Yellow : Theme.Green),
    };

    private bool EventsClick(Point at)
    {
        if (_eventsButton.IsEmpty || !_eventsButton.Contains(at))
            return false;
        _profile().MapEvents = !_profile().MapEvents;
        EventsToggled?.Invoke();
        Invalidate();
        return true;
    }

    /// <summary>The marks: near ones of a kind together with how many they are; different ones beside each other.</summary>
    private void DrawEvents(Graphics g, MapScene scene, Func<double, double, PointF> at, double scale, float u)
    {
        _eventMarks.Clear();
        if (!EventsShown(scene) || scale <= 0)
            return;
        float r = 9 * u;
        var groups = MapEvents.Groups((EventsFrom ?? MapEvents.Shared).On(scene.Map, DateTime.Now), 2.4 * r / scale);
        using var badge = Sized(0.72f, FontStyle.Bold);
        // The deaths first (they keep their place), drawn last.
        foreach (var group in groups.OrderByDescending(x => x[0].Kind))
        {
            var p = at(group[0].X, group[0].Y);
            for (int i = 0; i < 6 && _eventMarks.Any(m => Math.Abs(m.At.X - p.X) < 2 * r && Math.Abs(m.At.Y - p.Y) < 2 * r); i++)
                p.X += 2.1f * r;
            if (p.X > -r && p.Y > -r && p.X < Width + r && p.Y < Height + r)
                _eventMarks.Add((p, r, group));
        }
        foreach (var (p, _, group) in Enumerable.Reverse(_eventMarks))
        {
            // Some missed among the got ones: the group in the missed ones' colour only when all are.
            var (icon, color) = SignOf(group.Find(e => e.Missed != true) ?? group[0]);
            using (var back = new SolidBrush(Color.FromArgb(225, 10, 13, 19)))
                g.FillEllipse(back, p.X - r, p.Y - r, 2 * r, 2 * r);
            using (var ring = new Pen(Color.FromArgb(230, color), 1.5f * u))
                g.DrawEllipse(ring, p.X - r, p.Y - r, 2 * r, 2 * r);
            Icons.Draw(g, icon, new RectangleF(p.X - r * 0.6f, p.Y - r * 0.6f, 1.2f * r, 1.2f * r), color, 2f);
            int count = group.Sum(e => e.Times);
            if (count < 2)
                continue;
            string text = count > 99 ? "99+" : count.ToString();
            var size = TextRenderer.MeasureText(g, text, badge, Size.Empty, TextFormatFlags.NoPadding);
            var box = new RectangleF(p.X + r * 0.35f, p.Y - r * 1.35f, Math.Max(size.Height, size.Width + 6 * u), size.Height);
            using (var path = Theme.RoundRect(box, box.Height / 2))
            using (var fill = new SolidBrush(color))
                g.FillPath(fill, path);
            TextRenderer.DrawText(g, text, badge, Rectangle.Round(box), Color.FromArgb(14, 17, 24),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>The button, and while shown what the marks are under it; gives where the next thing goes.</summary>
    private float DrawEventsButton(Graphics g, MapScene scene, Action<RectangleF> glass, float u, float top)
    {
        _eventsButton = RectangleF.Empty;
        if (scene.Screen || scene.Map.Length == 0)
            return top;
        bool on = _profile().MapEvents;
        using var bold = Sized(0.85f, FontStyle.Bold);
        string text = on ? "✓ Olaylar" : "Olaylar";
        float w = Math.Max(84 * u, TextRenderer.MeasureText(text, bold).Width + 18 * u);
        var b = _eventsButton = new RectangleF(Width - 12 * u - w, top, w, 26 * u);
        if (on)
        {
            using var path = Theme.RoundRect(b, 8 * u);
            using var back = new SolidBrush(Color.FromArgb(230, Theme.Gold));
            g.FillPath(back, path);
        }
        else
            glass(b);
        TextRenderer.DrawText(g, text, bold, Rectangle.Round(b), on ? Accent.Tint(20, 16, 8) : Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        top = b.Bottom + 6 * u;
        if (!on)
            return top;
        var all = (EventsFrom ?? MapEvents.Shared).On(scene.Map, DateTime.Now);
        int got = all.Count(e => e.Missed == false), missed = all.Count(e => e.Missed == true);
        (string Icon, Color Color, string Text)[] rows =
        [
            ("skull", Theme.Red, $"{all.Count(e => e.Kind == MapEvent.Kinds.Death)} ölüm"),
            ("gem", Theme.Green, $"{got} eşya alındı"), ("gem", Theme.Yellow, $"{missed} eşya kaçtı"),
            ("walk", Theme.Blue, $"{all.Where(e => e.Kind == MapEvent.Kinds.Stuck).Sum(e => e.Times)} takılma"),
        ];
        using var note = Sized(0.8f);
        if (Width < 460 * u)
        {
            // The side panel: the numbers alone, in one line (the players' list goes under it).
            string[] counts = [.. rows.Select(x => x.Text.Split(' ')[0])];
            float[] widths = [.. counts.Select(c => TextRenderer.MeasureText(g, c, note, Size.Empty, TextFormatFlags.NoPadding).Width + 22 * u)];
            var strip = new RectangleF(Width - 12 * u - widths.Sum() - 8 * u, top, widths.Sum() + 8 * u, note.Height + 8 * u);
            glass(strip);
            float x0 = strip.X + 7 * u;
            for (int i = 0; i < rows.Length; x0 += widths[i++])
            {
                Icons.Draw(g, rows[i].Icon, new RectangleF(x0, strip.Y + (strip.Height - 11 * u) / 2, 11 * u, 11 * u), rows[i].Color, 2f);
                TextRenderer.DrawText(g, counts[i], note, new Rectangle((int)(x0 + 14 * u), (int)strip.Y, (int)widths[i], (int)strip.Height), Theme.Text,
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
            }
            return strip.Bottom + 6 * u;
        }
        float line = note.Height + 3 * u, wide = rows.Max(x => TextRenderer.MeasureText(x.Text, note).Width) + 30 * u;
        var box = new RectangleF(Width - 12 * u - wide, top, wide, (rows.Length + 1) * line + 8 * u);
        glass(box);
        TextRenderer.DrawText(g, "son 24 saat", note, new Rectangle((int)(box.X + 8 * u), (int)(box.Y + 4 * u), (int)wide, (int)line), Theme.Faint, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        for (int i = 0; i < rows.Length; i++)
        {
            float y = box.Y + 4 * u + (i + 1) * line;
            Icons.Draw(g, rows[i].Icon, new RectangleF(box.X + 8 * u, y + (line - 12 * u) / 2, 12 * u, 12 * u), rows[i].Color, 2f);
            TextRenderer.DrawText(g, rows[i].Text, note, new Rectangle((int)(box.X + 25 * u), (int)y, (int)wide, (int)line), Theme.Text,
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
        }
        return box.Bottom + 6 * u;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _mouseAt = null;
        Invalidate();
    }

    private bool EventsHover(Point at)
    {
        List<MapEvent>? Under(Point? p) => p is { } q ? _eventMarks.Find(m => Math.Pow(m.At.X - q.X, 2) + Math.Pow(m.At.Y - q.Y, 2) <= m.R * m.R * 1.4).Of : null;
        bool change = Under(_mouseAt) != Under(at);
        _mouseAt = at;
        return change;
    }

    /// <summary>The mark under the mouse in words: when and what, the newest first.</summary>
    private void DrawEventTip(Graphics g, Action<RectangleF> glass, float u)
    {
        if (_mouseAt is not { } mouse || _dragFrom != null
            || _eventMarks.Find(m => Math.Pow(m.At.X - mouse.X, 2) + Math.Pow(m.At.Y - mouse.Y, 2) <= m.R * m.R * 1.4) is not { Of: { } group } mark)
            return;
        const int Lines = 7;
        var tone = SignOf(group.Find(e => e.Missed != true) ?? group[0]).Color;
        using var bold = Sized(0.9f, FontStyle.Bold);
        using var small = Sized(0.88f);
        string title = group[0].Kind switch
        {
            MapEvent.Kinds.Death => group.Count > 1 ? $"Burada {group.Count} kez ölündü" : "Burada ölündü",
            MapEvent.Kinds.Stuck => group.Sum(e => e.Times) is > 1 and var times ? $"Burada {times} kez takılındı" : "Burada takılındı",
            _ => group.Count > 1 ? $"{group.Count} değerli / özel eşya" : "Değerli / özel eşya",
        };
        static string Line(MapEvent e) => $"{(e.At.Date == DateTime.Today ? "" : "dün ")}{e.At:HH:mm}  " + e.Kind switch
        {
            MapEvent.Kinds.Death => e.Text, MapEvent.Kinds.Stuck => e.Times > 1 ? $"en son; {e.Times} kez" : "bir süre ilerlenemedi",
            _ => e.Text + (e.Missed == true ? " · alınamadı" : " · alındı"),
        };
        var lines = group.Take(Lines).Select(e => (Text: Line(e), Color: e.Missed == true ? Theme.Yellow : Theme.Text)).ToList();
        if (group.Count > Lines)
            lines.Add(($"… {group.Count - Lines} tane daha", Theme.Muted));
        float row = small.Height + 2 * u, w = Math.Max(TextRenderer.MeasureText(title, bold).Width, lines.Max(l => TextRenderer.MeasureText(l.Text, small).Width)) + 18 * u;
        w = Math.Min(w, Width - 8 * u);
        float h = bold.Height + 4 * u + lines.Count * row + 14 * u;
        var box = new RectangleF(Math.Clamp(mark.At.X - w / 2, 4 * u, Width - w - 4 * u), mark.At.Y + mark.R + 6 * u, w, h);
        if (box.Bottom > Height - 4 * u)
            box.Y = Math.Max(4 * u, mark.At.Y - mark.R - 8 * u - h);
        using (var path = Theme.RoundRect(box, 8 * u))
        using (var back = new SolidBrush(Color.FromArgb(244, 12, 15, 22)))
        using (var edge = new Pen(Color.FromArgb(160, tone)))
        {
            g.FillPath(back, path);
            g.DrawPath(edge, path);
        }
        const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(g, title, bold, Rectangle.Round(new RectangleF(box.X + 6 * u, box.Y + 6 * u, w - 12 * u, bold.Height)), tone, Flags);
        for (int i = 0; i < lines.Count; i++)
            TextRenderer.DrawText(g, lines[i].Text, small, Rectangle.Round(new RectangleF(box.X + 6 * u, box.Y + 10 * u + bold.Height + i * row, w - 12 * u, row)), lines[i].Color, Flags);
    }
}
