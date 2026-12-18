using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// A page's explanation as a card: "ⓘ Nasıl çalışır" and the text split into short points ("Atma: …" starts a new one).
/// Before (2026-12-18) one long small grey paragraph, hard to read (the user: "en pro, kullanışlı").
/// </summary>
internal sealed class HintBox : Drawn
{
    public HintBox(string text)
    {
        Text = text;
        Font = new Font("Segoe UI", 9f);
        Tag = "hint";
    }

    /// <summary>The points: a sentence whose start names something ("Atma:", "Fiyat =") opens one; others join the one before.</summary>
    public IReadOnlyList<string> Points
    {
        get
        {
            var points = new List<string>();
            // A new line in the text: a new point too.
            foreach (var paragraph in Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                bool first = true;
                foreach (var sentence in Sentences(paragraph))
                {
                    int colon = sentence.IndexOf(':');
                    bool head = first || colon is > 1 and < 34 && !sentence[..colon].Contains(',');
                    if (head) points.Add(sentence);
                    else points[^1] += " " + sentence;
                    first = false;
                }
            }
            return points;
        }
    }

    private static IEnumerable<string> Sentences(string text)
    {
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            // ". " with a capital (or a quote / digit) after it ends a sentence; "vb. " and "10. " don't.
            if (text[i] is '.' or '!' && i + 2 < text.Length && text[i + 1] == ' ' && (char.IsUpper(text[i + 2]) || text[i + 2] == '"')
                && !(i >= 2 && text.Substring(i - 2, 2) == "vb") && !char.IsDigit(text[Math.Max(0, i - 1)]))
            {
                yield return text[start..(i + 1)].Trim();
                start = i + 2;
            }
        }
        if (start < text.Length && text[start..].Trim().Length > 0)
            yield return text[start..].Trim();
    }

    private float Pad => Font.Height * 0.75f;
    private float TitleHeight => Font.Height * 1.7f;

    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

    /// <summary>How tall the card is at <paramref name="width"/> (each point measured, a little room kept).</summary>
    public int HeightFor(int width)
    {
        float inner = width - 2 * Pad - Font.Height;
        float h = Pad + TitleHeight;
        foreach (var point in Points)
            h += TextRenderer.MeasureText(point, Font, new Size((int)inner, 0), Wrap).Height + Font.Height * 0.35f;
        return (int)Math.Ceiling(h + Pad);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var box = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        using (var path = Theme.RoundRect(box, Font.Height * 0.6f))
        {
            using var fill = new SolidBrush(Color.FromArgb(150, Theme.Inset));
            g.FillPath(fill, path);
            using var pen = new Pen(Theme.Border);
            g.DrawPath(pen, path);
        }
        // A thin gold mark on the left: what to read.
        using (var mark = new SolidBrush(Tones.Soft(Theme.Gold, 150)))
            g.FillRectangle(mark, 1, Pad, Math.Max(2, Font.Height / 7f), Height - 2 * Pad);
        float x = Pad + Font.Height * 0.2f, y = Pad;
        float badge = Font.Height * 1.05f;
        using (var ring = new Pen(Theme.GoldLight, Math.Max(1.2f, Font.Height / 12f)))
            g.DrawEllipse(ring, x, y + (TitleHeight - Pad * 0.4f - badge) / 2, badge, badge);
        using (var bold = new Font(Font.FontFamily, Font.Size * 0.95f, FontStyle.Bold))
        {
            TextRenderer.DrawText(g, "i", bold, Rectangle.Round(new RectangleF(x, y + (TitleHeight - Pad * 0.4f - badge) / 2, badge, badge)),
                Theme.GoldLight, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "NASIL ÇALIŞIR", bold, Rectangle.Round(new RectangleF(x + badge + Font.Height * 0.5f, y, Width, TitleHeight - Pad * 0.4f)),
                Theme.GoldLight, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
        y += TitleHeight;
        float inner = Width - 2 * Pad - Font.Height;
        float dot = Font.Height * 0.22f;
        using var dotBrush = new SolidBrush(Tones.Soft(Theme.Gold, 200));
        foreach (var point in Points)
        {
            int h = TextRenderer.MeasureText(point, Font, new Size((int)inner, 0), Wrap).Height;
            g.FillEllipse(dotBrush, x + Font.Height * 0.25f, y + Font.Height * 0.5f - dot / 2, dot, dot);
            int colon = point.IndexOf(':');
            TextRenderer.DrawText(g, point, Font, Rectangle.Round(new RectangleF(x + Font.Height, y, inner, h + 2)), Theme.Muted, Wrap);
            // The point's name ("Atma:") brighter, drawn over the same place.
            if (colon is > 1 and < 34 && !point[..colon].Contains(','))
            {
                string name = point[..(colon + 1)];
                if (TextRenderer.MeasureText(name, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width < inner)
                    TextRenderer.DrawText(g, name, Font, Rectangle.Round(new RectangleF(x + Font.Height, y, inner, Font.Height + 2)), Theme.Text,
                        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.TextBoxControl);
            }
            y += h + Font.Height * 0.35f;
        }
    }
}
