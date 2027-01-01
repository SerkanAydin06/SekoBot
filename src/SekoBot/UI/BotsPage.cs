using System.Drawing.Drawing2D;
using System.Globalization;

namespace SekoBot.UI;

/// <summary>The center's first page: the sums, a card a bot (its game's picture, bars, numbers, buttons), what happened last.
/// Nothing is asked of the bots while the page isn't looked at; a picture comes every <see cref="PictureEvery"/> only, not a
/// second: the live view is a click on it.</summary>
internal sealed class BotsPage : Panel
{
    private readonly string _folder;
    private readonly CenterForm.Links _links;
    private readonly MarketStrip _sums;
    private readonly Board _board;
    private readonly Card _lastCard;
    private readonly LogFeed _last;
    private readonly ProButton _allStart, _allStop, _allUpdate, _screens;
    private readonly ProButton? _machines;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Dictionary<string, BotLogReader> _readers = new(StringComparer.OrdinalIgnoreCase);
    private bool _looking;

    internal static readonly TimeSpan PictureEvery = TimeSpan.FromSeconds(10), PoolPictureEvery = TimeSpan.FromMinutes(5);

    internal BotsPage(string folder, CenterForm.Links links, Action<string> showLog)
    {
        (_folder, _links) = (folder, links);
        BackColor = Theme.Background;
        DoubleBuffered = true;
        _sums = new MarketStrip();
        Controls.Add(_sums);
        ProButton Button(string text, string icon, ButtonKind kind, Action click)
        {
            var button = new ProButton { Text = text, Icon = icon, Kind = kind, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            button.Click += (_, _) => click();
            Controls.Add(button);
            return button;
        }
        _allStart = Button("Hepsini başlat", "play", ButtonKind.Gold, () => TellAll("basla"));
        _allStop = Button("Hepsini durdur", "stop", ButtonKind.Danger, () => TellAll("dur"));
        _allUpdate = Button("Hepsini güncelle", "refresh", ButtonKind.Ghost, () => TellAll("guncelle"));
        _screens = Button("Canlı ekranlar", "screen", ButtonKind.Ghost, () => OpenScreens(null));
        if (links.Machines is { } care)
            _machines = Button("Makineler", "layers", ButtonKind.Ghost, () => { if (FindForm() is { } form) MachinesForm.Open(form, care); });
        _board = new Board { Tell = Tell, ShowLog = showLog, ShowScreen = OpenScreens };
        Controls.Add(_board);
        _lastCard = new Card();
        Controls.Add(_lastCard);
        _last = new LogFeed { BotColor = _board.ColorOf, EmptyText = "Önemli bir olay olunca burada görünür." };
        _last.Show(LogFilter.All[1], false, "");
        _lastCard.Controls.Add(_last);
        _timer.Tick += async (_, _) => await Background.StepAsync("Botlar sayfası", LookAsync);
        Resize += (_, _) => Arrange();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Arrange();
        Background.Forget(LookAsync(), "Botlar sayfası");
        _timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _board.Stop(_folder);
        }
        base.Dispose(disposing);
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private void Arrange()
    {
        int w = Width, h = Height, gap = P(10);
        if (w < 100 || h < 100 || _last == null)
            return;
        SuspendLayout();
        int inner = w - 2 * gap, y = gap;
        _sums.SetBounds(gap, y, inner, P(62));
        y += P(62) + gap;
        int x = gap, high = P(34);
        foreach (var (button, wide) in new[] { (_allStart, 142), (_allStop, 144), (_allUpdate, 152), (_screens, 142), (_machines, 124) })
        {
            if (button == null)
                continue;
            button.SetBounds(x, y, P(wide), high);
            x += P(wide) + P(8);
        }
        y += high + gap;
        // What happened last under the cards; a low window: only the cards.
        int last = h >= P(760) ? Math.Clamp((int)(h * 0.24f), P(150), P(260)) : 0;
        _lastCard.Visible = last > 0;
        int bottom = h - gap - (last > 0 ? last + gap : 0);
        // What the cards leave free goes to it.
        if (last > 0 && _board.Needs(inner, bottom - y) is int needs && needs < bottom - y)
        {
            last += bottom - y - needs;
            bottom = y + needs;
        }
        _board.SetBounds(gap, y, inner, bottom - y);
        _lastCard.SetBounds(gap, bottom + gap, inner, last);
        _last.SetBounds(P(6), P(6), inner - P(12), Math.Max(0, last - P(12)));
        ResumeLayout(true);
    }

    /// <summary>Looked at by somebody: only then the files are read and pictures asked for.</summary>
    private bool Seen => Visible && FindForm() is { Visible: true } form && form.WindowState != FormWindowState.Minimized;

    internal async Task LookAsync()
    {
        if (_looking || IsDisposed || !Seen)
            return;
        _looking = true;
        try
        {
            var read = await Task.Run(() => BotLogReader.Keys(_folder, TelegramHub.Gone).Select(key =>
            {
                BotLogReader reader;
                lock (_readers)
                    if (!_readers.TryGetValue(key, out reader!))
                        _readers[key] = reader = new BotLogReader(_folder, key);
                return (Reader: reader, Lines: reader.Read().Select(AllLogsForm.Story).OfType<LogStory>().Where(s => s.Important).ToList());
            }).ToList());
            if (IsDisposed)
                return;
            var bots = read.Where(r => r.Reader.Card != null).Select(r => new TelegramHub.Bot(r.Reader.Key, r.Reader.Card!, DateTime.UtcNow - r.Reader.SeenUtc)).ToList();
            int before = _board.Count;
            _board.Show(bots);
            if (_board.Count != before)
                Arrange();
            foreach (var (reader, lines) in read)
                _last.Add(lines, reader.Key);
            ShowSums(bots);
            _board.LookAtScreens(_folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the folder for a moment not there
        finally { _looking = false; }
    }

    private void ShowSums(List<TelegramHub.Bot> bots)
    {
        var live = bots.Where(b => b.Age <= TelegramHub.Late).ToList();
        int running = live.Count(b => b.Card.Running), quiet = bots.Count - live.Count, deaths = live.Sum(b => b.Card.Deaths);
        long rate = live.Where(b => b.Card.Mode == "Farm").Sum(b => AllLogsForm.PerHour(b.Card.Exp, b.Card.Run) ?? 0);
        int shops = live.Sum(b => b.Card.Shops?.Read ?? 0);
        // All of them at the market: what is read there instead of three zeros.
        var markets = live.Where(b => b.Card is { Mode: "Pazar", Shops: not null }).Select(b => b.Card.Shops!).ToList();
        bool allMarket = markets.Count > 0 && live.All(b => !b.Card.Running || b.Card.Mode == "Pazar") && live.Sum(b => b.Card.Kills) == 0;
        double pace = markets.Sum(m => m.PerMinute);
        int deals = markets.Sum(m => m.Deals), wanted = markets.Sum(m => m.Wanted);
        MarketStrip.Tile[] middle = allMarket
            ? [new("clock", "DAKİKADA", new Bot.ShopNote(0, 0, pace, 0, 0).Pace, "dükkân okunuyor", Theme.Green), new("tag", "KELEPİR", deals.ToString("N0"), "bulundu", Theme.Gold), new("search", "ARANAN", wanted.ToString("N0"), "bulundu", Theme.Violet)]
            : [new("bolt", "EXP / SAAT", rate > 0 ? InsightForm.Short(rate) : "—", "", Theme.Violet),
                new("skull", "MOB", live.Sum(b => b.Card.Kills).ToString("N0"), "bu oturumlarda", Theme.Text),
                new("coin", "YANG", InsightForm.Short(live.Sum(b => b.Card.Yang)), "bu oturumlarda", Theme.Gold)];
        _sums.Show([
            new("user", "ÇALIŞAN", bots.Count == 0 ? "—" : $"{running} / {bots.Count}", quiet > 0 ? $"{quiet} bottan haber yok" : "", bots.Count > 0 && running == bots.Count ? Theme.Green : Theme.Yellow),
            .. middle,
            shops > 0 ? new("store", "DÜKKÂN", shops.ToString("N0"), "okundu", Theme.Blue) : new("alert", "ÖLÜM", deaths.ToString("N0"), "", deaths > 0 ? Theme.Red : Theme.Muted)]);
        foreach (var button in new[] { _allStart, _allStop, _allUpdate, _screens })
            button.Enabled = bots.Count > 0;
    }

    /// <summary>What is asked before a bot is told so; null: done at once.</summary>
    internal static string? AskBefore(string what, string who, bool all) =>
        what == "guncelle" ? all ? "Bütün botlardaki PARDUS yeni sürüme bakıp güncellensin mi?" : null
            : what is "restart" or "kapat" or "kanal" || all ? TelegramHub.Question($"sor {what} {(all ? "hepsi" : who)}")?.Text.TrimStart('❓', ' ') : null;

    internal static string Doing(string what) => what.Split(' ')[0] switch
    {
        "basla" => "Başlatılıyor…", "dur" => "Durduruluyor…", "sat" => "Satıcıya gönderiliyor…", "kanal" => "Kanal değiştirmesi söyleniyor…",
        "restart" => "Oyunun yeniden açılması söyleniyor…", "kapat" => "Oyun kapatılıyor…", "guncelle" => "Güncelleme söyleniyor…", _ => "Söyleniyor…",
    };

    private void TellAll(string what)
    {
        var names = _board.Names;
        if (names.Count == 0 || AskBefore(what, "", all: true) is { } ask && !AskBox.Ask(FindForm(), "Bütün botlar", ask))
            return;
        foreach (string name in names)
            Background.Forget(OrderAsync(name, what), "Bota emir");
    }

    private void Tell(string name, string what)
    {
        if (AskBefore(what, name, all: false) is { } ask && !AskBox.Ask(FindForm(), name, ask, kind: what == "kapat" ? AskBox.Kind.Danger : AskBox.Kind.Question))
            return;
        Background.Forget(OrderAsync(name, what), "Bota emir");
    }

    private async Task OrderAsync(string name, string what)
    {
        _board.Say(name, Doing(what), busy: true);
        string answer;
        try { answer = (await _links.Order(name, what)).Text; }
        catch (Exception ex)
        {
            Background.Fault($"{name}: \"{what}\" emri", ex);
            answer = "⚠ Emir gönderilemedi.";
        }
        if (IsDisposed)
            return;
        _links.Log($"🖥 Merkez → {name}: {what} · {answer.ReplaceLineEndings(" ")}");
        _board.Say(name, answer.ReplaceLineEndings(" "), busy: false);
    }

    private void OpenScreens(string? only)
    {
        if (FindForm() is { } form)
            ScreenView.Open(form, _folder, Path.GetDirectoryName(_folder) ?? _folder, () => IsDisposed ? [] : _board.Shown, only);
    }

    /// <summary>For a trial's pictures.</summary>
    internal void Point(Point at) => _board.Hover(at);

    /// <summary>The cards, drawn by hand.</summary>
    internal sealed class Board : Drawn
    {
        private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

        private sealed class State
        {
            public required TelegramHub.Bot Bot;
            public Bitmap? Picture;
            public DateTime CameUtc, AskedUtc;
            public string Said = "";
            public bool Busy;
            public DateTime SaidUntil;
            public bool Pool => Bot.Card.Via == "havuz";
            public bool Late => Bot.Age > TelegramHub.Late;
        }

        public required Action<string, string> Tell { get; init; }
        public required Action<string> ShowLog { get; init; }
        public required Action<string> ShowScreen { get; init; }

        private readonly List<State> _bots = [];
        private readonly List<(Rectangle Box, Action Click, string Tip)> _spots = [];
        private readonly ProTip _tips = new() { InitialDelay = 450 };
        private readonly ContextMenuStrip _menu = new();
        private readonly Font _name = new("Segoe UI", 11f, FontStyle.Bold), _body = new("Segoe UI", 9f), _value = new("Segoe UI", 10f, FontStyle.Bold), _tiny = new("Segoe UI", 7.5f, FontStyle.Bold);
        private Point _mouse = new(-1, -1);
        private string _tip = "";
        private int _scroll, _over;

        public Board() => DarkMenu.Use(_menu);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var s in _bots)
                    s.Picture?.Dispose();
                foreach (var font in new[] { _name, _body, _value, _tiny })
                    font.Dispose();
                _tips.Dispose();
                _menu.Dispose();
            }
            base.Dispose(disposing);
        }

        public List<string> Names => [.. _bots.Where(s => !s.Late).Select(s => s.Bot.Name)];
        public IReadOnlyList<(string, bool, string)> Shown => [.. _bots.Select(s => (s.Bot.Name, s.Pool, s.Bot.Card.Now))];
        public Color ColorOf(string bot) => AllLogsForm.BotColor(_bots.FindIndex(s => s.Bot.Name == bot));

        public void Show(List<TelegramHub.Bot> bots)
        {
            foreach (var gone in _bots.Where(s => bots.All(b => b.Name != s.Bot.Name)).ToList())
            {
                _bots.Remove(gone);
                gone.Picture?.Dispose();
            }
            foreach (var bot in bots)
                if (_bots.Find(s => s.Bot.Name == bot.Name) is { } known)
                    known.Bot = bot;
                else
                    _bots.Add(new State { Bot = bot });
            _bots.Sort((a, b) => string.Compare(a.Bot.Name, b.Bot.Name, StringComparison.CurrentCultureIgnoreCase));
            Invalidate();
        }

        public void Say(string name, string text, bool busy)
        {
            if (_bots.Find(s => s.Bot.Name == name) is not { } s)
                return;
            (s.Said, s.Busy, s.SaidUntil) = (text, busy, DateTime.UtcNow.AddSeconds(busy ? 40 : 12));
            Invalidate();
        }

        /// <summary>Pictures asked for when they are due, the ones that came taken.</summary>
        public void LookAtScreens(string folder)
        {
            string root = Path.GetDirectoryName(folder) ?? folder;
            foreach (var s in _bots.Where(s => !s.Late))
            {
                if (DateTime.UtcNow - s.AskedUtc > (s.Pool ? PoolPictureEvery : PictureEvery))
                {
                    s.AskedUtc = DateTime.UtcNow;
                    if (s.Pool)
                        ScreenAsk.AskPool(folder, s.Bot.Name);
                    else
                        ScreenAsk.Ask(folder, s.Bot.Name);
                }
                var file = new FileInfo(s.Pool ? ScreenAsk.PoolShot(root, s.Bot.Name) : ScreenAsk.LocalShot(folder, s.Bot.Name));
                if (!file.Exists || file.LastWriteTimeUtc == s.CameUtc)
                    continue;
                try
                {
                    using var from = new MemoryStream(File.ReadAllBytes(file.FullName));
                    using var read = new Bitmap(from);
                    double k = Math.Min(1, 960.0 / read.Width);
                    var picture = new Bitmap(read, Math.Max(1, (int)(read.Width * k)), Math.Max(1, (int)(read.Height * k)));
                    s.Picture?.Dispose();
                    (s.Picture, s.CameUtc) = (picture, file.LastWriteTimeUtc);
                    // One is enough till the next is due (the live view asks for itself).
                    if (!s.Pool && file.LastWriteTimeUtc > s.AskedUtc)
                        ScreenAsk.Stop(folder, s.Bot.Name);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { } // being written: the next look
            }
        }

        public void Stop(string folder)
        {
            foreach (var s in _bots.Where(s => !s.Pool))
                ScreenAsk.Stop(folder, s.Bot.Name);
        }

        // ── Places ──

        /// <summary>A card without its picture, the least width of a card, the least height a picture is shown with (design units).</summary>
        internal const int Fixed = 214, Least = 330, PictureLeast = 70, Gap = 10;

        /// <summary>How the cards stand: as many beside each other as makes the pictures biggest; a picture's height (0: no room
        /// for one), and whether all of them fit without scrolling.</summary>
        internal static (int Across, int CardW, int Picture, bool Fits) Places(Size area, int bots)
        {
            if (bots == 0)
                return (1, area.Width, 0, true);
            (int Across, int CardW, int Picture, bool Fits)? best = null;
            for (int across = 1; across <= bots; across++)
            {
                int w = (area.Width - Gap * (across - 1)) / across;
                if (across > 1 && w < Least)
                    break;
                int rows = (bots + across - 1) / across, room = (area.Height - Gap * (rows - 1)) / rows - Fixed;
                int picture = Math.Min(room, (w - 24) * 9 / 16);
                var here = (across, w, picture >= PictureLeast ? picture : 0, room >= 0);
                if (best is not { } b || here.Item4 && !b.Fits || here.Item4 == b.Fits && (here.Item3 > b.Picture || here.Item3 == b.Picture && !b.Fits))
                    best = here;
            }
            return best!.Value;
        }

        public int Count => _bots.Count;

        /// <summary>The height the cards take of this room; null: all of it.</summary>
        internal int? Needs(int width, int height)
        {
            var (across, _, picture, fits) = Places(new Size((int)(width / K), (int)(height / K)), _bots.Count);
            return _bots.Count == 0 || !fits ? null : P((_bots.Count + across - 1) / across * (Fixed + picture + Gap) - Gap) + 1;
        }

        private float K => DeviceDpi / 96f;
        private int P(float units) => (int)MathF.Round(units * K);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            _spots.Clear();
            if (_bots.Count == 0)
            {
                Icons.Draw(g, "grid", new RectangleF(Width / 2f - P(20), Height / 2f - P(54), P(40), P(40)), Theme.Faint, 2f);
                TextRenderer.DrawText(g, "Şu an haber gönderen bot yok.\n\nMakinelerdeki PARDUS açılınca yarım dakika içinde kendiliğinden burada görünür.", _body,
                    new Rectangle(0, Height / 2, Width, P(80)), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return;
            }
            var (across, wide, picture, fits) = Places(new Size((int)(Width / K), (int)(Height / K)), _bots.Count);
            int high = Fixed + picture, rows = (_bots.Count + across - 1) / across;
            _over = fits ? 0 : Math.Max(0, P(rows * (high + Gap) - Gap) - Height);
            _scroll = Math.Clamp(_scroll, 0, _over);
            for (int i = 0; i < _bots.Count; i++)
                One(g, new Rectangle(P(i % across * (wide + Gap)), P(i / across * (high + Gap)) - _scroll, P(wide), P(high)), _bots[i], P(picture), i);
        }

        private void One(Graphics g, Rectangle box, State s, int picture, int index)
        {
            var c = s.Bot.Card;
            var state = s.Late ? Theme.Faint : !c.Running ? Theme.Red : c.Tone is Tone.Red or Tone.Amber ? Theme.Yellow : Theme.Green;
            using (var path = Theme.RoundRect(box, P(9)))
            {
                Fx.Surface(g, path, box, Theme.Surface);
                using var edge = new Pen(Theme.Border);
                g.DrawPath(edge, path);
            }
            int x = box.X + P(12), right = box.Right - P(12), w = right - x, y = box.Y + P(10);
            // Who, what for, how long.
            using (var dot = new SolidBrush(state))
                g.FillEllipse(dot, x, y + P(6), P(9), P(9));
            string run = string.Join(" · ", new[] { c.Mode, c.Run }.Where(t => t.Length > 0));
            int runW = TextRenderer.MeasureText(g, run, _body, Size.Empty, TextFormatFlags.NoPadding).Width + 2;
            Cells.Line(g, run, _body, new Rectangle(right - runW, y, runW, P(20)), Theme.GoldLight, right: true);
            Cells.Line(g, s.Bot.Name, _name, new Rectangle(x + P(16), y - P(1), Math.Max(0, w - runW - P(24)), P(22)), AllLogsForm.BotColor(index));
            y += P(21);
            string where = string.Join(" · ", new[] { c.Level > 0 ? $"Sv {c.Level}" : "", c.Bonus is > 0 and var bonus ? $"EXP +%{bonus}" : "", c.Ping is int ms ? $"{ms} ms" : "", c.Ip }.Where(t => t.Length > 0));
            Cells.Line(g, where, _body, new Rectangle(x + P(16), y, w - P(16), P(18)), Theme.Faint);
            y += P(24);

            if (picture > 0)
            {
                var frame = new Rectangle(x, y, w, picture);
                Screen(g, frame, s);
                _spots.Add((frame, () => ShowScreen(s.Bot.Name), "Canlı ekranı aç"));
                y += picture + P(8);
            }

            // What it does, or what it just answered.
            bool said = s.Said.Length > 0 && DateTime.UtcNow < s.SaidUntil;
            string now = said ? s.Said : s.Late ? $"{(int)s.Bot.Age.TotalMinutes} dakikadır haber yok" : c.Alert.Length > 0 ? BoardPicture.Plain(c.Alert) + " · " + BoardPicture.Plain(c.Now) : BoardPicture.Plain(c.Now);
            var line = new Rectangle(x, y, w, P(20));
            Cells.Line(g, said ? BoardPicture.Plain(now) : now, _body, line, said ? s.Busy ? Theme.GoldLight : s.Said.StartsWith('⚠') ? Theme.Yellow : Theme.Green : s.Late || c.Alert.Length > 0 ? Theme.Yellow : Theme.Text);
            _spots.Add((line, () => ShowLog(s.Bot.Name), now + "\n(tıkla: günlüğü)"));
            y += P(25);

            double? level = c.LevelExp is long had && c.LevelLeft is long left && had + left > 0 ? (double)had / (had + left) : null;
            (string, double?, Color)[] bars = [("HP", c.Hp, Theme.Red), ("MP", c.Mp, Theme.Blue), ("EXP", level, Theme.Violet)];
            int barW = (w - 2 * P(12)) / 3;
            for (int i = 0; i < 3; i++)
            {
                int bx = x + i * (barW + P(12));
                Cells.Line(g, bars[i].Item1, _tiny, new Rectangle(bx, y, barW, P(14)), Theme.Faint);
                Cells.Line(g, bars[i].Item2 is double share && !s.Late ? $"%{share * 100:0}" : "—", _tiny, new Rectangle(bx, y, barW, P(14)), Theme.Muted, right: true);
                BoardPicture.Bar(g, new RectangleF(bx, y + P(17), barW, P(5)), s.Late ? 0 : bars[i].Item2 ?? 0, bars[i].Item3);
            }
            y += P(31);

            var tiles = BoardPicture.TilesOf(c);
            int each = w / Math.Max(4, Math.Min(tiles.Count, w / P(66)));
            for (int i = 0; i < tiles.Count && (i + 1) * each <= w + 2; i++)
            {
                Cells.Line(g, tiles[i].Item1, _tiny, new Rectangle(x + i * each, y, each - P(4), P(14)), Theme.Faint);
                Cells.Line(g, tiles[i].Item2, _value, new Rectangle(x + i * each, y + P(14), each - P(4), P(20)), s.Late ? Theme.Muted : tiles[i].Item3);
            }

            // The buttons along the bottom.
            int by = box.Bottom - P(12) - P(30), more = P(34), gap = P(6), bw = (w - more - 3 * gap) / 3;
            bool working = c.Running && !s.Late;
            Push(g, new Rectangle(x, by, bw, P(30)), working ? "Durdur" : "Başlat", working ? "stop" : "play", working ? Theme.Red : Theme.Green, () => Tell(s.Bot.Name, working ? "dur" : "basla"), "");
            bool farm = working && c.Mode == "Farm";
            Push(g, new Rectangle(x + bw + gap, by, bw, P(30)), "Satış", "coin", farm ? Theme.GoldLight : Theme.Faint, farm ? () => Tell(s.Bot.Name, "sat") : null, farm ? "Satıcıya gönder" : "Yalnız farm yaparken");
            Push(g, new Rectangle(x + 2 * (bw + gap), by, bw, P(30)), "Kanal", "swap", farm ? Theme.GoldLight : Theme.Faint, farm ? () => Tell(s.Bot.Name, "kanal") : null, farm ? "Kanal değiştir" : "Yalnız farm yaparken");
            var dots = new Rectangle(right - more, by, more, P(30));
            Push(g, dots, "", "more", Theme.Muted, () => More(s.Bot.Name, new Point(dots.X, dots.Bottom + 2)), "Diğer işlemler");
        }

        private void Screen(Graphics g, Rectangle frame, State s)
        {
            using var path = Theme.RoundRect(frame, P(6));
            using (var back = new SolidBrush(Theme.Inset))
                g.FillPath(back, path);
            if (s.Picture is { } shot)
            {
                double k = Math.Min((double)frame.Width / shot.Width, (double)frame.Height / shot.Height);
                var at = new Rectangle(0, 0, (int)(shot.Width * k), (int)(shot.Height * k));
                at.Offset(frame.X + (frame.Width - at.Width) / 2, frame.Y + (frame.Height - at.Height) / 2);
                var saved = g.Save();
                g.SetClip(path);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(shot, at);
                g.Restore(saved);
                var age = DateTime.UtcNow - s.CameUtc;
                if (s.Late || age > TimeSpan.FromMinutes(1))
                {
                    using var shade = new SolidBrush(Color.FromArgb(120, Theme.Inset));
                    g.FillPath(shade, path);
                    TextRenderer.DrawText(g, age.TotalHours >= 1 ? "eski resim" : $"{Math.Max(1, (int)age.TotalMinutes)} dk önce", _tiny, new Rectangle(frame.X, frame.Bottom - P(20), frame.Width - P(8), P(16)), Theme.Text, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
                }
            }
            else
                TextRenderer.DrawText(g, s.Late ? "Ekran gelmiyor" : s.Pool ? "Ekran isteniyor, 2-4 dakika sürer…" : "Ekran isteniyor…", _body, frame, Theme.Faint, CenterMid);
            using var edge = new Pen(frame.Contains(_mouse) ? Theme.Gold : Theme.Border);
            g.DrawPath(edge, path);
        }

        private void Push(Graphics g, Rectangle box, string text, string icon, Color ink, Action? click, string tip)
        {
            using (var path = Theme.RoundRect(box, P(7)))
                Fx.Surface(g, path, box, click != null && box.Contains(_mouse) ? Theme.SecondaryHover : Theme.Secondary);
            int side = P(13), textW = text.Length == 0 ? 0 : TextRenderer.MeasureText(g, text, _body, Size.Empty, TextFormatFlags.NoPadding).Width, all = side + (textW > 0 ? P(7) + textW : 0);
            // No room for both: the word tells more than the sign.
            bool both = all <= box.Width - P(8);
            int x = box.X + (box.Width - (both ? all : textW)) / 2;
            if (both)
                Icons.Draw(g, icon, new RectangleF(x, box.Y + (box.Height - side) / 2f, side, side), ink, 2f);
            if (textW > 0)
                Cells.Line(g, text, _body, new Rectangle(both ? x + side + P(7) : Math.Max(box.X + 2, x), box.Y, textW + 4, box.Height), click != null ? Theme.Text : Theme.Faint);
            _spots.Add((box, click ?? (() => { }), tip));
        }

        private void More(string name, Point at)
        {
            _menu.Items.Clear();
            _menu.Items.Add("Canlı ekranı aç", null, (_, _) => ShowScreen(name));
            _menu.Items.Add("Günlüğünü göster", null, (_, _) => ShowLog(name));
            _menu.Items.Add(new ToolStripSeparator());
            foreach (var (what, words) in new[] { ("farm", "Farma başlat"), ("pazar", "Pazar takibine başlat"), ("balik", "Balığa başlat") })
                _menu.Items.Add(words, null, (_, _) => Tell(name, "basla " + what));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("Oyunu kapatıp yeniden aç", null, (_, _) => Tell(name, "restart"));
            _menu.Items.Add("Oyunu kapat", null, (_, _) => Tell(name, "kapat"));
            _menu.Items.Add("PARDUS'u güncelle", null, (_, _) => Tell(name, "guncelle"));
            _menu.Show(this, at);
        }

        // ── The mouse ──

        internal void Hover(Point at)
        {
            _mouse = at;
            var (box, _, tip) = _spots.LastOrDefault(s => s.Box.Contains(at));
            Cursor = box.IsEmpty ? Cursors.Default : Cursors.Hand;
            if (tip != _tip)
            {
                _tip = tip ?? "";
                _tips.SetToolTip(this, _tip);
            }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(e.Location); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(new(-1, -1)); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && _spots.LastOrDefault(s => s.Box.Contains(e.Location)) is { Click: { } click })
                click();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scroll = Math.Clamp(_scroll - e.Delta / 2, 0, _over);
            Invalidate();
        }
    }
}
