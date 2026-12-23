using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SekoBot.UI;

/// <summary>The side panel while fishing: its last tab is Çekişler (how each wait before the pull went, the latest pulls)
/// instead of the farm's map.</summary>
internal sealed partial class SidePanel
{
    private static readonly string[] FishPages = ["Durum", "Tutulan", "Günlük", "Çekişler"];
    private static readonly string[] FishPageIcons = ["grid", "fish", "list", "target"];

    private bool FishTabs => _info.Fish != null;

    /// <summary>ÇEKİŞLER: the success by the time from the bite to the pull (the best one gold), under it the latest pulls.</summary>
    private void DrawPulls(Graphics g, RectangleF area, FishBoard fish, Font bold, Font small, Font tiny)
    {
        float s = S, gap = 8 * s;
        var card = new RectangleF(area.X, area.Y, area.Width, Math.Min(196 * s, area.Height * 0.45f));
        Card(g, card);
        int all = fish.Bins.Sum(b => b.Pulls);
        float top = CardHead(g, card, "target", "ÇEKİŞ SÜRESİNE GÖRE BAŞARI", all > 0 ? $"{all:N0} çekiş" : "", tiny);
        var chart = RectangleF.FromLTRB(card.X + 10 * s, top + 4 * s, card.Right - 10 * s, card.Bottom - 6 * s);
        var mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        if (all == 0)
            TextRenderer.DrawText(g, "İlk çekişlerden sonra burada en iyi süre görünür", small, Rectangle.Round(chart), Theme.Faint, mid);
        else
        {
            float w = chart.Width / fish.Bins.Count, line = 15 * s, high = chart.Height - 3 * line - 4 * s;
            for (int i = 0; i < fish.Bins.Count; i++)
            {
                var (name, rate, _, pulls) = fish.Bins[i];
                bool best = i == fish.Best;
                float x = chart.X + i * w, h = Math.Max(2 * s, (float)(high * Math.Clamp(rate, 0, 1))), foot = chart.Bottom - 2 * line;
                var bar = new RectangleF(x + 3 * s, foot - h, w - 6 * s, h);
                using (var path = Theme.RoundRect(bar, Math.Min(4 * s, h / 2)))
                using (var fill = new LinearGradientBrush(new RectangleF(bar.X, bar.Y - 1, bar.Width, bar.Height + 2),
                           best ? Theme.GoldLight : Theme.BorderStrong, best ? Theme.Gold : Theme.Secondary, 90f))
                    g.FillPath(fill, path);
                TextRenderer.DrawText(g, pulls > 0 ? $"%{rate * 100:0}" : "—", tiny, Rectangle.Round(new RectangleF(x, bar.Y - line, w, line)), best ? Theme.GoldLight : Theme.Muted, mid);
                TextRenderer.DrawText(g, name.Replace(" sn", ""), tiny, Rectangle.Round(new RectangleF(x, foot + 2 * s, w, line)), best ? Theme.GoldLight : Theme.Text, mid);
                TextRenderer.DrawText(g, $"{pulls:N0}×", tiny, Rectangle.Round(new RectangleF(x, foot + line, w, line)), Theme.Faint, mid);
            }
        }
        var list = RectangleF.FromLTRB(area.X, card.Bottom + gap, area.Right, area.Bottom);
        ListCard(g, list, "fish", "SON ÇEKİŞLER", fish.Pulls.Count > 0 ? "sonuç · balondan sonra" : "", fish.Pulls.Count, 21 * s, "Henüz çekiş yok", small, tiny, (i, r) =>
        {
            // "17:09:12  ✔ Levrek yakalandı · 1,72 sn": the mark in its colour, the time taken on the right.
            string text = fish.Pulls[i];
            bool caught = text.Contains('✔');
            int cut = text.LastIndexOf(" · ", StringComparison.Ordinal);
            string took = cut > 0 ? text[(cut + 3)..] : "", said = cut > 0 ? text[..cut] : text;
            string[] parts = said.Split(['✔', '✖'], 2);
            using (var dot = new SolidBrush(caught ? Theme.Green : Theme.Red))
                g.FillEllipse(dot, r.X, r.Y + (r.Height - 6 * s) / 2, 6 * s, 6 * s);
            Columns(g, r with { X = r.X + 12 * s, Width = r.Width - 12 * s }, parts[^1].Trim(), small, caught ? Theme.Text : Theme.Muted,
                (took, 54 * s, Theme.GoldLight, small), (parts.Length > 1 ? parts[0].Trim() : "", 58 * s, Theme.Faint, small));
        });
    }
}
