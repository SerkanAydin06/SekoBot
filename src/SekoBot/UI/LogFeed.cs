using System.Drawing.Drawing2D;
using System.Globalization;

namespace SekoBot.UI;

/// <summary>
/// A bot's log drawn by hand: a coloured sign (or the item's picture) for each line, the time, a short sentence; the same
/// thing told again in a row counted in one line; a strip at each hour with what happened in it. A line clicked opens: what it
/// means in plain words and its technical rest. It follows the newest line until scrolled up; then new ones only tell how
/// many they are. Only the lines in view are measured and drawn.
/// </summary>
internal sealed class LogFeed : Drawn
{
    private const int Keep = 1500;
    private sealed class Row
    {
        public required LogStory Story;
        public string Bot = "";
        public int Times = 1;
        public DateTime First;
        public bool Head, Open;
        public string HeadText = "";
        public float Height = -1;
    }

    private readonly List<(LogStory Story, string Bot)> _all = [];
    private readonly List<Row> _rows = [];
    private LogFilter _filter = LogFilter.All[0];
    private string _find = "";
    private bool _details;
    private float _up; // pixels above the newest line
    private int _fresh; // came while scrolled up
    private Row? _over;
    private RectangleF _thumb, _toEnd;
    private bool _dragging;
    private float _dragY, _dragUp, _tall, _mostUp;
    private readonly List<(Row Row, RectangleF Box)> _shown = [];
    private Font? _small, _bold, _tiny;
    private static readonly CultureInfo Turkish = new("tr-TR");

    /// <summary>Several bots together: whose line it is, in its own colour.</summary>
    public Func<string, Color>? BotColor { get; set; }
    public string EmptyText { get; set; } = "Henüz satır yok.";
    public int Count => _rows.Count(r => !r.Head);

    public LogFeed()
    {
        SetStyle(ControlStyles.Selectable, true);
        Font = new Font("Segoe UI", 9f);
        BackColor = Theme.Surface;
        var menu = new ContextMenuStrip { BackColor = Theme.Secondary, ForeColor = Theme.Text, ShowImageMargin = false, Renderer = new ToolStripProfessionalRenderer(new Dark()) { RoundedEdges = false } };
        ToolStripMenuItem one = new("Satırı kopyala"), many = new("Görünen bütün satırları kopyala");
        one.ForeColor = many.ForeColor = Theme.Text;
        one.Click += (_, _) => { if (_menuRow is { } row) Copy([row]); };
        many.Click += (_, _) => Copy(_rows.Where(r => !r.Head));
        menu.Items.AddRange([one, many]);
        menu.Opening += (_, e) =>
        {
            _menuRow = At(PointToClient(Cursor.Position));
            one.Enabled = _menuRow != null;
            e.Cancel = _rows.Count == 0;
        };
        ContextMenuStrip = menu;
    }

    private Row? _menuRow;

