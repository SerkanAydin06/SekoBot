using System.Drawing.Drawing2D;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>"Analiz": why the characters died (<see cref="DeathBook"/>), and what they carry worth putting up in the market
/// (<see cref="SellList"/>).</summary>
internal sealed partial class InsightForm
{
    // ── Deaths ──
    private MarketStrip _deathStrip = null!;
    private Card _deathCard = null!, _howCard = null!;
    private ProTable _deaths = null!;
    private FactHead _deathHead = null!;
    private DeathCurve _curve = null!;
    private List<(string Name, DeathNote Of, DeathStory.Told Told)> _deathRows = [];
    private (string, DateTime) _death;

    private void BuildDeaths()
    {
        _deathStrip = new MarketStrip();
        Controls.Add(_deathStrip);
        _deathCard = new Card();
        Controls.Add(_deathCard);
        _deaths = new ProTable { EmptyIcon = "skull", EmptyTitle = "Ölüm yok", EmptyText = "Bir karakter ölünce son yarım dakikası burada görünür." };
        _deaths.SetColumns(new("KARAKTER", 130, Sorts: false), new("NEDEN", 190, Flex: true, Sorts: false), new("NE ZAMAN", 96, Right: true, Sorts: false));
        _deaths.Cell = DrawDeath;
        _deaths.Mark = row => row < _deathRows.Count ? ColorOf(_deathRows[row].Name) : null;
        _deaths.Picked += row => PickDeath(row);
        _deathCard.Controls.Add(_deaths);
        _howCard = new Card();
        Controls.Add(_howCard);
        _deathHead = new FactHead();
        _howCard.Controls.Add(_deathHead);
        _curve = new DeathCurve();
        _howCard.Controls.Add(_curve);
    }

    private void ArrangeDeaths(int gap, int y, int inner, int bottom, int w)
    {
        bool shown = _tab == Tab.Deaths;
        _deathStrip.Visible = _deathCard.Visible = _howCard.Visible = shown;
        if (!shown)
            return;
        int right = Math.Clamp(inner * 48 / 100, P(400), P(700));
        _deathStrip.SetBounds(gap, y, inner, P(62));
        y += P(62) + gap;
        _deathCard.SetBounds(gap, y, inner - right - gap, bottom - y);
        Place(_deaths, P(6), P(6), _deathCard.Width - P(12), _deathCard.Height - P(12));
        _howCard.SetBounds(w - gap - right, y, right, bottom - y);
        Place(_deathHead, P(14), P(12), right - P(28), P(112));
        Place(_curve, P(14), P(136), right - P(28), _howCard.Height - P(148));
    }

    private void FillDeaths(List<(string Name, DeathNote Of)> all)
    {
        _deathRows = [.. all.Select(d => (d.Name, d.Of, DeathStory.Of(d.Of)))];
        var week = _deathRows.Where(d => d.Of.At >= DateTime.Now.AddDays(-7)).ToList();
        int players = week.Count(d => d.Told.Cause == DeathStory.Cause.Player);
        var killer = week.Where(d => d.Of.Killer.Length > 0).GroupBy(d => d.Of.Killer).OrderByDescending(g => g.Count()).FirstOrDefault();
        var cause = week.Where(d => d.Told.Cause != DeathStory.Cause.Player && d.Of.Marks.Length > 0).GroupBy(d => d.Told.Cause).OrderByDescending(g => g.Count()).FirstOrDefault();
        _deathStrip.Show(new("skull", "SON 7 GÜN", $"{week.Count} ölüm", $"bugün {week.Count(d => d.Of.At.Date == DateTime.Now.Date)}", week.Count > 0 ? Theme.Red : Theme.Green),
            new("user", "OYUNCU", players.ToString("N0", Tr), killer != null ? $"en çok {killer.Key} ({killer.Count()})" : "", Theme.Yellow),
            new("sword", "MOB", (week.Count - players).ToString("N0", Tr), "", Theme.Text),
            new("alert", "EN SIK SEBEP", cause != null ? CauseText(cause.Key) : "—", cause != null ? $"{cause.Count()} kez" : "yeni ölümlerden çıkacak", Theme.Violet));
        int at = _deathRows.FindIndex(d => (d.Name, d.Of.At) == _death);
        _deaths.SetCount(_deathRows.Count, at);
        if (at >= 0)
            PickDeath(at);
        else if (_deathRows.Count > 0)
            _deaths.Choose(0);
        else
            PickDeath(-1);
    }

