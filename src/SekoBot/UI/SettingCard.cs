using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// A group of settings as a card: its picture and name on top, under it one line for each setting: the name and what it
/// does on the left, its switch / slider / list at the right edge (2026-12-24, the user: "daha derli toplu … her satır çok
/// daha pro"). Before, the settings stood loose on the page and one long text at the bottom explained them all.
/// The card draws the texts itself and places the controls; <see cref="SettingBoard"/> places the cards.
/// </summary>
internal sealed class SettingCard : Card
{
    /// <summary>One line of the card.</summary>
    internal sealed class Row
    {
        public string Title { get; init; } = "";
        /// <summary>What it does, in a few words (under the name).</summary>
        public string Note { get; init; } = "";
        /// <summary>The whole explanation (shown when the mouse is over the line).</summary>
        public string Help { get; init; } = "";
        /// <summary>At the right edge; or across the line (<see cref="Wide"/>).</summary>
        public Control[] Controls { get; init; } = [];
        /// <summary>The controls' width together, in the card's units (0: across the whole line).</summary>
        public float Width { get; init; }
        /// <summary>The controls' height in the card's units.</summary>
        public float Tall { get; init; } = 26;
        /// <summary>The setting counts only when this holds (its texts are dim otherwise).</summary>
        public Func<bool>? When { get; init; }
        public Rectangle Bounds { get; internal set; }
        internal Rectangle TitleAt, NoteAt;
        public bool Wide => Width <= 0;
        public string Tip => Help.Length > 0 ? Help : Note;
    }

    private readonly List<Row> _rows = [];
    private Row? _over, _lit;
    private readonly Fader _hover, _light;
    private System.Windows.Forms.Timer? _lightOff;
    private int _squeeze;

    public SettingCard(string title, string icon, int column)
    {
        Title = title;
        Icon = icon;
        Column = column;
        Font = new Font("Segoe UI", 9f);
        _hover = new Fader(this, 0.12f);
        _light = new Fader(this, 0.25f);
    }

    public string Title { get; }
    public string Icon { get; }
    /// <summary>Not for the mode played in: no place on the page.</summary>
    public bool Off { get; set; }
    /// <summary>0: the left column, 1: the right one, 2: across both.</summary>
    public int Column { get; }
    public IReadOnlyList<Row> Rows => _rows;

    /// <summary>Pixels in a unit (a line of the 9 pt text is 15 units).</summary>
    public float Unit => Font.Height / 15f;

    public Row Add(Row row)
    {
        _rows.Add(row);
        foreach (var control in row.Controls)
        {
            if (control.Parent != this)
                Controls.Add(control);
            if (row.Title.Length > 0 && control is not Button)
                control.AccessibleName = row.Title;
            control.MouseEnter += (_, _) => Over(row);
            control.MouseLeave += (_, _) => { if (!ClientRectangle.Contains(PointToClient(MousePosition))) Over(null); };
            if (control is CheckBox box)
                box.CheckedChanged += (_, _) => Invalidate();
        }
        return row;
    }

    // ── Places ──

    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
    private int Pad => (int)(16 * Unit);
    private int HeadHeight => (int)((_squeeze switch { 0 => 42, 1 => 36, 2 => 34, _ => 32 }) * Unit);

    private Font NoteFont() => new(Font.FontFamily, Math.Max(5f, Font.Size * 0.9f));

