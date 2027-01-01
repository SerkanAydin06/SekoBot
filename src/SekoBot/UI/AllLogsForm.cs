using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// "Tüm günlükler": every bot's log side by side, a column each, with what it does now on top (see <see cref="AllLogs"/>).
/// Opened from the Sistem page, or on its own with "PARDUS.exe --gunlukler" (no game, no bot on this computer).
/// The user 2026-12-22: "daha pro, kullanışlı … her botun ip adresleri de gözüksün": a card per bot (mode, IP, machine,
/// how its log comes, bars, numbers), the same address on two bots shown red, the pick-up details hidden unless asked,
/// a column double-clicked fills the window, many bots go in two rows.
/// </summary>
internal sealed class AllLogsForm : Form
{
    public const string Arg = "--gunlukler";
    /// <summary>A bot not heard of this long is taken off (the user 2026-12-22: only the ones open now; the pool brings a note a minute).</summary>
    internal static readonly TimeSpan Forgotten = TimeSpan.FromMinutes(5);
    /// <summary>Nothing heard this long: something is wrong (through the pool the news comes every minute or two).</summary>
    internal static readonly TimeSpan Late = TimeSpan.FromSeconds(30), LatePooled = TimeSpan.FromMinutes(4);
    /// <summary>Narrower than this a column goes to a second row.</summary>
    private const int ColumnLeast = 330, RowLeast = 380;

    private readonly string _folder;
    private readonly List<Column> _columns = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly TopBar _top;
    private readonly Label _help;
    private readonly Panel _area;
    private bool _looking;
    private string? _focus;
    /// <summary>Every bot's lines in one list, in the order they happened.</summary>
    private readonly LogFeed _together;