    private static string CauseText(DeathStory.Cause cause) => cause switch
    {
        DeathStory.Cause.Player => "Oyuncu", DeathStory.Cause.NoPotions => "İksir bitti", DeathStory.Cause.Crowd => "Çok mob", DeathStory.Cause.Fast => "Hızlı düştü",
        DeathStory.Cause.NoDrink => "İksir içilmedi", DeathStory.Cause.LateAway => "Geç kaçış", DeathStory.Cause.Trip => "Yolda", _ => "Moblar",
    };

    private void PickDeath(int row)
    {
        if (row < 0 || row >= _deathRows.Count)
        {
            _deathHead.Show(null);
            _curve.Show(null, null);
            return;
        }
        var (name, d, told) = _deathRows[row];
        _death = (name, d.At);
        _deathHead.Show(new(told.Title, string.Join(" · ", new[] { name, d.Level > 0 ? $"Sv {d.Level}" : "", d.Map, d.At.ToString("d MMMM HH:mm:ss", Tr) }.Where(t => t.Length > 0)),
        [
            ("CAN BİTTİ", told.FellIn is double f ? f.ToString("0.#", Tr) + " sn" : "—", Theme.Red), ("EN ÇOK MOB", told.MostMobs > 0 ? told.MostMobs.ToString(Tr) : "—", Theme.Text),
            ("İÇİLEN İKSİR", d.Marks.Length > 0 ? told.Drunk.ToString(Tr) : "—", Theme.Text), ("KAÇIŞ", told.AwayHp is int a ? $"%{a} can" : d.Marks.Length > 0 ? "yok" : "—", Theme.Yellow),
        ]));
        _curve.Show(d, told);
    }

