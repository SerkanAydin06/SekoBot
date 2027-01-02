using System.Drawing.Drawing2D;
using System.Globalization;
using SekoBot.Bot;
using SekoBot.Update;

namespace SekoBot.UI;

/// <summary>The center's first page: a box that does what is written in it, and the day at a glance (what was earned, against
/// yesterday by this hour; what comes next; what could go better).</summary>
internal sealed class HomePage : Panel
{
    private readonly string _folder, _plansFile;
    private readonly CenterForm.Links _links;
    private readonly Card _askCard, _answerCard;
    private readonly TextBox _ask;
    private readonly Field _askField;
    private readonly ProButton _go, _back;
    private readonly List<ProButton> _chips = [];
    private readonly MarketStrip _sums;
    private readonly DayChart _chart;
    private readonly Notes _notes;
    private readonly TextBox _said;
    private readonly Label _question;
    private readonly PictureBox _picture;
    private readonly FlowLayoutPanel _buttons;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 20_000 };
    private readonly Font _hello = new("Segoe UI", 17f, FontStyle.Bold), _line = new("Segoe UI", 10f), _bold = new("Segoe UI", 9f, FontStyle.Bold);
    private readonly ProTip _tips = new() { InitialDelay = 450 };
    private readonly List<string> _asked = [];
    private int _askedAt, _asking;
    private string _now = "";
    private bool _looking;
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly (string Text, string Icon, string Ask)[] Chips =
    [
        ("Botlar ne yapıyor?", "grid", "botlar"), ("Ekranları göster", "screen", "ekran hepsi"), ("Bugünün raporu", "trend", "rapor bugün"), ("Al-sat fırsatları", "tag", "firsat"), ("Servet", "coin", "servet"), ("Aranan ürünler", "target", "arananlar"), ("Planlar", "clock", "planlar"),
    ];

    internal HomePage(string folder, CenterForm.Links links, string? plansFile)
    {
        (_folder, _links, _plansFile) = (folder, links, plansFile ?? Plans.File);
        BackColor = Theme.Background;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        _askCard = new Card();
        Controls.Add(_askCard);
        _ask = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", 12.5f) };
        // It has the keyboard as the window opens: its hint must stay then.
        StayingHint.Give(_ask, "Ne yapayım?   ali farma başla  ·  dolunay +8 ara  ·  09:00 makineleri kapat");
        _ask.KeyDown += Typed;
        _askField = new Field(_ask);
        _askCard.Controls.Add(_askField);
        ProButton Button(Control on, string text, string icon, ButtonKind kind, Action click)
        {
            var button = new ProButton { Text = text, Icon = icon, Kind = kind, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            button.Click += (_, _) => click();
            on.Controls.Add(button);
            return button;
        }
        _go = Button(_askCard, "Yap", "play", ButtonKind.Gold, () => Ask(_ask.Text, false));
        foreach (var (text, icon, ask) in Chips)
            _chips.Add(Button(_askCard, text, icon, ButtonKind.Quiet, () => Ask(ask, true, text)));
        _sums = new MarketStrip();
        Controls.Add(_sums);
        _chart = new DayChart();
        Controls.Add(_chart);
        _notes = new Notes();
        Controls.Add(_notes);
        _answerCard = new Card { Visible = false };
        Controls.Add(_answerCard);
        _said = new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10.5f), TabStop = false };
        _answerCard.Controls.Add(_said);
        _question = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = Theme.GoldLight, Font = new Font("Segoe UI", 11f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        _answerCard.Controls.Add(_question);
        _picture = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Surface, Visible = false };
        _picture.Cursor = Cursors.Hand;
        _picture.Click += (_, _) => Enlarge();
        _tips.SetToolTip(_picture, "Büyütmek için tıkla");
        _answerCard.Controls.Add(_picture);
        _buttons = new FlowLayoutPanel { BackColor = Theme.Surface, WrapContents = true, AutoScroll = false };
        _answerCard.Controls.Add(_buttons);
        _back = Button(_answerCard, "Kapat", "x", ButtonKind.Ghost, Close);
        _timer.Tick += async (_, _) => await Background.StepAsync("Ana sayfa", LookAsync);
        Resize += (_, _) => Arrange();
        VisibleChanged += (_, _) => { if (Visible && IsHandleCreated) { Background.Forget(LookAsync(), "Ana sayfa"); _ask.Focus(); } };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Arrange();
        _timer.Start();
        Background.Forget(LookAsync(), "Ana sayfa");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _tips.Dispose();
            _picture.Image?.Dispose();
            _hello.Dispose();
            _line.Dispose();
            _bold.Dispose();
        }
        base.Dispose(disposing);
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private void Arrange()
    {
        int w = Width, h = Height, gap = P(10);
        if (w < 200 || h < 200 || _back == null)
            return;
        SuspendLayout();
        int inner = w - 2 * gap, y = P(78), pad = P(14), high = P(44);
        // The chips on as many lines as they need.
        int x = pad, line = pad + high + P(10), chipHigh = P(30);
        using (var g = CreateGraphics())
            foreach (var chip in _chips)
            {
                int wide = TextRenderer.MeasureText(g, chip.Text, chip.Font).Width + P(44);
                if (x + wide > inner - pad && x > pad)
                    (x, line) = (pad, line + chipHigh + P(6));
                chip.SetBounds(x, line, wide, chipHigh);
                x += wide + P(6);
            }
        int tall = line + chipHigh + pad;
        _askCard.SetBounds(gap, y, inner, tall);
        _askField.SetBounds(pad, pad, inner - 2 * pad - P(108), high);
        _go.SetBounds(inner - pad - P(98), pad, P(98), high);
        y += tall + gap;
        int left = h - y - gap;
        _answerCard.SetBounds(gap, y, inner, left);
        ArrangeAnswer();
        int sums = P(84);
        _sums.SetBounds(gap, y, inner, sums);
        int below = left - sums - gap, right = Math.Max(P(320), inner * 38 / 100);
        _chart.SetBounds(gap, y + sums + gap, inner - right - gap, below);
        _notes.SetBounds(gap + inner - right, y + sums + gap, right, below);
        ResumeLayout(true);
        Invalidate();
    }

    private void ArrangeAnswer()
    {
        int w = _answerCard.Width, h = _answerCard.Height, pad = P(16), close = P(94), row = P(34);
        if (w < 100 || h < 60)
            return;
        _back.SetBounds(w - pad - close, P(12), close, P(32));
        int wide = w - 2 * pad - close - P(10), under = _buttons.Controls.Count == 0 ? 0 : Math.Min(_buttons.GetPreferredSize(new Size(w - 2 * pad, 0)).Height, 3 * (row + P(6)));
        _buttons.SetBounds(pad, h - pad - under, w - 2 * pad, under);
        int head = P(52), room = h - head - pad - under - (under > 0 ? P(8) : 0);
        _question.SetBounds(pad, P(12), wide, P(32));
        if (room < 10)
            return;
        bool pictured = _picture.Visible;
        // Beside a picture the words take what they need, a third at most.
        int needed = _said.TextLength == 0 ? 0 : TextRenderer.MeasureText(_said.Text, _said.Font, new Size(w - 2 * pad - P(24), 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + P(4);
        int words = pictured ? Math.Min(needed, room / 3) : room;
        _said.Visible = needed > 0;
        _said.ScrollBars = needed > words ? ScrollBars.Vertical : ScrollBars.None;
        _said.SetBounds(pad, head, w - 2 * pad, words);
        _picture.SetBounds(pad, head + words, w - 2 * pad, Math.Max(10, room - words));
    }

    // ── The box ──

    private void Typed(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
            Ask(_ask.Text, false);
        else if (e.KeyCode == Keys.Escape && _answerCard.Visible)
            Close();
        else if (e.KeyCode is Keys.Up or Keys.Down && _asked.Count > 0)
        {
            _askedAt = Math.Clamp(_askedAt + (e.KeyCode == Keys.Up ? -1 : 1), 0, _asked.Count);
            _ask.Text = _askedAt < _asked.Count ? _asked[_askedAt] : "";
            _ask.SelectionStart = _ask.TextLength;
        }
        else
            return;
        e.SuppressKeyPress = e.Handled = true;
    }

    /// <summary>Ready to be written in, from any page.</summary>
    internal void Focus(bool select)
    {
        _ask.Focus();
        if (select)
            _ask.SelectAll();
    }

    internal void Ask(string text, bool exact, string? shown = null)
    {
        text = text.Trim();
        if (text.Length == 0)
            return;
        if (!exact)
        {
            _asked.Remove(text);
            _asked.Add(text);
            _askedAt = _asked.Count;
            _ask.Clear();
        }
        int mine = ++_asking;
        _question.Text = shown ?? text;
        Show(new(exact ? "Bakılıyor…" : "Yapılıyor…"));
        // An older question's late answer doesn't cover a newer one.
        _ = _links.Ask(text, exact, reply => { if (!IsDisposed && mine == _asking) Show(reply); });
    }

    internal void Show(AskReply reply)
    {
        _said.Text = string.Join("\r\n", BoardPicture.Plain(Worded(reply.Text)).ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimStart()));
        _said.SelectionStart = 0;
        var old = _picture.Image;
        _picture.Image = null;
        old?.Dispose();
        if (reply.Picture is { } bytes)
            try
            {
                using var read = Image.FromStream(new MemoryStream(bytes));
                _picture.Image = new Bitmap(read);
            }
            catch (ArgumentException) { }
        _picture.Visible = _picture.Image != null;
        foreach (var gone in _buttons.Controls.Cast<Control>().ToList())
            gone.Dispose();
        _buttons.Controls.Clear();
        foreach (var each in (reply.Buttons ?? []).SelectMany(r => r))
        {
            string name = new([.. BoardPicture.Plain(each.Text).SkipWhile(c => !char.IsLetterOrDigit(c))]);
            var button = new ProButton { Text = name.Length > 0 ? name : each.Text, Kind = ButtonKind.Ghost, Font = _bold, Margin = new Padding(0, 0, P(6), P(6)) };
            button.Size = new Size(TextRenderer.MeasureText(button.Text, _bold).Width + P(30), P(34));
            button.Click += (_, _) => Ask(each.Command, true, _question.Text.Split(" › ")[0] + " › " + button.Text);
            _buttons.Controls.Add(button);
        }
        (_sums.Visible, _chart.Visible, _notes.Visible, _answerCard.Visible) = (false, false, false, true);
        ArrangeAnswer();
    }

    /// <summary>The picture over the whole screen; a click or any key puts it away.</summary>
    private void Enlarge()
    {
        if (_picture.Image is not { } image || FindForm() is not { } owner)
            return;
        using var copy = new Bitmap(image);
        using var big = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = Screen.FromControl(this).Bounds, BackColor = Theme.Background, ShowInTaskbar = false, KeyPreview = true, Text = "Resim" };
        var shown = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = copy, Cursor = Cursors.Hand };
        big.Controls.Add(shown);
        shown.Click += (_, _) => big.Close();
        big.KeyDown += (_, _) => big.Close();
        big.ShowDialog(owner);
        shown.Image = null;
    }

    private void Close()
    {
        _asking++;
        (_answerCard.Visible, _sums.Visible, _chart.Visible, _notes.Visible) = (false, true, true, true);
        _ask.Focus();
        Background.Forget(LookAsync(), "Ana sayfa");
    }

    // ── The day ──

    private sealed record Day(List<TelegramHub.Bot> Bots, Growth.Sum Today, Growth.Sum Before, double[] Hours, double[] HoursBefore, List<Plan> Plans, List<Goals.State> Goals, List<Advice.Tip> Tips);

    private Day Read(DateTime now)
    {
        var growth = Growth.All(_folder);
        var today = growth.Values.SelectMany(g => g.Within(now.Date, now.Date.AddDays(1))).ToList();
        var before = growth.Values.SelectMany(g => g.Within(now.Date.AddDays(-1), now.Date)).ToList();
        double[] Hourly(List<GrowthHour> hours) => [.. Enumerable.Range(0, 24).Select(h => (double)hours.Where(x => x.At.Hour == h).Sum(x => x.Exp))];
        var bots = BotWatch.Read(_folder).Select(l => new TelegramHub.Bot(l.Name, l.Card, DateTime.UtcNow - l.Seen)).Where(b => b.Age < TelegramHub.Gone).ToList();
        return new(bots, Growth.SumOf(today), Growth.SumOf(before.Where(h => h.At.Hour <= now.Hour)), Hourly(today), Hourly(before), Plans.Load(_plansFile) ?? [],
            Goals.Of(Goals.Load(_folder), Goals.Now(_folder), growth, Goals.Levels(_folder), now), Advice.Read(_folder, null, now));
    }

    internal async Task LookAsync()
    {
        if (_looking || IsDisposed || !Visible || _answerCard.Visible)
            return;
        _looking = true;
        try
        {
            var day = await Task.Run(() => Read(DateTime.Now));
            if (!IsDisposed)
                Fill(day, DateTime.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { _looking = false; }
    }

    private void Fill(Day day, DateTime now)
    {
        string Against(double before) => before <= 0 ? "dün yoktu" : "dün " + Brief(before);
        Color Colour(double today, double before) => before > 0 && today < before * 0.8 ? Theme.Yellow : Theme.Green;
        var (t, b) = (day.Today, day.Before);
        _sums.Show(
            new("trend", "EXP", Brief(t.Exp), Against(b.Exp), Colour(t.Exp, b.Exp)),
            new("sword", "MOB", Brief(t.Kills), Against(b.Kills), Colour(t.Kills, b.Kills)),
            new("coin", "YANG", Brief(t.Yang), Against(b.Yang), Colour(t.Yang, b.Yang)),
            new("skull", "ÖLÜM", t.Deaths.ToString(), $"dün {b.Deaths}", t.Deaths > b.Deaths ? Theme.Red : Theme.Green));
        _chart.Show(day.Hours, day.HoursBefore, now.Hour, $"SAAT SAAT EXP  ·  toplam {(t.Farm / 60).ToString("0.#", Turkish)} saat farm (dün {(b.Farm / 60).ToString("0.#", Turkish)})");
        var next = day.Plans.Select(p => (Plan: p, At: Plans.Next(p, now))).Where(p => p.At != null).OrderBy(p => p.At).Take(3)
            .Select(p => new Notes.Row("clock", $"{Plans.WorkName(p.Plan.What)} · {Plans.WhoName(p.Plan)}", $"{p.At:HH:mm} · {PlansText.When(p.At!.Value, now)}", Theme.Gold));
        var goals = day.Goals.Where(g => !g.Reached).Take(3)
            .Select(g => new Notes.Row("target", $"{g.Goal.Name}: {Goals.Words(g.Goal)}", g.Hours is { } hours ? $"{(hours < 1 ? "1 saatten az" : $"yaklaşık {hours:0.#} saat")} farm kaldı" : "hızı için biraz farm gerek", Theme.Blue, g.Done));
        var tips = day.Tips.Take(4).Select(a => new Notes.Row("spark", a.Title, a.Why, Theme.Green));
        _notes.Show([.. next, .. goals], [.. tips]);

        var live = day.Bots.Where(x => x.Age <= TelegramHub.Late).ToList();
        var work = live.Where(x => x.Card.Running).GroupBy(x => x.Card.Mode).Where(g => g.Key.Length > 0).Select(g => $"{g.Count()} bot {(g.Key == "Farm" ? "farmda" : g.Key == "Pazar" ? "pazarda" : g.Key == "Balık" ? "balıkta" : g.Key.ToLower(Turkish))}").ToList();
        var still = live.Where(x => !x.Card.Running).Select(x => x.Name).ToList();
        var quiet = day.Bots.Where(x => x.Age > TelegramHub.Late).Select(x => x.Name).ToList();
        _now = day.Bots.Count == 0 ? "Şu an açık bot yok." : string.Join("  ·  ", new[]
        {
            string.Join(", ", work), still.Count > 0 ? $"duran: {string.Join(", ", still)}" : "", quiet.Count > 0 ? $"haber gelmiyor: {string.Join(", ", quiet)}" : "",
            still.Count + quiet.Count == 0 ? "her şey yolunda" : "",
        }.Where(x => x.Length > 0));
        Invalidate(new Rectangle(0, 0, Width, P(78)));
    }

    /// <summary>"19,4 Mn": short enough for a narrow tile.</summary>
    internal static string Brief(double value) => Numbers.Short(value);

    /// <summary>Telegram's little pictures that stand for a word, as the word: "🎒 14 boş" → "çanta 14 boş".</summary>
    internal static string Worded(string text)
    {
        foreach (var (picture, word) in new[] { ("❤ %", "can %"), ("· 💀 ", "· ölüm "), ("🎒 ", "çanta "), ("🧪 ", "iksir içildi (can/mana) "), ("⏱ ", "süre "), ("⚔ ", ""), ("⭐ ", ""), ("❓ ", "") })
            text = text.Replace(picture, word);
        return text;
    }

    internal static string Hello(int hour) => hour switch { >= 5 and < 11 => "Günaydın", >= 11 and < 18 => "İyi günler", >= 18 and < 23 => "İyi akşamlar", _ => "İyi geceler" };

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var now = DateTime.Now;
        Cells.Line(e.Graphics, Hello(now.Hour), _hello, new Rectangle(P(22), P(12), Width / 2, P(34)), Theme.Text);
        Cells.Line(e.Graphics, now.ToString("d MMMM dddd", Turkish), _line, new Rectangle(Width / 2, P(16), Width / 2 - P(22), P(28)), Theme.Muted, true);
        Cells.Line(e.Graphics, _now, _line, new Rectangle(P(23), P(46), Width - P(46), P(24)), Theme.GoldLight);
    }

    /// <summary>The experience of each hour, yesterday's behind it.</summary>
    private sealed class DayChart : Card
    {
        private double[] _today = new double[24], _before = new double[24];
        private int _hour, _over = -1;
        private string _caption = "SAAT SAAT EXP";
        private static readonly Color Before = Color.FromArgb(66, 77, 99);
        private readonly Font _title = new("Segoe UI", 9f, FontStyle.Bold), _small = new("Segoe UI", 8f);

        internal void Show(double[] today, double[] before, int hour, string caption)
        {
            (_today, _before, _hour, _caption) = (today, before, hour, caption);
            Invalidate();
        }

        private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);
        private Rectangle Plot => new(P(18), P(58), Width - P(36), Height - P(58) - P(34));

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var plot = Plot;
            int over = plot.Width > 0 && e.X >= plot.X && e.X < plot.Right ? (e.X - plot.X) * 24 / plot.Width : -1;
            if (over == _over)
                return;
            _over = over;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _over = -1;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var (g, plot) = (e.Graphics, Plot);
            Cells.Line(g, _caption, _title, new Rectangle(P(18), P(12), plot.Width, P(20)), Theme.Text);
            if (plot.Width < 60 || plot.Height < 30)
                return;
            // The two colours' names, or the hour under the mouse.
            var top = new Rectangle(P(18), P(34), plot.Width, P(18));
            if (_over >= 0)
                Cells.Line(g, $"{_over:00}:00  ·  bugün {TelegramHub.Short((long)_today[_over])}  ·  dün {TelegramHub.Short((long)_before[_over])}", _small, top, Theme.Text);
            else
            {
                using var gold = new SolidBrush(Theme.Gold);
                using var grey = new SolidBrush(Before);
                int dot = P(9), y = top.Y + (top.Height - dot) / 2;
                g.FillRectangle(gold, top.X, y, dot, dot);
                Cells.Line(g, "Bugün", _small, new Rectangle(top.X + dot + P(5), top.Y, P(50), top.Height), Theme.Muted);
                g.FillRectangle(grey, top.X + P(66), y, dot, dot);
                Cells.Line(g, "Dün", _small, new Rectangle(top.X + P(66) + dot + P(5), top.Y, P(40), top.Height), Theme.Muted);
                Cells.Line(g, "\"dün\" sayıları: dünün bu saatine kadar", _small, new Rectangle(top.X + P(130), top.Y, Math.Max(0, top.Width - P(130)), top.Height), Theme.Faint, true);
            }
            double most = _today.Concat(_before).Max();
            if (most <= 0)
            {
                TextRenderer.DrawText(g, "Dün ve bugün farm yapılmadı.", _title, plot, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            using (var line = new Pen(Theme.Border))
                g.DrawLine(line, plot.X, plot.Bottom, plot.Right, plot.Bottom);
            float slot = plot.Width / 24f, bar = Math.Min(P(18), slot * 0.62f);
            for (int h = 0; h < 24; h++)
            {
                float x = plot.X + h * slot + (slot - bar) / 2;
                if (h == _over)
                {
                    using var wash = new SolidBrush(Color.FromArgb(16, 255, 255, 255));
                    g.FillRectangle(wash, plot.X + h * slot, plot.Y, slot, plot.Height);
                }
                Bar(x, bar, _before[h], Before);
                Bar(x + bar * 0.22f, bar * 0.56f, _today[h], h == _hour ? Theme.GoldLight : Theme.Gold);
                if (h % 3 == 0)
                    TextRenderer.DrawText(g, $"{h:00}", _small, new Rectangle((int)(plot.X + h * slot), plot.Bottom + P(4), (int)slot + 1, P(18)), h == _hour ? Theme.GoldLight : Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoClipping);
            }

            void Bar(float x, float wide, double value, Color colour)
            {
                if (value <= 0)
                    return;
                float high = Math.Max(2, (float)(value / most * plot.Height));
                using var fill = new SolidBrush(colour);
                g.FillRectangle(fill, x, plot.Bottom - high, wide, high);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _title.Dispose();
                _small.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>What comes next, and what could go better.</summary>
    private sealed class Notes : Card
    {
        internal sealed record Row(string Icon, string Title, string Why, Color Colour, double? Done = null);
        private List<Row> _next = [], _tips = [];
        private readonly Font _title = new("Segoe UI", 9f, FontStyle.Bold), _bold = new("Segoe UI", 9.25f, FontStyle.Bold), _small = new("Segoe UI", 8.25f);

        internal void Show(List<Row> next, List<Row> tips)
        {
            (_next, _tips) = (next, tips);
            Invalidate();
        }

        private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int y = P(12);
            Part("SIRADA", _next, "Plan ya da hedef yok. Kutuya \"09:00 makineleri kapat\" yazabilirsin.");
            y += P(6);
            Part("ÖNERİLER", _tips, "Şu an düzeltilecek bir şey görünmüyor.");

            void Part(string name, List<Row> rows, string empty)
            {
                var g = e.Graphics;
                int x = P(18), w = Width - P(36), row = P(44);
                if (y + P(24) + row > Height)
                    return;
                Cells.Line(g, name, _title, new Rectangle(x, y, w, P(20)), Theme.Text);
                y += P(26);
                if (rows.Count == 0)
                {
                    TextRenderer.DrawText(g, empty, _small, new Rectangle(x, y, w, P(34)), Theme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    y += P(38);
                    return;
                }
                foreach (var r in rows)
                {
                    // A reason too long for one line goes on in a second (its end is what counts: "… orada saatte 450 bin").
                    bool two = r.Done == null && TextRenderer.MeasureText(g, r.Why, _small, Size.Empty, TextFormatFlags.NoPrefix).Width > w - P(26);
                    int tall = row + (two ? P(15) : 0);
                    if (y + tall > Height - P(6))
                        return;
                    Icons.Draw(g, r.Icon, new RectangleF(x, y + P(4), P(16), P(16)), r.Colour);
                    Cells.Line(g, r.Title, _bold, new Rectangle(x + P(26), y, w - P(26), P(20)), Theme.Text);
                    if (two)
                        TextRenderer.DrawText(g, r.Why, _small, new Rectangle(x + P(26), y + P(20), w - P(26), P(32)), Theme.Muted,
                            TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    else
                        Cells.Line(g, r.Why, _small, new Rectangle(x + P(26), y + P(19), w - P(26), P(17)), Theme.Muted);
                    if (r.Done is { } done)
                    {
                        using var back = new SolidBrush(Theme.Border);
                        using var fill = new SolidBrush(r.Colour);
                        g.FillRectangle(back, x + P(26), y + P(38), w - P(26), P(3));
                        g.FillRectangle(fill, x + P(26), y + P(38), (int)((w - P(26)) * done), P(3));
                    }
                    y += tall + P(2);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _title.Dispose();
                _bold.Dispose();
                _small.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
