using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// "Tüm günlükler": every bot's log side by side, a column each, with what it does now on top (see <see cref="AllLogs"/>).
/// Opened from the Sistem page, or on its own with "PARDUS.exe --gunlukler" (no game, no bot on this computer).
/// </summary>
internal sealed class AllLogsForm : Form
{
    public const string Arg = "--gunlukler";
    /// <summary>A bot not heard of this long is left out; its column warns well before.</summary>
    /// <summary>A bot not heard of this long is taken off (the user 2026-12-22: only the ones open now; the pool brings a note a minute).</summary>
    internal static readonly TimeSpan Forgotten = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan Late = TimeSpan.FromSeconds(30);

    private readonly string _folder;
    private readonly List<Column> _columns = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Label _sum, _help;
    private readonly CheckBox _important;
    private readonly Panel _area;
    private bool _looking;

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
        var top = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.Background };
        _important = new CheckBox
        {
            Text = "Yalnız önemli satırlar", Dock = DockStyle.Right, Width = 190, ForeColor = Theme.Text, Cursor = Cursors.Hand,
        };
        _important.CheckedChanged += (_, _) => { foreach (var c in _columns) c.Filter(_important.Checked); };
        _sum = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI Semibold", 10f), Padding = new Padding(10, 0, 0, 0), AutoEllipsis = true };
        top.Controls.Add(_sum);
        top.Controls.Add(_important);
        _area = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        _help = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 11f),
        };
        _area.Controls.Add(_help);
        _area.Resize += (_, _) => Arrange();
        Controls.Add(_area);
        Controls.Add(top);
        Load += (_, _) => Fx.Polish(this);
        // The folder given: the tests' / a trial's; else the machines' logs are taken from now on.
        if (folder == null)
            _ = Task.Run(() => { AllLogsNet.Allow(); AllLogs.Listen(); });
        _timer.Tick += async (_, _) => await LookAsync();
        Shown += async (_, _) => { await LookAsync(); _timer.Start(); };
        FormClosed += (_, _) => _timer.Dispose();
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
                column = new Column(reader, _important.Checked);
                _columns.Add(column);
                _area.Controls.Add(column);
                changed = true;
            }
            column.Take(lines);
        }
        if (changed)
        {
            _columns.Sort((a, b) => string.Compare(a.Reader.Key, b.Reader.Key, StringComparison.CurrentCultureIgnoreCase));
            _help.Visible = _columns.Count == 0;
            Arrange();
        }
        if (_columns.Count == 0)
        {
            string help = "Henüz günlük gönderen bot yok.\n\nVMware makinelerindeki PARDUS'lar güncelse ve karakterleri oyundaysa\nyarım dakika içinde kendiliğinden burada görünür.\n\n" + AllLogsNet.State;
            if (_help.Text != help)
                _help.Text = help;
        }
        var cards = _columns.Select(c => c.Reader).Where(r => r.Card != null).ToList();
        var alive = cards.Where(r => !IsLate(r)).Select(r => r.Card!).ToList();
        int quiet = cards.Count - alive.Count;
        _sum.Text = cards.Count == 0 ? "" : $"{alive.Count(c => c.Running)} / {cards.Count} bot çalışıyor  ·  {alive.Sum(c => c.Kills):N0} mob  ·  " +
            $"{Big(alive.Sum(c => c.Exp))} EXP  ·  {Big(alive.Sum(c => c.Yang))} yang  ·  {alive.Sum(c => c.Deaths)} ölüm" + (quiet > 0 ? $"  ·  ⚠ {quiet} bottan haber yok" : "");
        _sum.ForeColor = quiet > 0 ? Theme.Yellow : Theme.Text;
    }

    internal static bool IsLate(BotLogReader reader) => DateTime.UtcNow - reader.SeenUtc > Late;

    internal static string Big(long n) => n >= 1_000_000 ? $"{n / 1e6:0.##} M" : n >= 10_000 ? $"{n / 1e3:0.#} B" : n.ToString("N0");

    private void Arrange()
    {
        int n = _columns.Count;
        if (n == 0)
            return;
        const int gap = 6;
        int w = _area.ClientSize.Width, h = _area.ClientSize.Height;
        for (int i = 0; i < n; i++)
        {
            int x0 = gap + (w - gap) * i / n, x1 = gap + (w - gap) * (i + 1) / n;
            _columns[i].Bounds = new Rectangle(x0, 0, x1 - x0 - gap, h - gap);
        }
    }

    /// <summary>One bot: its state, then its log.</summary>
    private sealed class Column : Panel
    {
        private const int KeepLines = 1500, ShowLines = 300;
        public BotLogReader Reader { get; }
        private readonly Head _head;
        private readonly RichTextBox _box;
        private readonly Font _bold;
        private readonly List<MainForm.LogLine> _lines = [];
        private readonly List<MainForm.LogLine> _held = [];
        private bool _important;
        private int _shown;

        public Column(BotLogReader reader, bool important)
        {
            Reader = reader;
            _important = important;
            BackColor = Theme.Surface;
            _head = new Head(reader) { Dock = DockStyle.Top, Height = 124 };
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
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 2, 4), BackColor = Theme.Surface };
            pad.Controls.Add(_box);
            Controls.Add(pad);
            Controls.Add(_head);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _bold.Dispose();
            base.Dispose(disposing);
        }

        public void Take(List<string> lines)
        {
            _head.Invalidate();
            _held.AddRange(lines.Select(Parse).OfType<MainForm.LogLine>());
            bool read = _box.IsHandleCreated && Form.ActiveForm == FindForm() && _box.ClientRectangle.Contains(_box.PointToClient(Cursor.Position));
            if (!read || _shown == 0)
                Flush();
        }

        public void Filter(bool important)
        {
            _important = important;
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

        private bool Wanted(MainForm.LogLine line) => !_important || Important(line);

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
            Add(line.At.ToString("HH:mm:ss") + "  ", Theme.Faint, _box.Font);
            Add(line.Text + "\n", color, line.Tone == Tone.Red ? _bold : _box.Font);
        }
    }

    /// <summary>Deaths, warnings, sales, levels, the special items: what "Yalnız önemli satırlar" leaves.</summary>
    internal static bool Important(MainForm.LogLine line) =>
        line.Kind is "dead" or "warn" or "sell" or "level" or "channel" || line.Text.AsSpan().TrimStart() is var t &&
        (t.StartsWith("⭐") || t.StartsWith("💎") || t.StartsWith("🛍") || t.StartsWith("🎉") || t.StartsWith("🎯") || t.StartsWith("🪨"));

    /// <summary>"2026-12-19 [14:13:02] text" as it stands in the log file; null: no such line (the rest of one before).</summary>
    internal static MainForm.LogLine? Parse(string line) =>
        line.Length > 22 && line[10] == ' ' && line[11] == '[' && line[20] == ']' &&
        DateTime.TryParseExact(line[..10] + line[11..21], "yyyy-MM-dd[HH:mm:ss]", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var at) ? MainForm.LogLine.Of(at, line[21..].Trim()) : null;

    /// <summary>The bot's name, what it does, its bars and this run's numbers.</summary>
    private sealed class Head : Control
    {
        private readonly BotLogReader _reader;
        private static readonly Font NameFont = new("Segoe UI Semibold", 11f), Small = new("Segoe UI", 8.25f), NowFont = new("Segoe UI Semibold", 8.75f);

        public Head(BotLogReader reader)
        {
            _reader = reader;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            bool late = IsLate(_reader);
            g.Clear(late ? Fx.Mix(Theme.Secondary, Theme.Red, 0.18f) : Theme.Secondary);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var card = _reader.Card;
            int w = Width, pad = 10, unit = Font.Height;
            const TextFormatFlags Line = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            void Text(string text, Font font, Color color, int x, int y, int width, int height, TextFormatFlags more = 0) =>
                TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, height), color, Line | more);
            var tone = late ? Theme.Red : Tones.Of(card?.Tone ?? Tone.Neutral);
            using (var mark = new SolidBrush(tone))
                g.FillRectangle(mark, 0, 0, w, 3);
            string run = card?.Run ?? "";
            int runWidth = Math.Min(w / 3, TextRenderer.MeasureText(run, Small).Width);
            Text((card?.Name ?? _reader.Key) + (card is { Level: > 0 } ? $"  ·  Sv {card.Level}" : ""), NameFont, Theme.Text, pad, 8, w - 2 * pad - runWidth - 4, 22);
            Text(run, Small, Theme.Faint, w - pad - runWidth, 8, runWidth, 22, TextFormatFlags.Right);
            var quiet = DateTime.UtcNow - _reader.SeenUtc;
            string now = late ? $"⚠ {(quiet.TotalMinutes < 2 ? $"{quiet.TotalSeconds:0} sn" : quiet.TotalHours < 2 ? $"{quiet.TotalMinutes:0} dk" : $"{quiet.TotalHours:0} sa")} önceden beri haber yok"
                : card is { Alert.Length: > 0 } ? "⚠ " + card.Alert : card?.Now ?? "";
            Text(now, NowFont, !late && card is { Alert.Length: > 0 } ? Theme.Yellow : tone, pad, 32, w - 2 * pad, 18);
            if (card == null)
                return;
            int half = (w - 2 * pad - 8) / 2;
            Bar(g, pad, 56, half, card.Hp, Color.FromArgb(255, 79, 96), "HP");
            Bar(g, pad + half + 8, 56, half, card.Mp, Theme.Blue, "MP");
            Text($"Çanta {(card.BagFree is int free ? free + " boş" : "—")}  ·  İksir {Count(card.HpPotions)} / {Count(card.MpPotions)}", Small,
                card.BagFree is <= 4 ? Theme.Yellow : Theme.Muted, pad, 80, w - 2 * pad, 18);
            Text($"{card.Deaths} ölüm  ·  {card.Kills:N0} mob  ·  {Big(card.Exp)} EXP  ·  {Big(card.Yang)} yang", Small,
                card.Deaths > 0 ? Theme.Text : Theme.Muted, pad, 99, w - 2 * pad, 18);
        }

        private static string Count(int? n) => n?.ToString("N0") ?? "—";

        private static void Bar(Graphics g, int x, int y, int w, double? value, Color color, string name)
        {
            var r = new RectangleF(x, y, w, 16);
            using (var path = Theme.RoundRect(r, 4))
            using (var back = new SolidBrush(Theme.Inset))
                g.FillPath(back, path);
            if (value is double v && v > 0.02)
            {
                using var path = Theme.RoundRect(new RectangleF(x, y, (float)(w * Math.Clamp(v, 0, 1)), 16), 4);
                using var fill = new SolidBrush(Color.FromArgb(170, color));
                g.FillPath(fill, path);
            }
            TextRenderer.DrawText(g, value is double shown ? $"{name} %{shown * 100:0}" : name + " —", Small, new Rectangle(x, y, w, 16), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