    private void DrawDeath(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _deathRows.Count)
            return;
        var (name, d, told) = _deathRows[row];
        switch (column)
        {
            case 0: Cells.Line(g, name, _name, r, Theme.Text); break;
            case 1:
                float s = P(17);
                bool player = told.Cause == DeathStory.Cause.Player;
                Icons.Draw(g, player ? "user" : told.Cause == DeathStory.Cause.NoPotions ? "flask" : "sword", new RectangleF(r.X, r.Y + (r.Height - s) / 2, s, s), player ? Theme.Yellow : Theme.Red, 1.7f);
                Cells.Two(g, new Rectangle(r.X + P(26), r.Y, r.Width - P(26), r.Height), told.Title, _body, Theme.Text,
                    d.Marks.Length == 0 ? "ayrıntısı tutulmamış" : string.Join(" · ", new[] { told.FellIn is double f ? $"{f.ToString("0.#", Tr)} sn'de" : "", told.MostMobs > 0 ? $"{told.MostMobs} mob" : "", d.Doing }.Where(t => t.Length > 0)),
                    _small, Theme.Muted);
                break;
            default: Cells.Line(g, Ago(d.At), _small, r, Theme.Muted, right: true); break;
        }
    }

    /// <summary>The last half minute: HP, under it the mobs on us; potions drunk and the getting away marked; the story in words.</summary>
    internal sealed class DeathCurve : Drawn
    {
        private DeathNote? _of;
        private DeathStory.Told? _told;
        private int _over = -1;
        private RectangleF _plot;
        public void Show(DeathNote? of, DeathStory.Told? told) { (_of, _told, _over) = (of, told, -1); Invalidate(); }

        private float X(int[] m, int longest) => _plot.Right - m[DeathNote.Ago] / (float)longest * _plot.Width;
        private int Longest => Math.Max(50, _of!.Marks[0][DeathNote.Ago]);

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int over = _of is not { Marks.Length: > 1 } d || e.X < _plot.X - 4 || e.X > _plot.Right + 4 ? -1
                : Enumerable.Range(0, d.Marks.Length).MinBy(i => Math.Abs(X(d.Marks[i], Longest) - e.X));
            if (over != _over)
                (_over, _) = (over, 0);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = -1; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Clear(g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_of is not { } d || _told is not { } told)
                return;
            float k = DeviceDpi / 96f;
            int P(float v) => (int)MathF.Round(v * k);
            using var body = new Font("Segoe UI", 9.25f);
            using var small = new Font("Segoe UI", 8.25f);
            using var tiny = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            int line = body.Height + P(5);
            if (d.Marks.Length < 2)
            {
                float s = P(40);
                Icons.Draw(g, "clock", new RectangleF((Width - s) / 2, P(36), s, s), Color.FromArgb(72, 84, 108), 1.5f);
                TextRenderer.DrawText(g, "Bu ölüm eski günlükten okundu; son saniyeleri tutulmamıştı.\nYeni ölümlerde canın nasıl düştüğü burada görünür.", body,
                    new Rectangle(P(10), P(88), Width - P(20), P(60)), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return;
            }
            // Low: the last facts left out (the numbers above say the same).
            int mobH = P(54), left = P(34), top = P(22), shown = Math.Clamp((Height - top - mobH - P(64 + 70)) / line, 0, told.Facts.Count), words = shown * line + P(4);
            _plot = new RectangleF(left, top, Width - left - P(6), Math.Max(P(60), Height - words - mobH - top - P(64)));
            int longest = Longest;
            float Y(int hp) => _plot.Bottom - Math.Clamp(hp, 0, 100) / 100f * _plot.Height;
            Cells.Line(g, "CAN", tiny, new Rectangle(0, 0, P(100), P(16)), Theme.Faint);
            int legend = Width - P(4);
            Key(g, tiny, ref legend, "kaçış", Color.FromArgb(150, Theme.Yellow), P(8));
            Key(g, tiny, ref legend, "iksir", Theme.Green, P(8));

            // While getting away: the ground lighter.
            using (var away = new SolidBrush(Color.FromArgb(34, Theme.Yellow)))
                for (int i = 0; i + 1 < d.Marks.Length; i++)
                    if (d.Marks[i][DeathNote.Away] == 1)
                        g.FillRectangle(away, X(d.Marks[i], longest), _plot.Y, X(d.Marks[i + 1], longest) - X(d.Marks[i], longest), _plot.Height);
            using (var grid = new Pen(Theme.Border))
                foreach (int at in new[] { 0, 50, 100 })
                {
                    g.DrawLine(grid, _plot.X, Y(at), _plot.Right, Y(at));
                    Cells.Line(g, "%" + at, small, new Rectangle(0, (int)Y(at) - P(8), left - P(6), P(16)), Theme.Faint, right: true);
                }
            PointF[] points = [.. d.Marks.Select(m => new PointF(X(m, longest), Y(m[DeathNote.Hp])))];
            using (var under = new LinearGradientBrush(new RectangleF(_plot.X, _plot.Y - 1, _plot.Width, _plot.Height + 2), Color.FromArgb(70, Theme.Red), Color.FromArgb(8, Theme.Red), 90f))
                g.FillPolygon(under, [new PointF(points[0].X, _plot.Bottom), .. points, new PointF(points[^1].X, _plot.Bottom)]);
            using (var pen = new Pen(Theme.Red, 2 * k) { LineJoin = LineJoin.Round })
                g.DrawLines(pen, points);
            using (var drunk = new SolidBrush(Theme.Green))
                for (int i = 1; i < d.Marks.Length; i++)
                    if (d.Marks[i][DeathNote.Potions] >= 0 && d.Marks[i - 1][DeathNote.Potions] > d.Marks[i][DeathNote.Potions])
                        g.FillEllipse(drunk, points[i].X - 4 * k, points[i].Y - 4 * k, 8 * k, 8 * k);

            // The mobs on us.
            float mobTop = _plot.Bottom + P(30), mobBottom = mobTop + mobH - P(16);
            int most = Math.Max(1, d.Marks.Max(m => m[DeathNote.Mobs]));
            Cells.Line(g, "SALDIRAN MOB", tiny, new Rectangle(0, (int)_plot.Bottom + P(10), P(140), P(16)), Theme.Faint);
            Cells.Line(g, most.ToString(Tr), small, new Rectangle(0, (int)mobTop - P(6), left - P(6), P(16)), Theme.Faint, right: true);
            using (var bar = new SolidBrush(Color.FromArgb(190, Theme.Blue)))
                for (int i = 0; i + 1 < d.Marks.Length; i++)
                    if (d.Marks[i][DeathNote.Mobs] is > 0 and var n)
                    {
                        float x = X(d.Marks[i], longest), h = n / (float)most * (mobBottom - mobTop);
                        g.FillRectangle(bar, x, mobBottom - h, Math.Max(1, X(d.Marks[i + 1], longest) - x - k), h);
                    }
            using (var grid = new Pen(Theme.Border))
                g.DrawLine(grid, _plot.X, mobBottom, _plot.Right, mobBottom);
            Cells.Line(g, $"{longest / 10} sn önce", small, new Rectangle(left, (int)mobBottom + P(4), P(120), P(16)), Theme.Faint);
            Cells.Line(g, "ölüm", small, new Rectangle(Width - P(126), (int)mobBottom + P(4), P(120), P(16)), Theme.Faint, right: true);

            // What was then, under the mouse.
            if (_over >= 0 && _over < d.Marks.Length)
            {
                var m = d.Marks[_over];
                float x = points[_over].X;
                using (var pen = new Pen(Color.FromArgb(130, Theme.Text)))
                    g.DrawLine(pen, x, _plot.Y, x, mobBottom);
                string say = $"{(m[DeathNote.Ago] / 10.0).ToString("0.#", Tr)} sn önce · can %{m[DeathNote.Hp]} · {m[DeathNote.Mobs]} mob" + (m[DeathNote.Potions] >= 0 ? $" · {m[DeathNote.Potions]} iksir" : "");
                int w = TextRenderer.MeasureText(g, say, small, Size.Empty, TextFormatFlags.NoPadding).Width + P(18);
                var box = new RectangleF(Math.Clamp(x - w / 2f, 0, Math.Max(0, Width - w - 1)), _plot.Y + P(4), w, P(24));
                using var path = Theme.RoundRect(box, 6 * k);
                using (var fill = new SolidBrush(Theme.Rail))
                    g.FillPath(fill, path);
                using (var edge = new Pen(Theme.BorderStrong))
                    g.DrawPath(edge, path);
                Cells.Line(g, say, small, Rectangle.Round(RectangleF.Inflate(box, -8 * k, 0)), Theme.Text);
            }

            int y = Height - words;
            foreach (string fact in told.Facts.Take(shown))
            {
                using (var dot = new SolidBrush(Theme.Gold))
                    g.FillEllipse(dot, 2 * k, y + line / 2f - 2.5f * k, 5 * k, 5 * k);
                Cells.Line(g, fact, body, new Rectangle(P(16), y, Width - P(16), line), Theme.Text);
                y += line;
            }
        }

        private static void Key(Graphics g, Font font, ref int right, string text, Color color, int size)
        {
            int w = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding).Width + 3;
            Cells.Line(g, text, font, new Rectangle(right - w, 0, w, size * 2), Theme.Muted);
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, right - w - size - size / 2, size / 2, size, size);
            right -= w + 3 * size;
        }