    private sealed class Dark : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Secondary;
        public override Color MenuItemSelected => Theme.SecondaryHover;
        public override Color MenuItemBorder => Theme.BorderStrong;
        public override Color MenuBorder => Theme.BorderStrong;
    }

    private static void Copy(IEnumerable<Row> rows)
    {
        string text = string.Join(Environment.NewLine, rows.Select(r => $"{r.Story.At:yyyy-MM-dd HH:mm:ss} {(r.Bot.Length > 0 ? r.Bot + ": " : "")}{r.Story.Full}{(r.Times > 1 ? $" (×{r.Times})" : "")}"));
        try { if (text.Length > 0) Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { } // another program holds the clipboard
    }

    // ── Lines ──

    public void Add(IEnumerable<LogStory> stories, string bot = "")
    {
        int before = _all.Count;
        _all.AddRange(stories.Select(s => (s, bot)));
        if (_all.Count == before)
            return;
        bool apart = _all.Count > Keep + 300;
        if (apart)
            _all.RemoveRange(0, _all.Count - Keep);
        // Several bots' lines come one bot after the other: put in their time's order.
        for (int i = Math.Max(1, before); !apart && i < _all.Count; i++)
            apart = _all[i].Story.At < _all[i - 1].Story.At && bot.Length > 0;
        if (apart)
        {
            if (bot.Length > 0)
                _all.Sort((a, b) => a.Story.At.CompareTo(b.Story.At));
            Again(stay: true);
            return;
        }
        float grew = 0;
        foreach (var (story, whose) in _all.Skip(before).Where(x => Wanted(x.Story)))
            grew += Put(story, whose);
        if (_up > 0)
            _up += grew;
        Invalidate();
    }

    public void Show(LogFilter filter, bool details, string find)
    {
        find = find.Trim();
        if (filter == _filter && details == _details && find == _find)
            return;
        (_filter, _details, _find) = (filter, details, find);
        Again(stay: false);
    }

    public void Clear()
    {
        _all.Clear();
        Again(stay: false);
    }

    private bool Wanted(LogStory s) =>
        (_details || s.Topic != LogTopic.Detail) && _filter.Takes(s)
        && (_find.Length == 0 || Turkish.CompareInfo.IndexOf(s.Full, _find, CompareOptions.IgnoreCase) >= 0);

    private void Again(bool stay)
    {
        _rows.Clear();
        foreach (var (story, bot) in _all)
            if (Wanted(story))
                Put(story, bot, measure: false);
        _over = null;
        if (!stay)
            (_up, _fresh) = (0, 0);
        Invalidate();
    }

    /// <summary>A line at the end; told how many pixels the list grew (only when scrolled up: else nobody asks).</summary>
    private float Put(LogStory story, string bot, bool measure = true)
    {
        bool ask = measure && _up > 0;
        if (_rows.Count > 0 && _rows[^1] is { Head: false } last && last.Bot == bot && last.Story.Topic == story.Topic && last.Story.Same == story.Same
            && story.At - last.Story.At < TimeSpan.FromMinutes(10))
        {
            float was = ask ? Tall(last) : 0;
            last.Times++;
            last.Story = story;
            last.Height = -1;
            return ask ? Tall(last) - was : 0;
        }
        float grew = 0;
        if (_rows.Count == 0 || _rows[^1].Story.At is var at && (at.Date != story.At.Date || at.Hour != story.At.Hour))
        {
            var head = new Row { Story = story, Head = true, First = story.At, HeadText = HeadText(story.At) };
            _rows.Add(head);
            grew += ask ? Tall(head) : 0;
        }
        var row = new Row { Story = story, Bot = bot, First = story.At };
        _rows.Add(row);
        if (ask)
            _fresh++;
        return grew + (ask ? Tall(row) : 0);
    }

    private static string HeadText(DateTime at) =>
        (at.Date == DateTime.Today ? "Bugün" : at.Date == DateTime.Today.AddDays(-1) ? "Dün" : at.ToString("d MMMM", Turkish)) + $"  {at:HH}:00";

    /// <summary>What happened in the hour after this strip, shortly.</summary>
    private string Hour(int head)
    {
        int special = 0, dead = 0, trouble = 0, shops = 0, said = 0;
        for (int i = head + 1; i < _rows.Count && !_rows[i].Head; i++)
            switch (_rows[i].Story.Topic)
            {
                case LogTopic.Special when _rows[i].Story.Title.StartsWith("Yere düştü", StringComparison.Ordinal): special += _rows[i].Times; break;
                case LogTopic.Death when _rows[i].Story.Full.Contains("öldü", StringComparison.Ordinal): dead += _rows[i].Times; break;
                case LogTopic.Trouble: trouble += _rows[i].Times; break;
                case LogTopic.Market when _rows[i].Story.Title.Contains("ürün, en pahalısı", StringComparison.Ordinal): shops += _rows[i].Times; break;
                case LogTopic.Message: said += _rows[i].Times; break;
            }
        return string.Join("  ·  ", new[]
        {
            shops > 0 ? $"{shops} dükkân" : "", special > 0 ? $"{special} değerli eşya" : "", said > 0 ? $"{said} mesaj" : "",
            dead > 0 ? $"{dead} ölüm" : "", trouble > 0 ? $"{trouble} sorun" : "",
        }.Where(t => t.Length > 0));
    }

    // ── Measures ──

    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;

    private Font Small => _small ??= Sized(0.89f);
    private Font Bold => _bold ??= new Font("Segoe UI Semibold", Font.Size);
    private Font Tiny => _tiny ??= new Font("Segoe UI Semibold", Math.Max(5.5f, Font.Size * 0.78f));

    protected override void OnFontChanged(EventArgs e)
    {
        _small = _bold = _tiny = null;
        Forget();
        base.OnFontChanged(e);
    }

    protected override void OnResize(EventArgs e)
    {
        if (Width != _measuredFor)
            Forget();
        _measuredFor = Width;
        base.OnResize(e);
    }

    private int _measuredFor = -1;

    private void Forget()
    {
        foreach (var row in _rows)
            row.Height = -1;
    }

    private float SignW => 34 * U;
    private float TimeW => 38 * U;
    private float RightPad => 14 * U;
    private int TextWidth => (int)Math.Max(40, Width - SignW - RightPad - 13 * U);

    /// <summary>The first line leaves room for the time (and how many times) at its right end.</summary>
    private float Tall(Row row)
    {
        if (row.Height >= 0)
            return row.Height;
        if (row.Head)
            return row.Height = 30 * U;
        int w = TextWidth;
        float h = 7 * U + High(row.Story.Title, Font, (int)(w - TimeW));
        if (row.Bot.Length > 0)
            h += Tiny.Height + 1 * U;
        if (row.Open)
        {
            h += 6 * U;
            if (row.Story.Means.Length > 0)
                h += High(row.Story.Means, Small, w - (int)(16 * U)) + 14 * U;
            if (Extra(row) is { Length: > 0 } extra)
                h += High(extra, Small, w) + 4 * U;
        }
        return row.Height = Math.Max(26 * U, h + 5 * U);
    }

    private static string Extra(Row row) =>
        (row.Story.Rest + "\n" + (row.Times > 1 ? $"{row.Times} kez: ilki {row.First:HH:mm:ss}, sonuncusu {row.Story.At:HH:mm:ss}" : $"Saat {row.Story.At:HH:mm:ss}")).Trim();

    private static int High(string text, Font font, int width) =>
        text.Length == 0 ? 0 : TextRenderer.MeasureText(text, font, new Size(Math.Max(20, width), int.MaxValue), Wrap).Height;

    // ── The mouse ──

    private Row? At(Point p) => p.X >= Width - RightPad + 2 ? null : _shown.FirstOrDefault(s => s.Box.Contains(p) && !s.Row.Head).Row;

    private void Scroll(float up)
    {
        _up = Math.Clamp(up, 0, Math.Max(0, _mostUp));
        if (_up < 1)
            (_up, _fresh) = (0, 0);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Scroll(_up + e.Delta / 120f * 66 * U);
        if (e is HandledMouseEventArgs handled)
            handled.Handled = true;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        // The wheel goes to the list under the mouse (not into another window, not while something is typed).
        if (Form.ActiveForm == FindForm() && FindForm()?.ActiveControl is not TextBoxBase)
            Focus();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging)
        {
            float room = Height - _thumb.Height;
            Scroll(_dragUp - (e.Y - _dragY) / Math.Max(1, room) * _mostUp);
            return;
        }
        var over = _toEnd.Contains(e.Location) ? null : At(e.Location);
        Cursor = over != null || _toEnd.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        if (over != _over)
        {
            _over = over;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _over = null;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _thumb.Height > 0 && e.X >= Width - RightPad)
        {
            if (!RectangleF.Inflate(_thumb, 6, 2).Contains(e.Location)) // the bar clicked beside its thumb: there
                Scroll((1 - (e.Y - _thumb.Height / 2) / Math.Max(1, Height - _thumb.Height)) * _mostUp);
            (_dragging, _dragY, _dragUp) = (true, e.Y, _up);
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool dragged = _dragging;
        _dragging = false;
        if (!dragged && e.Button == MouseButtons.Left)
        {
            if (_toEnd.Contains(e.Location))
                Scroll(0);
            else if (At(e.Location) is { } row)
            {
                float was = Tall(row);
                row.Open = !row.Open;
                row.Height = -1;
                // The line clicked stays where it is: what it opens goes down from it.
                if (_mostUp > 0 && _up > 0)
                    _up = Math.Max(0, _up + Tall(row) - was);
                Invalidate();
            }
        }
        base.OnMouseUp(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        float? to = e.KeyCode switch
        {
            Keys.Up => _up + 40 * U, Keys.Down => _up - 40 * U, Keys.PageUp => _up + Height * 0.9f, Keys.PageDown => _up - Height * 0.9f,
            Keys.Home => _mostUp, Keys.End => 0, _ => null,
        };
        if (to is float up)
        {
            Scroll(up);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    // ── Drawing ──

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor.A == 255 ? BackColor : Theme.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        _shown.Clear();
        _thumb = _toEnd = RectangleF.Empty;
        if (_rows.Count == 0)
        {
            string text = _all.Count == 0 ? EmptyText : _find.Length > 0 ? $"\"{_find}\" geçen satır yok." : "Bu süzgeçte satır yok.";
            Icons.Draw(g, _find.Length > 0 ? "search" : "list", new RectangleF((Width - 30 * U) / 2, Height / 2f - 36 * U, 30 * U, 30 * U), Theme.BorderStrong);
            TextRenderer.DrawText(g, text, Font, new Rectangle(8, Height / 2, Width - 16, (int)(40 * U)), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        // How tall it all is: the lines measured so far, the others by their average.
        float known = 0;
        int measured = 0;
        foreach (var row in _rows)
            if (row.Height >= 0)
            {
                known += row.Height;
                measured++;
            }
        if (_rows.Count - measured is > 0 and < 60)
            (known, measured) = (_rows.Sum(Tall), _rows.Count);
        _tall = known + (_rows.Count - measured) * (measured > 0 ? known / measured : 36 * U);
        _mostUp = Math.Max(0, _tall - Height + 6 * U);
        _up = Math.Min(_up, _mostUp);
        bool few = _tall < Height && measured == _rows.Count;
        if (few)
        {
            float top = 2 * U;
            for (int i = 0; i < _rows.Count; i++)
                top += Place(g, i, top);
        }
        else
        {
            // From the newest up to the top edge.
            float bottom = Height - 4 * U + _up;
            int i = _rows.Count - 1;
            for (; i >= 0 && bottom > 0; i--)
            {
                float top = bottom - Tall(_rows[i]);
                if (top < Height)
                    Place(g, i, top);
                bottom = top;
            }
            if (i < 0 && bottom > 2 * U && _up > 0)
            {
                _up = Math.Max(0, _up - bottom + 2 * U); // guessed too tall: the oldest line at the top edge
                BeginInvoke(Invalidate);
            }
        }
        if (_mostUp > 0)
        {
            float size = Math.Max(28 * U, Height * Height / Math.Max(_tall, 1)), at = (Height - size) * (1 - _up / _mostUp);
            _thumb = new RectangleF(Width - 8 * U, at, 5 * U, size);
            using var path = Theme.RoundRect(_thumb, _thumb.Width / 2);
            using var fill = new SolidBrush(_dragging ? Theme.Gold : Theme.BorderStrong);
            g.FillPath(fill, path);
        }
        if (_up > 0)
        {
            string text = _fresh > 0 ? $"{_fresh} yeni satır" : "En yeniye dön";
            int w = TextRenderer.MeasureText(text, Bold, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(40 * U), h = (int)(26 * U);
            _toEnd = new RectangleF((Width - w) / 2f, Height - h - 10 * U, w, h);
            using var path = Theme.RoundRect(_toEnd, h / 2f);
            Fx.Surface(g, path, _toEnd, _fresh > 0 ? Theme.Gold : Theme.SecondaryHover);
            var ink = _fresh > 0 ? Theme.OnGold : Theme.Text;
            Icons.Draw(g, "down", new RectangleF(_toEnd.X + 9 * U, _toEnd.Y + 6 * U, 14 * U, 14 * U), ink, 2.4f);
            TextRenderer.DrawText(g, text, Bold, new Rectangle((int)(_toEnd.X + 27 * U), (int)_toEnd.Y, w, h), ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    private float Place(Graphics g, int index, float top)
    {
        var row = _rows[index];
        float tall = Tall(row);
        var box = new RectangleF(0, top, Width - RightPad, tall);
        _shown.Add((row, box));
        if (row.Head)
        {
            DrawHead(g, row, index, box);
            return tall;
        }
        var story = row.Story;
        var (_, icon, color) = LogStory.Look(story.Topic);
        bool strong = story.Important, over = row == _over;
        // The important ones on a card of their colour, an opened or pointed one lifted.
        if (strong || over || row.Open)
        {
            var card = RectangleF.Inflate(box, -4 * U, -1.5f * U);
            using var path = Theme.RoundRect(card, 6 * U);
            using var fill = new SolidBrush(row.Open ? Fx.Mix(Theme.Secondary, color, 0.07f) : over ? Theme.Secondary : Fx.Mix(Theme.Surface, color, 0.075f));
            g.FillPath(fill, path);
            if (strong)
            {
                using var edge = new SolidBrush(Color.FromArgb(210, color));
                g.FillRectangle(edge, card.X, card.Y + 5 * U, 2.5f * U, card.Height - 10 * U);
            }
        }
        // Its sign: the item's own picture where there is one.
        float s = 21 * U;
        var sign = new RectangleF(9 * U, top + 4 * U, s, s);
        var picture = story.Item.Length > 0 ? ItemArt.Picture(story.Item) : null;
        using (var path = Theme.RoundRect(sign, 6 * U))
        using (var fill = new SolidBrush(picture != null ? Theme.Inset : Color.FromArgb(strong ? 52 : 30, color)))
        {
            g.FillPath(fill, path);
            if (picture != null)
            {
                float k = Math.Min((s - 3 * U) / picture.Width, (s - 3 * U) / picture.Height), w = picture.Width * k, h = picture.Height * k;
                var mode = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(picture, sign.X + (s - w) / 2, sign.Y + (s - h) / 2, w, h);
                g.InterpolationMode = mode;
                using var pen = new Pen(Color.FromArgb(120, color));
                g.DrawPath(pen, path);
            }
            else
                Icons.Draw(g, icon, RectangleF.Inflate(sign, -4.5f * U, -4.5f * U), color, 2f);
        }
        int x = (int)(SignW + 3 * U), width = TextWidth;
        float y = top + 6 * U;
        // The time, and how many times, at the right.
        var timeBox = new Rectangle((int)(Width - RightPad - TimeW - 9 * U), (int)y, (int)TimeW, Font.Height);
        TextRenderer.DrawText(g, story.At.ToString("HH:mm"), Small, timeBox, Theme.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (row.Times > 1)
        {
            string times = "×" + row.Times;
            int w = TextRenderer.MeasureText(times, Tiny, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(8 * U);
            // Under the time when there is a second line, else in the sign's corner.
            var badge = tall > 40 * U ? new RectangleF(timeBox.Right - w, timeBox.Bottom + 1 * U, w, Tiny.Height + 1) : new RectangleF(sign.Right - w * 0.6f, sign.Bottom - Tiny.Height * 0.8f, w, Tiny.Height);
            using (var path = Theme.RoundRect(badge, badge.Height / 2))
            using (var fill = new SolidBrush(Theme.BorderStrong))
                g.FillPath(fill, path);
            TextRenderer.DrawText(g, times, Tiny, Rectangle.Round(badge), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        if (row.Bot.Length > 0)
        {
            TextRenderer.DrawText(g, row.Bot, Tiny, new Point(x, (int)(y - 1 * U)), BotColor?.Invoke(row.Bot) ?? Theme.GoldLight, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            y += Tiny.Height + 1 * U;
        }
        var ink = story.Topic switch
        {
            LogTopic.Death => Theme.Red,
            LogTopic.Trouble when strong => Theme.Yellow,
            _ => strong || row.Open ? Theme.Text : Theme.Muted,
        };
        int titleW = (int)(width - TimeW), titleH = High(story.Title, Font, titleW);
        TextRenderer.DrawText(g, story.Title, Font, new Rectangle(x, (int)y, titleW, titleH + 2), ink, Wrap);
        y += titleH;
        if (row.Open)
        {
            y += 6 * U;
            if (story.Means is { Length: > 0 } means)
            {
                int inside = width - (int)(16 * U), h = High(means, Small, inside);
                var note = new RectangleF(x, y, width, h + 10 * U);
                using (var path = Theme.RoundRect(note, 6 * U))
                using (var fill = new SolidBrush(Theme.Inset))
                    g.FillPath(fill, path);
                TextRenderer.DrawText(g, means, Small, new Rectangle((int)(x + 8 * U), (int)(y + 5 * U), inside, h + 2), Theme.GoldLight, Wrap);
                y += note.Height + 4 * U;
            }
            string extra = Extra(row);
            TextRenderer.DrawText(g, extra, Small, new Rectangle(x, (int)y, width, High(extra, Small, width) + 2), Theme.Faint, Wrap);
        }
        return tall;
    }

    private void DrawHead(Graphics g, Row row, int index, RectangleF box)
    {
        int y = (int)(box.Y + box.Height / 2), x = (int)(10 * U);
        int w = TextRenderer.MeasureText(row.HeadText, Bold, Size.Empty, TextFormatFlags.NoPadding).Width;
        const TextFormatFlags Mid = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, row.HeadText, Bold, new Rectangle(x, (int)box.Y, w + 4, (int)box.Height), Theme.GoldLight, Mid);
        string sum = Hour(index);
        int room = (int)box.Right - x - w - (int)(16 * U), sw = sum.Length == 0 ? 0 : Math.Min(room, TextRenderer.MeasureText(sum, Small, Size.Empty, TextFormatFlags.NoPadding).Width);
        if (sw > 0)
            TextRenderer.DrawText(g, sum, Small, new Rectangle((int)box.Right - sw - 4, (int)box.Y, sw + 2, (int)box.Height), Theme.Faint, Mid);
        int from = x + w + (int)(8 * U), to = (int)box.Right - sw - (int)(12 * U);
        if (to > from)
        {
            using var pen = new Pen(Theme.Border);
            g.DrawLine(pen, from, y, to, y);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            ContextMenuStrip?.Dispose();
        base.Dispose(disposing);
    }
}