    /// <summary>
    /// The card laid out at <paramref name="width"/>: its height. <paramref name="squeeze"/>: 0 roomy, 1 the lines closer,
    /// 2 and 3 closer still, the explanations one line at most (all of it under the mouse); <paramref name="air"/>: pixels added to each line.
    /// </summary>
    public int Arrange(int width, int squeeze, int air, bool place)
    {
        _squeeze = squeeze;
        float u = Unit;
        int y = HeadHeight, pad = Pad, gap = (int)(10 * u);
        using var note = NoteFont();
        foreach (var row in _rows)
        {
            int inner = width - 2 * pad;
            int tall = (int)Math.Round(row.Tall * u);
            int controls = row.Wide ? inner : Math.Min((int)(row.Width * u), (int)(inner * 0.62f));
            int text = row.Wide ? inner : inner - controls - gap;
            int titleH = row.Title.Length == 0 ? 0 : Font.Height + 1;
            int noteH = 0;
            if (row.Note.Length > 0)
            {
                noteH = TextRenderer.MeasureText(row.Note, note, new Size(Math.Max(20, text), 0), Wrap).Height;
                if (squeeze > 1)
                    noteH = Math.Min(noteH, note.Height + 1);
            }
            int words = titleH + noteH;
            int edge = (int)((squeeze switch { 0 => 14, 1 => 9, 2 => 7, _ => 5 }) * u) + air;
            int h = row.Wide ? words + (row.Controls.Length > 0 ? tall + (words > 0 ? (int)(5 * u) : 0) : 0) + edge : Math.Max(words, tall) + edge;
            if (place)
            {
                row.Bounds = new Rectangle((int)(6 * u), y, width - (int)(12 * u), h);
                int top = row.Wide ? y + edge / 2 : y + (h - words) / 2;
                row.TitleAt = new Rectangle(pad, top, text, titleH);
                row.NoteAt = new Rectangle(pad, top + titleH, text, noteH + 1);
                int n = row.Controls.Length, between = (int)(8 * u);
                int left = row.Wide ? pad : width - pad - controls;
                int at = row.Wide ? y + h - edge / 2 - tall : y + (h - tall) / 2;
                for (int i = 0; i < n; i++)
                {
                    int x0 = left + (controls + between) * i / n, x1 = left + (controls + between) * (i + 1) / n - between;
                    row.Controls[i].Bounds = new Rectangle(x0, at, Math.Max(1, x1 - x0), tall);
                }
            }
            y += h;
        }
        return y + (int)(8 * u);
    }

    // ── The mouse: the line under it lit, its explanation shown, a click anywhere on a switch's line switches it ──

    private void Over(Row? row)
    {
        if (row == _over)
            return;
        if (row != null)
        {
            _over = row;
            Cursor = row.Controls is [CheckBox { Enabled: true }] ? Cursors.Hand : Cursors.Default;
            string tip = row.Tip;
            Tips.SetToolTip(this, tip.Length > 0 && (row.Help.Length > 0 || _squeeze > 1) ? tip : null);
        }
        _hover.On = row != null;
        if (row == null)
            _over = null;
        Invalidate();
    }

