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
        _top = new TopBar { Dock = DockStyle.Top, Height = 58 };
        _top.Changed += () => { foreach (var c in _columns) c.Filter(_top.Important, _top.Details); };
        _area = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(8, 6, 8, 8) };
        _help = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 11f),
        };
        _area.Controls.Add(_help);
        _area.Resize += (_, _) => Arrange();
        Controls.Add(_area);
        Controls.Add(_top);
        Load += (_, _) => Fx.Polish(this);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape && _focus != null)
                FocusOn(null);
        };
        // The folder given: the tests' / a trial's; else the machines' logs are taken from now on.
        if (folder == null)
            _ = Task.Run(() => { AllLogsNet.Allow(); AllLogs.Listen(); });
        _timer.Tick += async (_, _) => await LookAsync();
        Shown += async (_, _) => { await LookAsync(); _timer.Start(); };
        FormClosed += (_, _) => _timer.Dispose();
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

    /// <summary>The window of this PARDUS: shown, or brought to the front.</summary>
    public static void Open()
    {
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
        if (_looking || IsDisposed)
            return;
        _looking = true;
        try
        {
            var known = _columns.ToDictionary(c => c.Reader.Key, c => c.Reader);
            var read = await Task.Run(() => BotLogReader.Keys(_folder, Forgotten)
                .Select(k => known.GetValueOrDefault(k) ?? new BotLogReader(_folder, k)).Select(r => (Reader: r, Lines: r.Read())).ToList());
            if (!IsDisposed)
                Show(read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the folder for a moment not there
        finally { _looking = false; }
    }

    private void Show(List<(BotLogReader Reader, List<string> Lines)> read)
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
                column = new Column(reader, _top.Important, _top.Details);
                column.Zoomed += () => FocusOn(column.Reader.Key);
                _columns.Add(column);
                _area.Controls.Add(column);
                changed = true;
            }
            column.Take(lines);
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
            c.Invalidate(true);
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
        var shown = _focus == null ? _columns : _columns.Where(c => c.Reader.Key == _focus).ToList();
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

    /// <summary>The summary and the two switches over the columns.</summary>
    private sealed class TopBar : Control
    {
        private static readonly Font Title = new("Segoe UI Semibold", 8.25f), Value = new("Segoe UI Semibold", 11f), Small = new("Segoe UI", 8f);
        private readonly List<(string Label, string Value, Color Color)> _chips = [];
        private Rectangle _importantBox, _detailsBox, _videosBox;
        public bool Important { get; private set; }
        public bool Details { get; private set; }
        public event Action? Changed;

        public TopBar()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.Default;
        }

        public void Show(int all, List<BotCard> alive, int quiet, int sameIp)
        {
            _chips.Clear();
            if (all > 0)
            {
                int running = alive.Count(c => c.Running);
                _chips.Add(("ÇALIŞAN", $"{running} / {all}", running == all ? Theme.Green : Theme.Yellow));
                _chips.Add(("MOB", alive.Sum(c => c.Kills).ToString("N0"), Theme.Text));
                _chips.Add(("EXP", Big(alive.Sum(c => c.Exp)), Theme.Violet));
                long hourly = alive.Sum(c => PerHour(c.Exp, c.Run) ?? 0);
                if (hourly > 0)
                    _chips.Add(("EXP / SAAT", Big(hourly), Theme.Violet));
                _chips.Add(("YANG", Big(alive.Sum(c => c.Yang)), Theme.Gold));
                int deaths = alive.Sum(c => c.Deaths);
                _chips.Add(("ÖLÜM", deaths.ToString(), deaths > 0 ? Theme.Red : Theme.Text));
                if (quiet > 0)
                    _chips.Add(("HABER YOK", quiet + " bot", Theme.Yellow));
                if (sameIp > 0)
                    _chips.Add(("AYNI IP", sameIp + " adres", Theme.Red));
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);
            using (var line = new Pen(Theme.Border))
                g.DrawLine(line, 0, Height - 1, Width, Height - 1);
            int x = 14;
            Fx.CaptionMark(g, x, Height / 2f, 26);
            x += 12;
            TextRenderer.DrawText(g, "TÜM BOTLAR", Value, new Rectangle(x, 0, 140, Height), Theme.GoldLight, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += TextRenderer.MeasureText("TÜM BOTLAR", Value).Width + 18;
            // Switches on the right first: the chips take what is left.
            int right = Width - 12;
            _detailsBox = Switch(g, ref right, "Eşya alma ayrıntısı", Details);
            _importantBox = Switch(g, ref right, "Yalnız önemli", Important);
            _videosBox = Push(g, ref right, "🎬 Videolar");
            foreach (var (label, value, color) in _chips)
            {
                int w = Math.Max(TextRenderer.MeasureText(label, Title).Width, TextRenderer.MeasureText(value, Value).Width) + 22;
                if (x + w > right - 10)
                    break;
                var box = new RectangleF(x, 9, w, Height - 18);
                using (var path = Theme.RoundRect(box, 7))
                    Fx.Surface(g, path, box, Theme.Secondary);
                TextRenderer.DrawText(g, label, Title, new Rectangle(x, 11, w, 15), Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, value, Value, new Rectangle(x, 25, w, 20), color, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                x += w + 8;
            }
        }

        /// <summary>A small button, the switches' height.</summary>
        private Rectangle Push(Graphics g, ref int right, string text)
        {
            int w = TextRenderer.MeasureText(text, Small).Width + 20, h = 26;
            var box = new Rectangle(right - w, (Height - h) / 2, w, h);
            right = box.X - 8;
            using (var path = Theme.RoundRect(box, h / 2f))
                Fx.Surface(g, path, box, Theme.Secondary);
            TextRenderer.DrawText(g, text, Small, box, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            return box;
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

        private Rectangle Switch(Graphics g, ref int right, string text, bool on)
        {
            int tw = TextRenderer.MeasureText(text, Small).Width, w = tw + 46, h = 26;
            var box = new Rectangle(right - w, (Height - h) / 2, w, h);
            right = box.X - 8;
            using (var path = Theme.RoundRect(box, h / 2f))
                Fx.Surface(g, path, box, on ? Fx.Mix(Theme.Secondary, Theme.Gold, 0.18f) : Theme.Secondary, on ? Theme.Gold : null);
            var knob = new RectangleF(box.X + 8, box.Y + 7, 24, 12);
            using (var path = Theme.RoundRect(knob, 6))
            using (var fill = new SolidBrush(on ? Theme.Gold : Theme.Inset))
                g.FillPath(fill, path);
            using (var dot = new SolidBrush(on ? Theme.OnGold : Theme.Faint))
                g.FillEllipse(dot, on ? knob.Right - 11 : knob.X + 1, knob.Y + 1, 10, 10);
            TextRenderer.DrawText(g, text, Small, new Rectangle(box.X + 38, box.Y, tw + 4, h), on ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return box;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Cursor = _importantBox.Contains(e.Location) || _detailsBox.Contains(e.Location) || _videosBox.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (_videosBox.Contains(e.Location))
            {
                OpenVideos();
                return;
            }
            if (_importantBox.Contains(e.Location))
                Important = !Important;
            else if (_detailsBox.Contains(e.Location))
                Details = !Details;
            else
                return;
            Invalidate();
            Changed?.Invoke();
        }
    }

    /// <summary>One bot: its card, then its log.</summary>
    private sealed class Column : Panel
    {
        private const int KeepLines = 1500, ShowLines = 300;
        public BotLogReader Reader { get; }
        public bool SameIp { get => _head.SameIp; set => _head.SameIp = value; }
        public event Action? Zoomed;
        private readonly Head _head;
        private readonly RichTextBox _box;
        private readonly Font _bold;
        private readonly List<MainForm.LogLine> _lines = [];
        private readonly List<MainForm.LogLine> _held = [];
        private bool _important, _details;
        private int _shown;

        public Column(BotLogReader reader, bool important, bool details)
        {
            Reader = reader;
            _important = important;
            _details = details;
            BackColor = Theme.Surface;
            Padding = new Padding(1);
            _head = new Head(reader) { Dock = DockStyle.Top, Height = Head.Full };
            _head.DoubleClick += (_, _) => Zoomed?.Invoke();
            _box = new RichTextBox
            {
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, ReadOnly = true, WordWrap = true, DetectUrls = false, TabStop = false,
                ScrollBars = RichTextBoxScrollBars.Vertical, BackColor = Theme.Surface, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.75f),
            };
            _bold = new Font(_box.Font, FontStyle.Bold);
            Theme.DarkScrollBars(_box);
            // Read in peace: nothing moves while the mouse is over the text.
            _box.MouseLeave += (_, _) => Flush();
            _box.Resize += (_, _) => ToEnd();
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 6, 2, 6), BackColor = Theme.Surface };
            pad.Controls.Add(_box);
            Controls.Add(pad);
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _bold.Dispose();
            base.Dispose(disposing);
        }

        public void Take(List<string> lines)
        {
            _held.AddRange(lines.Select(Parse).OfType<MainForm.LogLine>());
            bool read = _box.IsHandleCreated && Form.ActiveForm == FindForm() && _box.ClientRectangle.Contains(_box.PointToClient(Cursor.Position));
            if (!read || _shown == 0)
                Flush();
        }

        public void Filter(bool important, bool details)
        {
            (_important, _details) = (important, details);
            Again();
        }

        private void Flush()
        {
            if (_held.Count == 0)
                return;
            var held = _held.ToList();
            _held.Clear();
            _lines.AddRange(held);
            if (_lines.Count > KeepLines)
                _lines.RemoveRange(0, _lines.Count - KeepLines);
            var show = held.Where(Wanted).ToList();
            if (_shown + show.Count > 2 * ShowLines)
            {
                Again();
                return;
            }
            foreach (var line in show)
                Put(line);
            if (show.Count > 0)
                ToEnd();
        }

        private void Again()
        {
            _box.Clear();
            _shown = 0;
            foreach (var line in _lines.Where(Wanted).TakeLast(ShowLines))
                Put(line);
            ToEnd();
        }

        private bool Wanted(MainForm.LogLine line) => (!_important || Important(line)) && (_details || !Detail(line));

        private void ToEnd()
        {
            // The last line at the bottom edge (ScrollToCaret put it at the top: an empty column).
            if (_box.IsHandleCreated)
                SendMessage(_box.Handle, WmVScroll, SbBottom, 0);
        }

        private const int WmVScroll = 0x115, SbBottom = 7;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern nint SendMessage(nint window, int message, nint w, nint l);

        private void Put(MainForm.LogLine line)
        {
            void Add(string text, Color color, Font font)
            {
                _box.Select(_box.TextLength, 0);
                _box.SelectionColor = color;
                _box.SelectionFont = font;
                _box.SelectedText = text;
            }
            _shown++;
            var color = line.Tone switch { Tone.Red => Theme.Red, Tone.Amber => Theme.Yellow, Tone.Green => Theme.Green, _ => Important(line) ? Theme.Text : Theme.Muted };
            // A long line wraps under its text, not under its time.
            _box.Select(_box.TextLength, 0);
            _box.SelectionIndent = 0;
            _box.SelectionHangingIndent = TextRenderer.MeasureText("00:00:00  ", _box.Font).Width;
            Add(line.At.ToString("HH:mm:ss") + "  ", Theme.Faint, _box.Font);
            Add(line.Text + "\n", color, line.Tone == Tone.Red ? _bold : _box.Font);
        }
    }

    /// <summary>The pick-up details (🔬 Z …): half the log, for looking into a pick-up only.</summary>
    internal static bool Detail(MainForm.LogLine line) => line.Text.AsSpan().TrimStart().StartsWith("🔬");

    /// <summary>Deaths, warnings, sales, levels, the special items: what "Yalnız önemli satırlar" leaves.</summary>
    internal static bool Important(MainForm.LogLine line) =>
        line.Kind is "dead" or "warn" or "sell" or "level" or "channel" || line.Text.AsSpan().TrimStart() is var t &&
        (t.StartsWith("⭐") || t.StartsWith("💎") || t.StartsWith("🛍") || t.StartsWith("🎉") || t.StartsWith("🎯") || t.StartsWith("🪨"));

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
        private Rectangle _ipBox;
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
            Cursor = _ipBox.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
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
            bool copied = DateTime.Now - _copiedAt < TimeSpan.FromSeconds(2);
            string ipText = copied ? "Kopyalandı ✓" : ip;
            int ipW = Measure(ipText, Mono) + 30;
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
                           (card == null ? "" : card.Via == "havuz" ? "  ·  havuzdan" : "  ·  yerel ağ");
            Text(where.TrimStart(' ', '·'), Small, SameIp ? Theme.Red : Theme.Faint, pad + ipW + 8, y, w - 2 * pad - ipW - 8, 22);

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
                Text($"{card.Kills:N0} mob  ·  {Big(card.Exp)} EXP  ·  {Big(card.Yang)} yang  ·  {card.Deaths} ölüm", Small, card.Deaths > 0 ? Theme.Text : Theme.Muted, pad, 135, w - 2 * pad, 15);
                using var line = new Pen(Theme.Border);
                g.DrawLine(line, 0, Height - 1, w, Height - 1);
                return;
            }
            // ── Row 5: numbers ──
            y = 136;
            var stats = new (string Label, string Value, Color Color)[]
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
            Text($"🎒 Çanta {(card.BagFree is int free ? free + " boş" : "—")}    🧪 İksir {Count(card.HpPotions)} / {Count(card.MpPotions)}", Small,
                card.BagFree is <= 4 ? Theme.Yellow : Theme.Muted, pad, y, w - 2 * pad - 92, 14);
            // How well it does, on the right: the first thing compared between the bots.
            if (PerHour(card.Exp, card.Run) is long hourly)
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
