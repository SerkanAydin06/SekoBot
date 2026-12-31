using System.Drawing.Drawing2D;
using System.Globalization;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>The center's messages: who wrote to which bot on the left, what was said on the right, an answer written from here
/// (over the same way as Telegram's "yaz").</summary>
internal sealed class TalksPage : Panel
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private readonly string _folder;
    private readonly CenterForm.Links _links;
    private readonly Action<int> _unread;
    private readonly Talks _talks = new();
    private readonly Talks.Marks _marks;
    private readonly string _marksFile;
    private readonly Card _listCard = new(), _talkCard = new();
    private readonly ProTable _list;
    private readonly TextBox _find, _words;
    private readonly Field _findBox, _wordsBox;
    private readonly Toggle _near;
    private readonly ProButton _send;
    private readonly Bubbles _bubbles;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private readonly Font _bold = new("Segoe UI", 9.75f, FontStyle.Bold), _small = new("Segoe UI", 8.25f), _tiny = new("Segoe UI", 7.5f, FontStyle.Bold);
    private readonly Dictionary<string, List<Waiting>> _waiting = new(StringComparer.OrdinalIgnoreCase);
    private List<Talk> _rows = [];
    private List<string> _bots = [];
    private Talk? _open;
    private bool _looking, _loaded;

    /// <summary>An answer on its way: till the bot's log says it went.</summary>
    internal sealed class Waiting
    {
        public required DateTime At { get; init; }
        public required string Text { get; init; }
        public string Problem { get; set; } = "";
    }

    internal static readonly TimeSpan GivenUp = TimeSpan.FromMinutes(4);

    internal TalksPage(string folder, CenterForm.Links links, Action<int> unread)
    {
        (_folder, _links, _unread) = (folder, links, unread);
        _marksFile = Path.Combine(Path.GetDirectoryName(folder) ?? folder, Talks.ReadFile);
        _marks = Talks.Marks.Load(_marksFile, DateTime.Now);
        BackColor = Theme.Background;
        DoubleBuffered = true;
        Controls.Add(_listCard);
        Controls.Add(_talkCard);
        _find = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9.5f), PlaceholderText = "Kişi ya da söz ara…" };
        _listCard.Controls.Add(_findBox = new Field(_find));
        _near = new Toggle { Text = "Yanımızda yazılanlar da", Checked = true, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9f) };
        _listCard.Controls.Add(_near);
        _list = new ProTable { Header = false, RowUnits = 58, EmptyIcon = "chat", EmptyTitle = "Mesaj yok", EmptyText = "Bir oyuncu botlardan birine yazınca burada görünür." };
        _list.SetColumns(new ProTable.Column("KİŞİ", 200, Flex: true));
        _list.Cell = DrawTalk;
        _list.Picked += row => { if (row < _rows.Count) Open(_rows[row]); };
        _listCard.Controls.Add(_list);
        _bubbles = new Bubbles();
        _talkCard.Controls.Add(_bubbles);
        _words = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10.5f), PlaceholderText = "Cevap yaz, Enter ile gönder…", MaxLength = 200 };
        _talkCard.Controls.Add(_wordsBox = new Field(_words));
        _send = new ProButton { Text = "Gönder", Icon = "chat", Kind = ButtonKind.Gold, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        _talkCard.Controls.Add(_send);
        _talkCard.Paint += (_, e) => DrawHead(e.Graphics);
        _send.Click += (_, _) => Send();
        _words.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter)
                return;
            e.SuppressKeyPress = true;
            Send();
        };
        _find.TextChanged += (_, _) => Fill();
        _near.CheckedChanged += (_, _) => Fill();
        _timer.Tick += async (_, _) => await Background.StepAsync("Konuşmalar sayfası", LookAsync);
        Resize += (_, _) => Arrange();
        VisibleChanged += (_, _) => { if (Visible) { MarkRead(); Fill(); } };
        Open(null);
    }

    /// <summary>Begins to watch the logs (also while another page shows: the menu says how many are new).</summary>
    internal void Begin()
    {
        Background.Forget(LookAsync(), "Konuşmalar sayfası");
        _timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _bold.Dispose();
            _small.Dispose();
            _tiny.Dispose();
        }
        base.Dispose(disposing);
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private void Arrange()
    {
        int w = Width, h = Height, gap = P(10);
        if (w < 100 || h < 100 || _bubbles == null)
            return;
        SuspendLayout();
        int left = Math.Clamp((int)(w * 0.3f), P(270), P(400)), pad = P(12), row = P(34);
        _listCard.SetBounds(gap, gap, left, h - 2 * gap);
        _findBox.SetBounds(pad, pad, left - 2 * pad, row);
        _near.SetBounds(pad, pad + row + P(6), left - 2 * pad, P(26));
        int top = pad + row + P(38);
        _list.SetBounds(P(6), top, left - P(12), _listCard.Height - top - P(8));
        int right = w - left - 3 * gap;
        _talkCard.SetBounds(left + 2 * gap, gap, right, h - 2 * gap);
        int head = P(58), foot = _open == null ? 0 : P(40) + pad, sendW = P(110);
        _bubbles.SetBounds(P(8), head, right - P(16), Math.Max(10, _talkCard.Height - head - foot - P(8)));
        _wordsBox.SetBounds(pad, _talkCard.Height - pad - P(38), right - 2 * pad - sendW - P(8), P(38));
        _send.SetBounds(right - pad - sendW, _talkCard.Height - pad - P(38), sendW, P(38));
        ResumeLayout(true);
        _talkCard.Invalidate();
    }

    internal async Task LookAsync()
    {
        if (_looking || IsDisposed)
            return;
        _looking = true;
        try
        {
            var now = DateTime.Now;
            var (any, bots) = await Task.Run(() => (_talks.Look(_folder, now), BotLogReader.Keys(_folder, TelegramHub.Late)));
            if (IsDisposed)
                return;
            bool changed = any || !_loaded || !bots.SequenceEqual(_bots);
            (_bots, _loaded) = (bots, true);
            foreach (var (key, list) in _waiting)
                foreach (var w in list.Where(w => w.Problem.Length == 0 && now - w.At > GivenUp))
                {
                    w.Problem = "Gittiği duyulmadı; oyunda kontrol et.";
                    changed = true;
                }
            if (!changed)
                return;
            MarkRead();
            Fill();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { _looking = false; }
    }

    private bool Seen => Visible && FindForm() is { Visible: true } form && form.WindowState != FormWindowState.Minimized && Form.ActiveForm == form;

    /// <summary>The talk open in front of the user is read.</summary>
    private void MarkRead()
    {
        if (_open == null || !Seen || _marks.New(_open) == 0)
            return;
        _marks.Read[_open.Key] = _open.Last;
        _marks.Save(_marksFile);
    }

    private void Fill()
    {
        string find = _find.Text.Trim();
        bool Fits(Talk t) => find.Length == 0 || t.Who.Contains(find, StringComparison.CurrentCultureIgnoreCase) || t.Bot.Contains(find, StringComparison.CurrentCultureIgnoreCase)
            || t.Lines.Any(l => l.Text.Contains(find, StringComparison.CurrentCultureIgnoreCase));
        _rows = [.. _talks.All.Where(t => t == _open || (_near.Checked || t.Lines.Any(l => l.Kind != TalkKind.Near)) && Fits(t)).OrderByDescending(t => t.Last)];
        _list.SetCount(_rows.Count, _open == null ? -1 : _rows.IndexOf(_open));
        _unread(_talks.All.Count(t => _marks.New(t) > 0));
        if (_open == null && _rows.Count > 0 && Visible && find.Length == 0)
            Open(_rows[0]);
        else
            ShowOpen();
    }

    private void Open(Talk? talk)
    {
        bool other = _open != talk;
        _open = talk;
        _wordsBox.Visible = _send.Visible = talk != null;
        if (other)
        {
            _words.Text = "";
            Arrange();
            MarkRead();
            _unread(_talks.All.Count(t => _marks.New(t) > 0));
            _list.Invalidate();
        }
        ShowOpen(toEnd: other);
    }

    private void ShowOpen(bool toEnd = false)
    {
        bool live = _open != null && _bots.Contains(_open.Bot, StringComparer.OrdinalIgnoreCase);
        _send.Enabled = _words.Enabled = live;
        string hint = live || _open == null ? "Cevap yaz, Enter ile gönder…" : $"{_open.Bot} şu an kapalı; cevap yazılamaz.";
        if (_words.PlaceholderText != hint)
            _words.PlaceholderText = hint;
        if (_open == null)
        {
            _bubbles.Show([], toEnd);
            _talkCard.Invalidate(new Rectangle(0, 0, _talkCard.Width, P(58)));
            return;
        }
        var waits = _waiting.GetValueOrDefault(_open.Key) ?? [];
        waits.RemoveAll(w => Arrived(w, _open.Lines));
        _bubbles.Show([.. _open.Lines.Select(l => new Bubble(l.At, l.Ours, l.Text, l.Kind switch
        {
            TalkKind.Near => "yanımızda yazdı", TalkKind.Unseen => "gitti, görüldüğü doğrulanamadı", TalkKind.Failed => "gönderilemedi", _ => "",
        }, l.Kind == TalkKind.Failed)), .. waits.Select(w => new Bubble(w.At, true, w.Text, w.Problem.Length > 0 ? w.Problem : "gönderiliyor…", w.Problem.Length > 0))], toEnd);
        _talkCard.Invalidate(new Rectangle(0, 0, _talkCard.Width, P(58)));
    }

    /// <summary>The bot's log says what became of it (its clock may be a few minutes off ours).</summary>
    internal static bool Arrived(Waiting w, IEnumerable<TalkLine> lines) => w.Problem.Length == 0
        && lines.Any(l => l.Ours && l.At > w.At.AddMinutes(-3) && (l.Kind == TalkKind.Failed || l.Text == w.Text) && !(l.Kind == TalkKind.Failed && l.At < w.At));

    private async void Send()
    {
        string text = _words.Text.ReplaceLineEndings(" ").Trim();
        if (_open is not { } talk || text.Length == 0 || !_send.Enabled)
            return;
        _words.Text = "";
        var wait = new Waiting { At = DateTime.Now, Text = text };
        if (!_waiting.TryGetValue(talk.Key, out var list))
            _waiting[talk.Key] = list = [];
        list.Add(wait);
        ShowOpen(toEnd: true);
        string answer;
        try { answer = (await _links.Order(talk.Bot, $"yaz {talk.Who} {text}")).Text; }
        catch (Exception ex)
        {
            Background.Fault("Merkez'den mesaj", ex);
            answer = "⚠ Gönderilemedi.";
        }
        if (IsDisposed)
            return;
        // Taken by the bot ("✉ … yazılacak"): what became of it comes with its log.
        if (!answer.StartsWith('✉'))
        {
            wait.Problem = BoardPicture.Plain(answer.ReplaceLineEndings(" ")).TrimStart('⚠', ' ');
            if (_words.Text.Length == 0 && _open == talk)
                _words.Text = text;
        }
        ShowOpen(toEnd: _open == talk);
    }

    // ── Drawing ──

    private Color ColorOf(string bot) => AllLogsForm.BotColor(Math.Max(0, _talks.All.Select(t => t.Bot).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList().IndexOf(bot)));

    internal static string When(DateTime at, DateTime now) => at.Date == now.Date ? at.ToString("HH:mm") : at.Date == now.Date.AddDays(-1) ? "dün " + at.ToString("HH:mm") : at.ToString("d MMM", Tr);

    private void DrawTalk(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _rows.Count)
            return;
        var t = _rows[row];
        int fresh = _marks.New(t), dot = P(9), y = r.Y + P(8);
        string when = When(t.Last, DateTime.Now);
        int whenW = TextRenderer.MeasureText(g, when, _small, Size.Empty, TextFormatFlags.NoPadding).Width + 2;
        Cells.Line(g, when, _small, new Rectangle(r.Right - whenW, y, whenW, P(18)), fresh > 0 ? Theme.GoldLight : Theme.Faint, right: true);
        int botW = Math.Min(P(110), TextRenderer.MeasureText(g, t.Bot, _tiny, Size.Empty, TextFormatFlags.NoPadding).Width + P(4));
        int nameW = Math.Min(TextRenderer.MeasureText(g, t.Who, _bold, Size.Empty, TextFormatFlags.NoPadding).Width + P(4), Math.Max(P(40), r.Width - whenW - botW - P(12)));
        Cells.Line(g, t.Who, _bold, new Rectangle(r.X, y - P(1), nameW, P(20)), Theme.Text);
        Cells.Line(g, t.Bot, _tiny, new Rectangle(r.X + nameW + P(4), y, botW, P(19)), ColorOf(t.Bot));
        var last = t.Lines[^1];
        Cells.Line(g, last.Kind == TalkKind.Failed ? "Gönderilemedi: " + last.Text : (last.Ours ? "Sen: " : "") + last.Text, _small, new Rectangle(r.X, y + P(20), r.Width - P(26), P(18)), fresh > 0 ? Theme.Text : Theme.Muted);
        if (fresh == 0)
            return;
        var badge = new RectangleF(r.Right - P(20), y + P(21), P(18), P(16));
        using var fill = new SolidBrush(Theme.Gold);
        using (var path = Theme.RoundRect(badge, badge.Height / 2))
            g.FillPath(fill, path);
        TextRenderer.DrawText(g, fresh > 9 ? "9+" : fresh.ToString(), _tiny, Rectangle.Round(badge), Theme.Inset, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private void DrawHead(Graphics g)
    {
        int pad = P(16), w = _talkCard.Width - 2 * pad;
        if (_open is not { } t)
            return;
        bool live = _bots.Contains(t.Bot, StringComparer.OrdinalIgnoreCase);
        Cells.Line(g, t.Who + (t.Level > 0 ? $"  ·  Sv {t.Level}" : ""), _bold, new Rectangle(pad, P(10), w, P(20)), Theme.Text);
        Cells.Line(g, t.Bot + (live ? "" : " (şu an kapalı)") + " ile", _small, new Rectangle(pad, P(30), w, P(18)), ColorOf(t.Bot));
        using var line = new Pen(Theme.Border);
        g.DrawLine(line, pad, P(55), _talkCard.Width - pad, P(55));
    }

    /// <summary>For a trial's pictures.</summary>
    internal void Try(string words) => _words.Text = words;

    internal sealed record Bubble(DateTime At, bool Ours, string Text, string Note, bool Bad);

    /// <summary>The talk as bubbles, the newest at the bottom.</summary>
    private sealed class Bubbles : Drawn
    {
        private List<Bubble> _all = [];
        private readonly Font _text = new("Segoe UI", 9.75f), _note = new("Segoe UI", 7.75f), _day = new("Segoe UI", 8f, FontStyle.Bold);
        private int _up, _most;
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _text.Dispose();
                _note.Dispose();
                _day.Dispose();
            }
            base.Dispose(disposing);
        }

        public void Show(List<Bubble> all, bool toEnd)
        {
            _all = all;
            if (toEnd)
                _up = 0;
            Invalidate();
        }

        private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _up = Math.Clamp(_up + e.Delta / 2, 0, _most);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Clear(g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_all.Count == 0)
            {
                TextRenderer.DrawText(g, "Soldan bir konuşma seç.", _text, ClientRectangle, Theme.Faint, CenterMid);
                return;
            }
            // Measured first (from the bottom up only what can show), then drawn from the newest upwards.
            int most = (int)(Width * 0.68f), pad = P(11), noteH = P(16), y = Height - P(6) + _up, total = P(6);
            for (int i = _all.Count - 1; i >= 0; i--)
            {
                var b = _all[i];
                var size = TextRenderer.MeasureText(g, b.Text, _text, new Size(most - 2 * pad, 0), Wrap);
                int h = size.Height + P(12), w = size.Width + 2 * pad;
                string under = b.At.ToString("HH:mm") + (b.Note.Length > 0 ? " · " + b.Note : "");
                bool newDay = i == 0 || _all[i - 1].At.Date != b.At.Date;
                int all = h + noteH + P(6) + (newDay ? P(28) : 0);
                int top = y - (h + noteH + P(6));
                if (top < Height && y > -P(30))
                {
                    var box = new Rectangle(b.Ours ? Width - w - P(8) : P(8), top, w, h);
                    using (var path = Theme.RoundRect(box, P(10)))
                    using (var fill = new SolidBrush(b.Bad ? Color.FromArgb(64, 30, 36) : b.Ours ? Fx.Mix(Theme.Surface, Theme.Gold, 0.2f) : Theme.Secondary))
                        g.FillPath(fill, path);
                    TextRenderer.DrawText(g, b.Text, _text, new Rectangle(box.X + pad, box.Y + P(6), size.Width + 2, size.Height + 2), Theme.Text, Wrap);
                    Cells.Line(g, under, _note, new Rectangle(b.Ours ? P(8) : box.X + 2, box.Bottom + 1, b.Ours ? Width - P(18) : Width - box.X, noteH), b.Bad ? Theme.Yellow : Theme.Faint, right: b.Ours);
                    if (newDay)
                        TextRenderer.DrawText(g, b.At.Date == DateTime.Today ? "Bugün" : b.At.Date == DateTime.Today.AddDays(-1) ? "Dün" : b.At.ToString("d MMMM dddd", Tr), _day, new Rectangle(0, top - P(26), Width, P(20)), Theme.GoldLight, CenterMid);
                }
                y -= all;
                total += all;
            }
            _most = Math.Max(0, total - Height + P(10));
            if (_up > _most)
            {
                _up = _most;
                Invalidate();
            }
        }
    }
}