    private static readonly ProTip Tips = new() { InitialDelay = 450, ReshowDelay = 150 };

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Over(_rows.FirstOrDefault(r => r.Bounds.Contains(e.Location)));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!ClientRectangle.Contains(PointToClient(MousePosition)))
            Over(null);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && _rows.FirstOrDefault(r => r.Bounds.Contains(e.Location)) is { Controls: [CheckBox { Enabled: true } box] })
            box.Checked = !box.Checked;
    }

    /// <summary>The line the search found lit in gold for two seconds.</summary>
    public void Light(Row row)
    {
        _lit = row;
        _light.On = true;
        _lightOff?.Dispose();
        _lightOff = new System.Windows.Forms.Timer { Interval = 2200 };
        _lightOff.Tick += (_, _) => { _lightOff?.Stop(); _light.On = false; };
        _lightOff.Start();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _lightOff?.Dispose();
        base.Dispose(disposing);
    }

    // ── Drawing (also behind the controls on it: the lit line shows through) ──

    protected override void DrawOn(Graphics g, bool texts)
    {
        float u = Unit;
        int pad = Pad, head = HeadHeight;
        // The group's picture in a small gold box, its name beside it.
        float box = 24 * u;
        var at = new RectangleF(pad, (head - box) / 2f + 2 * u, box, box);
        using (var path = Theme.RoundRect(at, 6 * u))
        {
            using var fill = new SolidBrush(Tones.Soft(Theme.Gold, 30));
            g.FillPath(fill, path);
            using var pen = new Pen(Tones.Soft(Theme.Gold, 70));
            g.DrawPath(pen, path);
        }
        Icons.Draw(g, Icon, RectangleF.Inflate(at, -5 * u, -5 * u), Theme.GoldLight, Math.Max(1.2f, 1.6f * u));
        if (texts)
        {
            using var bold = new Font(Font.FontFamily, Font.Size * 1.08f, FontStyle.Bold);
            TextRenderer.DrawText(g, Title, bold, Rectangle.Round(new RectangleF(at.Right + 10 * u, at.Y, Width - at.Right - pad - 10 * u, box)), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        using var note = NoteFont();
        using var line = new Pen(Color.FromArgb(120, Theme.Border));
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (!g.IsVisible(row.Bounds))
                continue;
            // (No line over a plain text or a row of buttons: they belong to what is above.)
            if (i > 0 && row.Title.Length > 0)
                g.DrawLine(line, pad, row.Bounds.Y, Width - pad, row.Bounds.Y);
            float lit = row == _lit ? _light.Eased : 0, over = row == _over ? _hover.Eased : 0;
            if (lit > 0.01f || over > 0.01f)
            {
                using var path = Theme.RoundRect(RectangleF.Inflate(row.Bounds, 0, -1.5f * u), 7 * u);
                using var fill = new SolidBrush(lit > 0.01f ? Color.FromArgb((int)(46 * lit), Theme.Gold) : Color.FromArgb((int)(13 * over), Color.White));
                g.FillPath(fill, path);
                if (lit > 0.01f)
                {
                    using var pen = new Pen(Color.FromArgb((int)(190 * lit), Theme.Gold));
                    g.DrawPath(pen, path);
                }
            }
            if (!texts)
                continue;
            bool counts = row.When?.Invoke() != false;
            TextRenderer.DrawText(g, row.Title, Font, row.TitleAt, counts ? Theme.Text : Theme.Faint,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl);
            if (row.Note.Length > 0)
                TextRenderer.DrawText(g, row.Note, note, row.NoteAt, counts ? Theme.Muted : Theme.Faint, Wrap | TextFormatFlags.EndEllipsis);
            // More to read under the mouse: a small ⓘ after the name.
            if (row.Help.Length > 0 && row.Title.Length > 0)
            {
                int w = TextRenderer.MeasureText(row.Title, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.TextBoxControl).Width;
                float d = 11 * u, x = row.TitleAt.X + w + 3 * u, yy = row.TitleAt.Y + (row.TitleAt.Height - d) / 2f;
                if (x + d <= row.TitleAt.Right)
                {
                    using var ring = new Pen(over > 0.01f ? Theme.GoldLight : Theme.Faint, Math.Max(1f, u));
                    g.DrawEllipse(ring, x, yy, d, d);
                    using var dot = new SolidBrush(ring.Color);
                    g.FillEllipse(dot, x + d / 2 - 0.8f * u, yy + 2.4f * u, 1.6f * u, 1.6f * u);
                    g.FillRectangle(dot, x + d / 2 - 0.7f * u, yy + 4.8f * u, 1.4f * u, 3.8f * u);
                }
            }
        }
    }
}