    public AllLogsForm(string? folder = null)
    {
        _folder = folder ?? AllLogs.HostFolder;
        Directory.CreateDirectory(_folder);
        Text = "Tüm günlükler";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(760, 420);
        var screen = Screen.PrimaryScreen?.WorkingArea.Size ?? new Size(1600, 900);
        ClientSize = new Size(Math.Min(1880, screen.Width - 40), Math.Min(960, screen.Height - 60));
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        _top = new TopBar { Dock = DockStyle.Top, Height = TopBar.Tall };
        _top.Changed += Filter;
        _top.Screens += () => OpenScreens(null);
        _area = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(8, 6, 8, 8) };
        _help = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 11f),
        };
        _area.Controls.Add(_help);
        _together = new LogFeed { BotColor = ColorOf, Visible = false };
        _area.Controls.Add(_together);
        _area.Resize += (_, _) => Arrange();
        Controls.Add(_area);
        Controls.Add(_top);
        Load += (_, _) => Fx.Polish(this);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape && _focus != null)
                FocusOn(null);
            else if (e.KeyCode == Keys.F && e.Control)
            {
                _top.Search();
                e.SuppressKeyPress = e.Handled = true;
            }
        };
        // The folder given: the tests' / a trial's; else the machines' logs are taken from now on.
        if (folder == null)
            Background.Forget(Task.Run(() => { AllLogsNet.Allow(); AllLogs.Listen(); }), "Tüm günlükler (dinleme)");
        _timer.Tick += async (_, _) => await Background.StepAsync("Tüm günlükler", LookAsync);
        Shown += async (_, _) => { await Background.StepAsync("Tüm günlükler", LookAsync); _timer.Start(); };
        FormClosed += (_, _) => _timer.Dispose();
    }

    private void Filter()
    {
        foreach (var c in _columns)
            c.Filter(_top.Filter, _top.Details, _top.Find);
        _together.Show(_top.Filter, _top.Details, _top.Find);
        if (_together.Visible != (_top.Together && _columns.Count > 0))
            Arrange();
    }

    /// <summary>The filter chosen as with its button (for a trial's pictures).</summary>
    internal void Choose(int filter, bool together) => _top.Choose(filter, together);

    /// <summary>A bot's game picture (null: all of them).</summary>
    internal void OpenScreens(string? only) => ScreenView.Open(this, _folder, Path.GetDirectoryName(_folder) ?? _folder,
        () => IsDisposed ? [] : [.. _columns.Select(c => (c.Reader.Key, c.Reader.Card?.Via == "havuz", c.Reader.Card?.Now ?? ""))], only);

    /// <summary>Only this bot's log, whatever was shown (asked for before it is read the first time too).</summary>
    internal void Only(string key)
    {
        if (_top.Together)
            _top.Choose(0, false);
        _focus = null;
        _wish = key;
        TakeWish();
    }

    private string? _wish;

    private void TakeWish()
    {
        if (_wish is not { } key || _columns.All(c => c.Reader.Key != key))
            return;
        _wish = null;
        FocusOn(key);
    }

    /// <summary>One bot fills the window (double-click its card); null: all of them again.</summary>
    private void FocusOn(string? key)
    {
        _focus = _focus == key ? null : key;
        Arrange();
    }

    // ── Open again after PARDUS restarted itself (the user: "güncelleme de gelince tekrar günlük açılmıyor") ──

    private static string OpenMark => Path.Combine(Config.ProfileStore.Directory, "tum-gunlukler-acik.txt");
    private static AllLogsForm? _open;
    /// <summary>The center shows it as a page while it is open ("PARDUS Merkez"): true when it did.</summary>
    internal static Func<bool>? InCenter;

    /// <summary>The window of this PARDUS: shown, or brought to the front.</summary>
    public static void Open()
    {
        if (InCenter?.Invoke() == true)
            return;
        if (_open is { IsDisposed: false } there)
        {
            if (there.WindowState == FormWindowState.Minimized)
                there.WindowState = FormWindowState.Normal;
            there.Activate();
            return;
        }
        var form = _open = new AllLogsForm();
        if (ReadPlace(OpenMark) is { } place)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = place.Bounds;
            if (place.Full)
                form.WindowState = FormWindowState.Maximized;
        }
        void Keep() => WritePlace(OpenMark, form.WindowState == FormWindowState.Normal ? form.Bounds : form.RestoreBounds, form.WindowState == FormWindowState.Maximized);
        form.Shown += (_, _) => Keep();
        form.ResizeEnd += (_, _) => Keep();
        form.SizeChanged += (_, _) => { if (form.Visible && form.WindowState != FormWindowState.Minimized) Keep(); };
        form.FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
                try { File.Delete(OpenMark); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
        form.Show();
    }

    /// <summary>At PARDUS's start: the window again when it was open as PARDUS closed.</summary>
    public static void OpenAgain()
    {
        if (File.Exists(OpenMark))
            Open();
    }

    internal static void WritePlace(string file, Rectangle b, bool full)
    {
        try { File.WriteAllText(file, $"{b.X} {b.Y} {b.Width} {b.Height} {(full ? 1 : 0)}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Where it stood; null when not known or on no screen any more.</summary>
    internal static (Rectangle Bounds, bool Full)? ReadPlace(string file)
    {
        try
        {
            var n = File.ReadAllText(file).Split(' ').Select(int.Parse).ToArray();
            var b = new Rectangle(n[0], n[1], n[2], n[3]);
            return b.Width > 200 && b.Height > 150 && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(Rectangle.Inflate(b, -60, -60))) ? (b, n[4] == 1) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException or OverflowException) { return null; }
    }

    internal async Task LookAsync()
    {
        // As a page not shown now: read when it is (what came meanwhile is still there).
        if (_looking || IsDisposed || !TopLevel && !Visible)
            return;
        _looking = true;
        try
        {
            var known = _columns.ToDictionary(c => c.Reader.Key, c => c.Reader);
            var read = await Task.Run(() => BotLogReader.Keys(_folder, Forgotten)
                .Select(k => known.GetValueOrDefault(k) ?? new BotLogReader(_folder, k))
                .Select(r => (Reader: r, Lines: r.Read().Select(Story).OfType<LogStory>().ToList())).ToList());
            if (!IsDisposed)
                Show(read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the folder for a moment not there
        finally { _looking = false; }
    }

    private void Show(List<(BotLogReader Reader, List<LogStory> Lines)> read)
    {
        bool changed = false;
        foreach (var gone in _columns.Where(c => read.All(r => r.Reader.Key != c.Reader.Key)).ToList())
        {
            _columns.Remove(gone);
            gone.Dispose();
            changed = true;
        }
        foreach (var (reader, lines) in read)
        {
            var column = _columns.FirstOrDefault(c => c.Reader.Key == reader.Key);
            if (column == null)
            {
                column = new Column(reader);
                column.Filter(_top.Filter, _top.Details, _top.Find);
                column.ScreenAsked += () => OpenScreens(column.Reader.Key);
                column.Zoomed += () => FocusOn(column.Reader.Key);
                _columns.Add(column);
                _area.Controls.Add(column);
                changed = true;
            }
            column.Take(lines);
            _together.Add(lines, reader.Key);
        }
        if (_focus != null && _columns.All(c => c.Reader.Key != _focus))
        {
            _focus = null;
            changed = true;
        }
        if (changed)
        {
            _columns.Sort((a, b) => string.Compare(a.Reader.Key, b.Reader.Key, StringComparison.CurrentCultureIgnoreCase));
            _help.Visible = _columns.Count == 0;
            Arrange();
        }
        TakeWish();
        if (_columns.Count == 0)
        {
            string help = "Henüz günlük gönderen bot yok.\n\nPARDUS'lar güncelse ve karakterleri oyundaysa\nyarım dakika içinde kendiliğinden burada görünür.\n\n" + AllLogsNet.State;
            if (_help.Text != help)
                _help.Text = help;
        }
        var cards = _columns.Select(c => c.Reader).Where(r => r.Card != null).ToList();
        var alive = cards.Where(r => !IsLate(r)).Select(r => r.Card!).ToList();
        // The same internet address on two bots: both shown red (the user: every bot's address must differ).
        var twice = Twice(alive);
        foreach (var c in _columns)
            c.SameIp = c.Reader.Card is { Ip.Length: > 0 } card && !IsLate(c.Reader) && twice.Contains(card.Ip);
        _top.Show(cards.Count, alive, cards.Count - alive.Count, twice.Count);
        foreach (var c in _columns)
            c.ShowCard();
    }

    /// <summary>The addresses more than one bot has.</summary>
    internal static HashSet<string> Twice(IEnumerable<BotCard> cards) =>
        [.. cards.Where(c => c.Ip.Length > 0).GroupBy(c => c.Ip).Where(g => g.Count() > 1).Select(g => g.Key)];

    internal static bool IsLate(BotLogReader reader) => DateTime.UtcNow - reader.SeenUtc > (reader.Card?.Via == "havuz" ? LatePooled : Late);

    /// <summary>A run's sum by the hour, from its time as shown ("1 sa 20 dk"); null: under 5 minutes, or no time told.</summary>
    internal static long? PerHour(long sum, string run)
    {
        var m = System.Text.RegularExpressions.Regex.Match(run, @"^(?:(\d{1,4}) sa)? ?(?:(\d{1,4}) dk)?$");
        int Part(int group) => m.Groups[group].Success ? int.Parse(m.Groups[group].Value) : 0;
        int minutes = m.Success ? Part(1) * 60 + Part(2) : 0;
        return minutes < 5 || sum <= 0 ? null : sum * 60 / minutes;
    }

    internal static string Big(long n) => n >= 1_000_000 ? $"{n / 1e6:0.##} M" : n >= 10_000 ? $"{n / 1e3:0.#} B" : n.ToString("N0");

    private void Arrange()
    {
        bool together = _top.Together && _columns.Count > 0;
        _together.Visible = together;
        _together.Bounds = _area.DisplayRectangle;
        var shown = together ? [] : _focus == null ? _columns : _columns.Where(c => c.Reader.Key == _focus).ToList();
        foreach (var c in _columns)
            c.Visible = shown.Contains(c);
        int n = shown.Count;
        if (n == 0)
            return;
        const int gap = 8;
        var r = _area.DisplayRectangle;
        // A second row only with room for it: else narrower columns, their cards smaller.
        int most = r.Height >= 2 * RowLeast ? Math.Clamp((r.Width + gap) / (ColumnLeast + gap), 1, n) : n, rows = (n + most - 1) / most;
        int across = (n + rows - 1) / rows; // rows as even as they go (8 bots: 4 + 4, not 5 + 3)
        for (int i = 0; i < n; i++)
        {
            int row = i / across, col = i % across, inRow = row == rows - 1 ? n - row * across : across;
            int x0 = r.X + (r.Width + gap) * col / inRow, x1 = r.X + (r.Width + gap) * (col + 1) / inRow;
            int y0 = r.Y + (r.Height + gap) * row / rows, y1 = r.Y + (r.Height + gap) * (row + 1) / rows;
            shown[i].Bounds = new Rectangle(x0, y0, x1 - x0 - gap, y1 - y0 - gap);
        }
    }

    /// <summary>Over the columns: the bots' sums and the pictures' buttons; under them the views, the filters, the search.</summary>
    private sealed class TopBar : Control
    {
        private static readonly Font Title = new("Segoe UI Semibold", 7.5f), Value = new("Segoe UI Semibold", 11f), Small = new("Segoe UI Semibold", 8.25f);
        private readonly List<(string Label, string Value, Color Color)> _chips = [];
        private readonly List<(Rectangle Box, Action Click, string Tip)> _spots = [];
        private readonly TextBox _find;
        private readonly ProTip _tips = new() { InitialDelay = 500 };
        private string _tip = "";
        private Rectangle _findBox;
        private int _filter;
        private const int Row = 52;
        public const int Tall = Row + 42;
        public LogFilter Filter => LogFilter.All[_filter];
        public string Find => _find.Text;
        public bool Details { get; private set; }
        public bool Together { get; private set; }
        public event Action? Changed;
        public event Action? Screens;

        public TopBar()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            _find = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9f), PlaceholderText = "Günlükte ara…", Visible = false, TabStop = false };
            _find.TextChanged += (_, _) => { Invalidate(); Changed?.Invoke(); };
            _find.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Escape)
                    return;
                _find.Text = "";
                e.SuppressKeyPress = e.Handled = true;
                Parent?.Focus();
            };
            Controls.Add(_find);
        }

        /// <summary>Ctrl+F.</summary>
        public void Search() => _find.Focus();

        public void Choose(int filter, bool together)
        {
            (_filter, Together) = (filter, together);
            Invalidate();
            Changed?.Invoke();
        }

        public void Show(int all, List<BotCard> alive, int quiet, int sameIp)
        {
            _chips.Clear();
            if (all > 0)
            {
                int running = alive.Count(c => c.Running);
                _chips.Add(("ÇALIŞAN", $"{running} / {all}", running == all ? Theme.Green : Theme.Yellow));
                if (quiet > 0)
                    _chips.Add(("HABER YOK", quiet + " bot", Theme.Yellow));
                if (sameIp > 0)
                    _chips.Add(("AYNI IP", sameIp + " adres", Theme.Red));
                _chips.Add(("MOB", alive.Sum(c => c.Kills).ToString("N0"), Theme.Text));
                _chips.Add(("EXP", Big(alive.Sum(c => c.Exp)), Theme.Violet));
                long hourly = alive.Sum(c => PerHour(c.Exp, c.Run) ?? 0);
                if (hourly > 0)
                    _chips.Add(("EXP / SAAT", Big(hourly), Theme.Violet));
                _chips.Add(("YANG", Big(alive.Sum(c => c.Yang)), Theme.Gold));
                int deaths = alive.Sum(c => c.Deaths);
                _chips.Add(("ÖLÜM", deaths.ToString(), deaths > 0 ? Theme.Red : Theme.Text));
            }
            Invalidate();
        }

        private static int Wide(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding).Width;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);
            _spots.Clear();
            using (var line = new Pen(Theme.Border))
                g.DrawLine(line, 0, Height - 1, Width, Height - 1);
            // ── The sums ──
            int x = 14;
            Fx.CaptionMark(g, x, Row / 2f + 2, 26);
            x += 12;
            const TextFormatFlags Mid = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, "TÜM BOTLAR", Value, new Rectangle(x, 2, 140, Row), Theme.GoldLight, Mid);
            x += Wide("TÜM BOTLAR", Value) + 18;
            int right = Width - 12;
            Push(g, ref right, "Videolar", "film", "Yanımızda uzun duran oyuncuların videoları", OpenVideos);
            Push(g, ref right, "Analiz", "trend", "Kazanç geçmişi, hangi mob ne kazandırıyor, ne hızlı satılıyor", () => InsightForm.Open(InsightForm.Tab.Growth));
            Push(g, ref right, "Ekranlar", "screen", "Bütün botların oyun ekranı yan yana", () => Screens?.Invoke());
            foreach (var (label, value, color) in _chips)
            {
                int w = Math.Max(Wide(label, Title), Wide(value, Value)) + 24;
                if (x + w > right - 10)
                    break;
                var box = new RectangleF(x, 8, w, Row - 12);
                using (var path = Theme.RoundRect(box, 7))
                    Fx.Surface(g, path, box, Theme.Secondary);
                TextRenderer.DrawText(g, label, Title, new Rectangle(x, 11, w, 14), Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, value, Value, new Rectangle(x, 24, w, 20), color, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                x += w + 7;
            }

            // ── The views, the filters, the search ──
            const int h = 28;
            int y = Row + 5;
            x = 12;
            x = Segment(g, x, y, h, [("Yan yana", !Together, () => Choose(_filter, false), "Her bot kendi sütununda"),
                ("Birlikte", Together, () => Choose(_filter, true), "Bütün botlar tek listede, olay sırasıyla")]) + 12;
            right = Width - 12;
            Switch(g, ref right, y, h, "Eşya alma ayrıntısı", Details, "Her toplama tuşunun teknik kaydı (🔬)", () => { Details = !Details; Changed?.Invoke(); });
            int findW = Math.Clamp((Width - 700) / 3, 130, 230);
            _findBox = new Rectangle(right - findW, y, findW, h);
            right = _findBox.X - 10;
            using (var path = Theme.RoundRect(_findBox, h / 2f))
            using (var fill = new SolidBrush(Theme.Inset))
            using (var pen = new Pen(_find.TextLength > 0 ? Theme.Gold : Theme.BorderStrong))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            Icons.Draw(g, "search", new RectangleF(_findBox.X + 9, y + 7, 14, 14), Theme.Faint, 2.2f);
            var typed = new Rectangle(_findBox.X + 28, y + (h - _find.PreferredHeight) / 2 + 1, _findBox.Width - 40, _find.PreferredHeight);
            if (_find.Bounds != typed || !_find.Visible)
                (_find.Bounds, _find.Visible) = (typed, true);
            // The filters with their names; no room: only their signs (the chosen one's name stays).
            int whole = LogFilter.All.Sum(f => Wide(f.Name, Small) + 38);
            bool names = x + whole <= right;
            for (int i = 0; i < LogFilter.All.Length; i++)
            {
                var f = LogFilter.All[i];
                bool on = i == _filter;
                int w = names || on ? Wide(f.Name, Small) + 34 : 30;
                if (x + w > right)
                    break;
                var box = new Rectangle(x, y, w, h);
                using (var path = Theme.RoundRect(box, h / 2f))
                {
                    if (on)
                        Fx.Surface(g, path, box, Fx.Mix(Theme.Secondary, Theme.Gold, 0.2f), Theme.Gold);
                    else if (_over == box)
                    {
                        using var fill = new SolidBrush(Theme.Secondary);
                        g.FillPath(fill, path);
                    }
                }
                var ink = on ? Theme.GoldLight : _over == box ? Theme.Text : Theme.Muted;
                Icons.Draw(g, f.Icon, new RectangleF(x + 9, y + 8, 12, 12), ink, 2.3f);
                if (names || on)
                    TextRenderer.DrawText(g, f.Name, Small, new Rectangle(x + 25, y, w, h), ink, Mid);
                int chosen = i;
                _spots.Add((box, () => Choose(chosen, Together), names ? "" : f.Name));
                x += w + 4;
            }
        }

        /// <summary>A small button at the right of the sums.</summary>
        private void Push(Graphics g, ref int right, string text, string icon, string tip, Action click)
        {
            int w = Wide(text, Small) + 40, h = 30;
            var box = new Rectangle(right - w, (Row - h) / 2 + 2, w, h);
            right = box.X - 8;
            using (var path = Theme.RoundRect(box, h / 2f))
                Fx.Surface(g, path, box, _over == box ? Theme.SecondaryHover : Theme.Secondary);
            Icons.Draw(g, icon, new RectangleF(box.X + 11, box.Y + 8, 14, 14), Theme.GoldLight, 2f);
            TextRenderer.DrawText(g, text, Small, new Rectangle(box.X + 30, box.Y, w, h), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            _spots.Add((box, click, tip));
        }

        private int Segment(Graphics g, int x, int y, int h, (string Text, bool On, Action Click, string Tip)[] parts)
        {
            int all = parts.Sum(p => Wide(p.Text, Small) + 26) + 4;
            var back = new RectangleF(x, y, all, h);
            using (var path = Theme.RoundRect(back, h / 2f))
            using (var fill = new SolidBrush(Theme.Inset))
            using (var pen = new Pen(Theme.BorderStrong))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            x += 2;
            foreach (var (text, on, click, tip) in parts)
            {
                var box = new Rectangle(x, y + 2, Wide(text, Small) + 26, h - 4);
                if (on)
                    using (var path = Theme.RoundRect(box, box.Height / 2f))
                        Fx.Surface(g, path, box, Theme.Gold);
                TextRenderer.DrawText(g, text, Small, box, on ? Theme.OnGold : _over == box ? Theme.Text : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                _spots.Add((box, click, tip));
                x = box.Right;
            }
            return x + 2;
        }

        /// <summary>The folder with the videos of the players who stood by a bot, all the machines' together.</summary>
        private static void OpenVideos()
        {
            try
            {
                Directory.CreateDirectory(Bot.PlayerVideos.Folder);
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Bot.PlayerVideos.Folder) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Background.Quiet("Video klasörü", ex); }
        }

        private void Switch(Graphics g, ref int right, int y, int h, string text, bool on, string tip, Action click)
        {
            bool words = Width > 1080;
            int tw = words ? Wide(text, Small) : 0, w = tw + (words ? 50 : 40);
            var box = new Rectangle(right - w, y, w, h);
            right = box.X - 10;
            using (var path = Theme.RoundRect(box, h / 2f))
                Fx.Surface(g, path, box, on ? Fx.Mix(Theme.Secondary, Theme.Gold, 0.18f) : Theme.Secondary, on ? Theme.Gold : null);
            var knob = new RectangleF(box.X + 8, box.Y + (h - 12) / 2f, 24, 12);
            using (var path = Theme.RoundRect(knob, 6))
            using (var fill = new SolidBrush(on ? Theme.Gold : Theme.Inset))
                g.FillPath(fill, path);
            using (var dot = new SolidBrush(on ? Theme.OnGold : Theme.Faint))
                g.FillEllipse(dot, on ? knob.Right - 11 : knob.X + 1, knob.Y + 1, 10, 10);
            if (words)
                TextRenderer.DrawText(g, text, Small, new Rectangle(box.X + 39, box.Y, tw + 4, h), on ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            _spots.Add((box, click, words ? tip : text));
        }

        private Rectangle _over;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var (box, click, tip) = _spots.FirstOrDefault(s => s.Box.Contains(e.Location));
            Cursor = click != null ? Cursors.Hand : _findBox.Contains(e.Location) ? Cursors.IBeam : Cursors.Default;
            if (box != _over)
            {
                _over = box;
                Invalidate();
            }
            if ((tip ?? "") != _tip)
                _tips.SetToolTip(this, _tip = tip ?? "");
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _over = Rectangle.Empty;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (_findBox.Contains(e.Location))
                _find.Focus();
            else
                _spots.FirstOrDefault(s => s.Box.Contains(e.Location)).Click?.Invoke();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _tips.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>One bot: its card, then its log.</summary>
    private sealed class Column : Panel
    {
        public BotLogReader Reader { get; }
        public bool SameIp { get => _head.SameIp; set => _head.SameIp = value; }
        public event Action? Zoomed;
        public event Action? ScreenAsked;
        private readonly Head _head;
        private readonly LogFeed _feed = new() { Dock = DockStyle.Fill };

        public Column(BotLogReader reader)
        {
            Reader = reader;
            BackColor = Theme.Surface;
            Padding = new Padding(1);
            _head = new Head(reader) { Dock = DockStyle.Top, Height = Head.Full };
            _head.DoubleClick += (_, _) => Zoomed?.Invoke();
            _head.ScreenAsked += () => ScreenAsked?.Invoke();
            Controls.Add(_feed);
            Controls.Add(_head);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Low or narrow: the numbers on one line, more room for the log.
            _head.Tight = Height < 460 || Width < 300;
            _head.Height = _head.Tight ? Head.Compact : Head.Full;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(SameIp ? Theme.Red : Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        public void Take(List<LogStory> lines) => _feed.Add(lines);

        public void Filter(LogFilter filter, bool details, string find) => _feed.Show(filter, details, find);

        public void ShowCard()
        {
            _head.Invalidate();
            Invalidate();
        }
    }

    private static Color[] BotColors => [Theme.GoldLight, Theme.Blue, Color.FromArgb(240, 140, 200), Theme.Green, Theme.Violet, Color.FromArgb(255, 150, 120), Color.FromArgb(94, 214, 214), Color.FromArgb(190, 210, 110)];

    /// <summary>A bot's own colour in the list of all of them.</summary>
    private Color ColorOf(string bot) => BotColor(_columns.FindIndex(c => c.Reader.Key == bot));
    /// <summary>The colour of the bot standing at this place (by name).</summary>
    internal static Color BotColor(int place) => BotColors[Math.Max(0, place) % BotColors.Length];

    /// <summary>A line of the log file as a story; null: no such line (the rest of one before).</summary>
    internal static LogStory? Story(string line) => Parse(line) is { } parsed && parsed.Text.Length > 0 ? LogStory.Of(parsed.At, parsed.Text) : null;

    /// <summary>"2026-12-19 [14:13:02] text" as it stands in the log file; null: no such line (the rest of one before).</summary>
    internal static MainForm.LogLine? Parse(string line) =>
        line.Length > 22 && line[10] == ' ' && line[11] == '[' && line[20] == ']' &&
        DateTime.TryParseExact(line[..10] + line[11..21], "yyyy-MM-dd[HH:mm:ss]", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var at) ? MainForm.LogLine.Of(at, line[21..].Trim()) : null;

    /// <summary>The bot's card: name, mode, address, what it does, its bars and this run's numbers.</summary>
    private sealed class Head : Control
    {
        private readonly BotLogReader _reader;
        private static readonly Font NameFont = new("Segoe UI Semibold", 12.5f), Small = new("Segoe UI", 8.25f), NowFont = new("Segoe UI Semibold", 9f),
            Tiny = new("Segoe UI Semibold", 7f), Stat = new("Segoe UI Semibold", 10.5f), Initial = new("Segoe UI Semibold", 13f), Mono = new("Consolas", 9f);
        private Rectangle _ipBox, _screenBox, _pingBox;
        private bool _overScreen;
        public event Action? ScreenAsked;
        private DateTime _copiedAt = DateTime.MinValue;
        public bool SameIp { get; set; }
        public bool Tight { get; set; }
        public const int Full = 188, Compact = 160;

        public Head(BotLogReader reader)
        {
            _reader = reader;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool screen = _screenBox.Contains(e.Location);
            Cursor = screen || _ipBox.Contains(e.Location) || _pingBox.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            if (screen != _overScreen)
            {
                _overScreen = screen;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _overScreen = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (_screenBox.Contains(e.Location))
                ScreenAsked?.Invoke();
            if (_pingBox.Contains(e.Location))
                InsightForm.Open(InsightForm.Tab.Ping);
            // The address copied with a click.
            if (_ipBox.Contains(e.Location) && _reader.Card is { Ip.Length: > 0 } card)
            {
                try { Clipboard.SetText(card.Ip); _copiedAt = DateTime.Now; Invalidate(); }
                catch (System.Runtime.InteropServices.ExternalException) { }
            }
            base.OnMouseClick(e);
        }

        private static Color ModeColor(string mode) => mode switch { "Farm" => Theme.Green, "Pazar" => Theme.Gold, "Balık" => Theme.Blue, _ => Theme.Muted };

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool late = IsLate(_reader);
            var card = _reader.Card;
            int w = Width, pad = 12;
            var all = new RectangleF(0, 0, w, Height);
            using (var back = new LinearGradientBrush(all, late ? Fx.Mix(Theme.Secondary, Theme.Red, 0.16f) : Fx.Lift(Theme.Secondary, 0.03f), Theme.Surface, 90f))
                g.FillRectangle(back, all);
            const TextFormatFlags Line = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            void Text(string text, Font font, Color color, int x, int y, int width, int height, TextFormatFlags more = 0) =>
                TextRenderer.DrawText(g, text, font, new Rectangle(x, y, Math.Max(0, width), height), color, Line | more);
            int Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
            var tone = late ? Theme.Red : Tones.Of(card?.Tone ?? Tone.Neutral);
            using (var mark = new LinearGradientBrush(new Rectangle(0, 0, w, 3), tone, Fx.Mix(tone, Theme.Surface, 0.7f), 0f))
                g.FillRectangle(mark, 0, 0, w, 3);

            // ── Row 1: the round mark, the name and level, the mode ──
            string name = card?.Name ?? _reader.Key;
            var disc = new RectangleF(pad, 13, 38, 38);
            using (var fill = new LinearGradientBrush(disc, Fx.Mix(tone, Theme.Secondary, 0.35f), Fx.Mix(tone, Theme.Background, 0.65f), 45f))
                g.FillEllipse(fill, disc);
            using (var ring = new Pen(Fx.Mix(tone, Theme.Text, 0.25f), 1.5f))
                g.DrawEllipse(ring, disc);
            TextRenderer.DrawText(g, name.Length > 0 ? name[..1].ToUpperInvariant() : "?", Initial, Rectangle.Round(disc), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            // Alive: a small dot on the mark.
            using (var dot = new SolidBrush(late ? Theme.Red : card?.Running == true ? Theme.Green : Theme.Faint))
                g.FillEllipse(dot, disc.Right - 11, disc.Bottom - 11, 11, 11);
            using (var edge = new Pen(Theme.Secondary, 2))
                g.DrawEllipse(edge, disc.Right - 11, disc.Bottom - 11, 11, 11);
            int left = pad + 48;
            string mode = card?.Mode ?? "";
            int modeW = mode.Length > 0 ? Measure(mode.ToUpperInvariant(), Tiny) + 16 : 0;
            if (modeW > 0)
            {
                var pill = new RectangleF(w - pad - modeW, 15, modeW, 18);
                var mc = ModeColor(mode);
                using (var path = Theme.RoundRect(pill, 9))
                using (var fill = new SolidBrush(Color.FromArgb(46, mc)))
                using (var pen = new Pen(Color.FromArgb(150, mc)))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
                TextRenderer.DrawText(g, mode.ToUpperInvariant(), Tiny, Rectangle.Round(pill), mc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            int nameRoom = w - left - pad - modeW - 8;
            int nameW = Math.Min(nameRoom, Measure(name, NameFont));
            Text(name, NameFont, Theme.Text, left, 11, nameW, 24);
            if (card is { Level: > 0 })
            {
                string lv = "Sv " + card.Level;
                var badge = new RectangleF(left + nameW + 8, 16, Measure(lv, Tiny) + 12, 16);
                if (badge.Right < w - pad - modeW - 4)
                {
                    using (var path = Theme.RoundRect(badge, 4))
                    using (var fill = new SolidBrush(Theme.Inset))
                        g.FillPath(fill, path);
                    TextRenderer.DrawText(g, lv, Tiny, Rectangle.Round(badge), Theme.GoldLight, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
            var quiet = DateTime.UtcNow - _reader.SeenUtc;
            string seen = late || quiet > Late ? (quiet.TotalMinutes < 2 ? $"{quiet.TotalSeconds:0} sn" : $"{quiet.TotalMinutes:0} dk") + " önce" : "canlı";
            Text((card?.Run is { Length: > 0 } run ? run + "  ·  " : "") + seen, Small, late ? Theme.Red : Theme.Faint, left, 34, w - left - pad, 16);

            // ── Row 2: the internet address, the machine, how the log comes ──
            int y = 58;
            string ip = card is { Ip.Length: > 0 } ? card.Ip : "IP bilinmiyor";
            // Its screen: a button at the row's end (only its sign on a narrow card).
            bool words = w >= 400;
            int sw = words ? Measure("Ekranı göster", Small) + 34 : 32;
            _screenBox = new Rectangle(w - pad - sw, y - 1, sw, 24);
            using (var path = Theme.RoundRect(_screenBox, 12))
                Fx.Surface(g, path, _screenBox, _overScreen ? Fx.Mix(Theme.Secondary, Theme.Gold, 0.3f) : Fx.Mix(Theme.Secondary, Theme.Gold, 0.14f), Color.FromArgb(150, Theme.Gold));
            Icons.Draw(g, "screen", new RectangleF(_screenBox.X + 9, _screenBox.Y + 5, 14, 14), Theme.GoldLight, 2f);
            if (words)
                Text("Ekranı göster", Small, Theme.GoldLight, _screenBox.X + 27, _screenBox.Y, sw - 28, 24);
            bool copied = DateTime.Now - _copiedAt < TimeSpan.FromSeconds(2);
            string ipText = copied ? "Kopyalandı ✓" : ip;
            int ipW = Math.Min(Measure(ipText, Mono) + 30, _screenBox.X - pad - 6);
            _ipBox = new Rectangle(pad, y, ipW, 22);
            var ipColor = SameIp ? Theme.Red : card is { Ip.Length: > 0 } ? Theme.Blue : Theme.Faint;
            using (var path = Theme.RoundRect(_ipBox, 6))
            using (var fill = new SolidBrush(SameIp ? Fx.Mix(Theme.Inset, Theme.Red, 0.25f) : Theme.Inset))
            using (var pen = new Pen(Color.FromArgb(SameIp ? 200 : 90, ipColor)))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            DrawGlobe(g, pad + 8, y + 5, 12, ipColor);
            Text(ipText, Mono, SameIp ? Theme.Red : Theme.Text, pad + 24, y, ipW - 26, 22);
            string where = (SameIp ? "⚠ AYNI IP  ·  " : "") + (card?.Machine is { Length: > 0 } m ? m : "") +
                           (card == null ? "" : card.Via == "havuz" ? "  ·  havuzdan" : card.Via == "anlık" ? "  ·  anlık" : "  ·  yerel ağ");
            // The delay to the game's server (a click: over the weeks).
            int whereX = pad + ipW + 8;
            _pingBox = Rectangle.Empty;
            if (!late && card?.Ping is int ping && whereX + Measure(ping + " ms", NowFont) + 2 <= _screenBox.X - 6)
            {
                string ms = ping + " ms";
                int msW = Measure(ms, NowFont) + 2;
                _pingBox = new Rectangle(whereX, y, msW, 22);
                Text(ms, NowFont, PingChart.Tint(ping), whereX, y, msW, 22);
                whereX += msW + 8;
            }
            if (card is { Vpn.Length: > 0 } && !SameIp)
                where = card.Vpn + "  ·  " + where;
            if (_screenBox.X - 6 - whereX >= 34)
                Text(where.TrimStart(' ', '·'), Small, SameIp ? Theme.Red : Theme.Faint, whereX, y, _screenBox.X - 6 - whereX, 22);

            // ── Row 3: what it does now ──
            y = 88;
            string now = late ? "⚠ Bottan haber gelmiyor" : card is { Alert.Length: > 0 } ? "⚠ " + card.Alert : card?.Now ?? "";
            Text(now, NowFont, !late && card is { Alert.Length: > 0 } ? Theme.Yellow : tone, pad, y, w - 2 * pad, 18);
            if (card == null)
                return;

            // ── Row 4: bars ──
            y = 112;
            int half = (w - 2 * pad - 8) / 2;
            Bar(g, pad, y, half, card.Hp, Color.FromArgb(255, 79, 96), "HP");
            Bar(g, pad + half + 8, y, half, card.Mp, Theme.Blue, "MP");

            if (Tight)
            {
                Text(card.Shops is { } read ? $"{read.Read:N0} dükkân  ·  dakikada {read.Pace}  ·  {read.Deals} kelepir  ·  {read.Wanted} aranan" : $"{card.Kills:N0} mob  ·  {Big(card.Exp)} EXP  ·  {Big(card.Yang)} yang  ·  {card.Deaths} ölüm", Small, card.Deaths > 0 ? Theme.Text : Theme.Muted, pad, 135, w - 2 * pad, 15);
                using var line = new Pen(Theme.Border);
                g.DrawLine(line, 0, Height - 1, w, Height - 1);
                return;
            }
            // ── Row 5: numbers ──
            y = 136;
            // At the market no mobs are fought: what it reads instead of four zeros.
            var stats = card.Shops is { } shops ? new (string Label, string Value, Color Color)[]
            {
                ("DÜKKÂN", shops.Read.ToString("N0"), Theme.Text), ("DAKİKADA", shops.Pace, shops.IsSlow ? Theme.Yellow : Theme.Green),
                ("KELEPİR", shops.Deals.ToString("N0"), shops.Deals > 0 ? Theme.Gold : Theme.Text), ("ARANAN", shops.Wanted.ToString("N0"), shops.Wanted > 0 ? Theme.GoldLight : Theme.Text),
            } : new (string Label, string Value, Color Color)[]
            {
                ("MOB", card.Kills.ToString("N0"), Theme.Text), ("EXP", Big(card.Exp), Theme.Violet), ("YANG", Big(card.Yang), Theme.Gold),
                ("ÖLÜM", card.Deaths.ToString(), card.Deaths > 0 ? Theme.Red : Theme.Text),
            };
            int cell = (w - 2 * pad - 3 * 6) / 4;
            for (int i = 0; i < stats.Length; i++)
            {
                var box = new RectangleF(pad + i * (cell + 6), y, cell, 34);
                using (var path = Theme.RoundRect(box, 6))
                using (var fill = new SolidBrush(Theme.Inset))
                    g.FillPath(fill, path);
                TextRenderer.DrawText(g, stats[i].Label, Tiny, new Rectangle((int)box.X, (int)box.Y + 2, cell, 12), Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, stats[i].Value, Stat, new Rectangle((int)box.X, (int)box.Y + 14, cell, 18), stats[i].Color,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
            y = 172;
            string bag = $"🎒 Çanta {(card.BagFree is int free ? free + " boş" : "—")}    🧪 İksir {Count(card.HpPotions)} / {Count(card.MpPotions)}";
            Text(bag, Small, card.BagFree is <= 4 ? Theme.Yellow : Theme.Muted, pad, y, w - 2 * pad - 92, 14);
            // Points nobody spent: strength left lying (only the user spends them).
            if (card.Points is { Length: > 0 } points && Measure(bag, Small) + 14 is var bagW && w - 2 * pad - 92 - bagW >= 40)
                Text("⬆ " + points, Small, Theme.GoldLight, pad + bagW, y, w - 2 * pad - 92 - bagW, 14);
            // How well it does, on the right: the first thing compared between the bots.
            if (card.Shops != null)
                Text($"{card.Shops.Round}. tur", Small, Theme.Gold, w - pad - 90, y, 90, 14, TextFormatFlags.Right);
            else if (PerHour(card.Exp, card.Run) is long hourly)
                Text(Big(hourly) + " EXP/sa", Small, Theme.Violet, w - pad - 90, y, 90, 14, TextFormatFlags.Right);
            using var under = new Pen(Theme.Border);
            g.DrawLine(under, 0, Height - 1, w, Height - 1);
        }

        private static void DrawGlobe(Graphics g, float x, float y, float s, Color color)
        {
            using var pen = new Pen(color, 1.2f);
            g.DrawEllipse(pen, x, y, s, s);
            g.DrawEllipse(pen, x + s * 0.28f, y, s * 0.44f, s);
            g.DrawLine(pen, x, y + s / 2, x + s, y + s / 2);
        }

        private static string Count(int? n) => n?.ToString("N0") ?? "—";

        private static void Bar(Graphics g, int x, int y, int w, double? value, Color color, string name)
        {
            var r = new RectangleF(x, y, w, 18);
            using (var path = Theme.RoundRect(r, 5))
            using (var back = new SolidBrush(Theme.Inset))
                g.FillPath(back, path);
            if (value is double v && v > 0.02)
            {
                var part = new RectangleF(x, y, (float)(w * Math.Clamp(v, 0, 1)), 18);
                using var path = Theme.RoundRect(part, 5);
                using var fill = new LinearGradientBrush(part, Fx.Lift(color, 0.12f), Fx.Mix(color, Theme.Background, 0.35f), 90f);
                g.FillPath(fill, path);
                using var shine = new SolidBrush(Color.FromArgb(40, 255, 255, 255));
                g.FillRectangle(shine, part.X + 3, part.Y + 2, Math.Max(0, part.Width - 6), 4);
            }
            TextRenderer.DrawText(g, value is double shown ? $"{name}  %{shown * 100:0}" : name + "  —", Small, Rectangle.Round(r), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