        /// <summary>For a trial's pictures.</summary>
        internal void Point(int mark) { _over = mark; Invalidate(); }
    }

    // ── What to sell ──

    /// <summary>Whether the bot sells an item to the shop NPC (set by the main window: its settings say).</summary>
    internal static Func<int, bool>? SoldToNpc { get; set; }

    private ComboBox _saleView = null!;
    private ProTable _sell = null!;
    private List<SellList.Row> _sellBag = [], _sellNpc = [], _sellRows = [];
    private bool SellShown => _saleView.SelectedIndex is 1 or 3;

    private void BuildSell()
    {
        _saleView = Choice(_saleFilters);
        _saleView.Items.AddRange(["Satış listesi", "Ne satayım?", "Pazarda satış hızı", "Satıcıya ucuza giden"]);
        _saleView.SelectedIndex = 0;
        _saleView.SelectedIndexChanged += (_, _) => { Arrange(); FillSales(); };
        _sell = new ProTable { EmptyIcon = "bag" };
        _sell.Cell = DrawSell;
        _sell.ItemOf = row => row < _sellRows.Count ? (_sellRows[row].Name, _sellRows[row].Bonuses) : null;
        _sell.Tip = (row, column) => row >= _sellRows.Count ? null : _sellRows[row] is var s && column switch
        {
            0 when s.Bonuses.Length > 0 => s.Name + "\n" + s.Bonuses.Replace(", ", "\n"),
            1 => s.Who,
            3 => s.Sure ? "En ucuz ilanın hemen altı; en ucuz ilan çok uçuksa gerçekten satıldığı fiyat (tanesi)" : "Aynısını satan az: efsunlarına göre tahmin (tanesi)",
            4 => s.PerDay is double d ? $"Pazarda günde {d.ToString("0.#", Tr)} satış görüldü" : "Son 7 günde yeterli satış görülmedi",
            5 when s.BotSells => "Bot bunu çantadan satıcıya bu fiyata satar",
            _ => null,
        } is { } tip ? tip : null;
        _saleCard.Controls.Add(_sell);
    }

    private void SellColumns()
    {
        bool bag = _saleView.SelectedIndex == 1;
        _sell.SetColumns(new("EŞYA", 190, Flex: true, Sorts: false), new(bag ? "KİMDE" : "DÜŞEN", bag ? 170 : 110, Drop: bag ? 1 : 0, Sorts: false), new("ADET", 56, Right: true, Drop: 3, Sorts: false),
            new("KOYULACAK FİYAT", 122, Right: true, Sorts: false), new("NE KADARDA GİDER", 126, Right: true, Sorts: false), new("SATICI VERİR", 98, Right: true, Drop: bag ? 2 : 0, Sorts: false),
            new(bag ? "TOPLAM" : "TANESİNDE FARK", bag ? 88 : 116, Right: true, Sorts: false));
        _sell.EmptyTitle = bag ? "Satılacak eşya yok" : "Böyle bir eşya yok";
        _sell.EmptyText = bag ? "Karakterlerin çantasında pazarda para edecek bir şey görünmüyor." : "Botun satıcıya verdiği eşyalardan pazarda daha pahalıya gideni bulunmadı.";
    }

    private void FillSell(string find)
    {
        SellColumns();
        bool bag = _saleView.SelectedIndex == 1;
        _sellRows = [.. (bag ? _sellBag : _sellNpc).Where(s => find.Length == 0 || new[] { s.Name, s.Bonuses, s.Who }.Any(t => Tr.CompareInfo.IndexOf(t, find, System.Globalization.CompareOptions.IgnoreCase) >= 0))];
        _saleCount.Text = bag ? $"{_sellRows.Count:N0} çeşit eşya · hepsi satılırsa ~{Short(_sellRows.Sum(s => s.Worth))}" : $"{_sellRows.Count:N0} eşya · pazarda satıcının verdiğinden pahalı";
        _sell.SetCount(_sellRows.Count, toTop: true);
    }

    private void DrawSell(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _sellRows.Count)
            return;
        var s = _sellRows[row];
        switch (column)
        {
            case 0:
                int icon = P(32);
                Cells.Item(g, new RectangleF(r.X + 0.5f, r.Y + (r.Height - icon) / 2f, icon, icon), s.Name, s.Vnum, s.Bonuses.Length > 0);
                Cells.Two(g, new Rectangle(r.X + icon + P(9), r.Y, r.Width - icon - P(9), r.Height), s.Name, _name, Theme.Text, s.Bonuses, _small, Color.FromArgb(196, 178, 255));
                break;
            case 1: Cells.Line(g, s.Who, _small, r, Theme.Muted); break;
            case 2: Cells.Line(g, s.Count.ToString("N0", Tr), _body, r, Theme.Text, right: true); break;
            case 3: Cells.Line(g, (s.Sure ? "" : "≈ ") + Short(s.Price), _name, r, Theme.GoldLight, right: true); break;
            case 4:
                if (s.Days is double days)
                    Cells.Pill(g, DaysText(days), _pill, r, days <= 2 ? Theme.Green : days <= 7 ? Theme.Yellow : Theme.Red, right: true);
                else
                    Cells.Line(g, "kayıt az", _small, r, Theme.Faint, right: true);
                break;
            case 5: Cells.Line(g, s.Npc > 0 ? Short(s.Npc) : "—", _body, r, s.BotSells ? Theme.Red : Theme.Muted, right: true); break;
            default: Cells.Line(g, _saleView.SelectedIndex == 1 ? Short(s.Worth) : "+" + Short(s.Price - s.Npc), _name, r, _saleView.SelectedIndex == 1 ? Theme.Text : Theme.Green, right: true); break;
        }
    }
}