/// <summary>A settings page's cards placed: two columns ending on one line, the wide ones across.</summary>
internal static class SettingBoard
{
    public static void Arrange(Panel page)
    {
        foreach (var card in page.Controls.OfType<SettingCard>())
            card.Visible = !card.Off;
        var cards = page.Controls.OfType<SettingCard>().Where(c => !c.Off).ToList();
        if (cards.Count == 0 || page.Width < 40)
            return;
        page.SuspendLayout();
        page.AutoScroll = false;
        int gap = (int)Math.Round(12 * cards[0].Unit);
        int width = page.Width, squeeze = 0;
        // The columns above a wide card, then the wide card, and so on.
        var bands = new List<List<SettingCard>>();
        foreach (var card in cards)
        {
            if (bands.Count == 0 || card.Column == 2 || bands[^1][0].Column == 2)
                bands.Add([]);
            bands[^1].Add(card);
        }
        int ColumnWidth() => (width - gap) / 2;
        int ColumnHeight(List<SettingCard> column) => column.Sum(c => c.Arrange(ColumnWidth(), squeeze, 0, false)) + gap * Math.Max(0, column.Count - 1);
        List<SettingCard> Side(List<SettingCard> band, int side) => [.. band.Where(c => c.Column == side)];
        int BandHeight(List<SettingCard> band) => band[0].Column == 2 ? band[0].Arrange(width, squeeze, 0, false)
            : Math.Max(ColumnHeight(Side(band, 0)), ColumnHeight(Side(band, 1)));
        int Total() => bands.Sum(BandHeight) + gap * (bands.Count - 1);
        while (squeeze < 3 && Total() > page.Height)
            squeeze++;
        bool scrolls = Total() > page.Height;
        if (scrolls)
        {
            // It scrolls anyway: the explanations whole again.
            squeeze = 1;
            width -= SystemInformation.VerticalScrollBarWidth + 4;
        }
        int y = 0;
        foreach (var band in bands)
        {
            int high = BandHeight(band);
            if (band[0].Column == 2)
            {
                band[0].Arrange(width, squeeze, 0, true);
                band[0].Bounds = new Rectangle(0, y, width, high);
            }
            else
                for (int side = 0; side < 2; side++)
                {
                    var column = Side(band, side);
                    if (column.Count == 0)
                        continue;
                    // The shorter column's lines a little further apart, what is left under its last card.
                    int lines = Math.Max(1, column.Sum(c => c.Rows.Count));
                    int air = Math.Min((int)(16 * cards[0].Unit), (high - ColumnHeight(column)) / lines);
                    int top = y, w = ColumnWidth(), x = side == 0 ? 0 : width - w;
                    foreach (var card in column)
                    {
                        int h = card.Arrange(w, squeeze, air, true);
                        if (card == column[^1])
                            h = y + high - top;
                        card.Bounds = new Rectangle(x, top, w, h);
                        top += h + gap;
                    }
                }
            y += high + gap;
        }
        page.HorizontalScroll.Maximum = 0;
        page.HorizontalScroll.Visible = false;
        page.AutoScroll = scrolls;
        page.ResumeLayout(true);
        page.Invalidate(true);
    }
}

/// <summary>The window's tips in the dark look, long ones over several lines (Windows' own were white, one line across the screen).</summary>
internal sealed class ProTip : ToolTip
{
    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

    public ProTip()
    {
        OwnerDraw = true;
        AutoPopDelay = 30000;
        Popup += (_, e) =>
        {
            float k = (e.AssociatedControl?.DeviceDpi ?? 96) / 96f;
            using var font = new Font("Segoe UI", 9f);
            string text = e.AssociatedControl == null ? "" : GetToolTip(e.AssociatedControl) ?? "";
            var size = TextRenderer.MeasureText(text, font, new Size((int)(360 * k), 0), Wrap);
            e.ToolTipSize = new Size(size.Width + (int)(24 * k), size.Height + (int)(16 * k));
        };
        Draw += (_, e) =>
        {
            float k = (e.AssociatedControl?.DeviceDpi ?? 96) / 96f;
            using var font = new Font("Segoe UI", 9f);
            using (var fill = new SolidBrush(Theme.Secondary))
                e.Graphics.FillRectangle(fill, e.Bounds);
            using (var pen = new Pen(Theme.BorderStrong))
                e.Graphics.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
            using (var gold = new SolidBrush(Theme.Gold))
                e.Graphics.FillRectangle(gold, e.Bounds.X, e.Bounds.Y, Math.Max(2, (int)(3 * k)), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, font, Rectangle.Inflate(e.Bounds, -(int)(11 * k), -(int)(8 * k)), Theme.Text, Wrap);
        };
    }
}
