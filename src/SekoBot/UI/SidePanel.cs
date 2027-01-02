using System.Drawing.Drawing2D;
using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>
/// The small mode with one game on the computer: a panel as tall as the game, on its right (the user: one game per
/// device now; the side has the room — a 720-high game leaves little under it on a 1080 screen). On top who and what
/// the bot does, HP / MP and the hour's numbers; under them four pages — DURUM (the panel's six tiles), EŞYALAR
/// (this run's items: picked, thrown, sold; the user missed them), GÜNLÜK (the latest lines of the log, coloured) and
/// HARİTA (the live map) — and the buttons. Tied to the game window (above it, hidden with it, moved with it); it
/// never takes the focus from the game.
/// </summary>
internal sealed partial class SidePanel : Form
{
    /// <summary>What the bot does now and the tiles (the panel's "DURUM").</summary>
    /// <param name="RunTime">How long this run has played (breaks not counted).</param>
    /// <param name="Run">This run in big numbers (the top card of DURUM).</param>
    /// <param name="Pace">The run's pace in words (per hour).</param>
    internal sealed record Summary(string Now, Tone NowTone, IReadOnlyList<StatusSummary.Tile> Tiles, string RunTime = "",
        IReadOnlyList<(string Caption, string Value, Tone Tone)>? Run = null, string Pace = "")
    {
        internal (string Text, Color Color) InputMode { get; init; } = ("", Theme.Muted);
        /// <summary>Per hour, one for each of <see cref="Run"/>'s numbers (shown under it); empty: <see cref="Pace"/> instead.</summary>
        internal IReadOnlyList<string> Rates { get; init; } = [];
        /// <summary>The farm's three chips under EXP (not the numbers the cards below already show).</summary>
        internal IReadOnlyList<(string Caption, string Value)>? Chips { get; init; }
        /// <summary>The bag slot by slot (the farm's bag card) and what is to be sold / thrown.</summary>
        internal Bag? BagView { get; init; }
        /// <summary>What needs the user's eye now (shown on top of DURUM; nothing when all is well).</summary>
        internal IReadOnlyList<(string Text, Tone Tone, int Tab)> Alerts { get; init; } = [];
        /// <summary>What failed lately, newest first (a red card on top of DURUM till cleared).</summary>
        internal IReadOnlyList<FailureList.Entry> Failures { get; init; } = [];
        /// <summary>EXP gained in each 5 minutes of the last hour, oldest first (the run card's little chart).</summary>
        internal IReadOnlyList<long> ExpHistory { get; init; } = [];
        /// <summary>The EXP bonus and the item that gives one (null: not shown).</summary>
        internal StatusSummary.Tile? Bonus { get; init; }
        /// <summary>The quick controls' values: the most mobs to gather, attack on.</summary>
        internal int PullMax { get; init; }
        internal bool Attack { get; init; } = true;
        /// <summary>The GÖRÜNTÜ mode: only what it does is shown (no EXP, bag, items, map, quick controls).</summary>
        internal bool Vision { get; init; }
    }

    /// <summary>The bag for the panel: each slot's colour, free places, to sell / to throw, the last market visit.</summary>
    /// <summary>How many items of a kind the bag holds: a tall item once, not for each of its two slots (the panel said
    /// "3 atılacak" for a spear and one other).</summary>
    internal static int ItemsOf(Bag bag, SekoBot.Bot.BotEngine.SlotKind kind)
    {
        const int cols = SekoBot.Vision.ScreenInventory.Columns;
        var lower = bag.Items is { } its
            ? Enumerable.Range(0, its.Length).Where(i => its[i].Tall).Select(i => i + cols).ToHashSet() : [];
        return Enumerable.Range(0, bag.Slots.Length).Count(i => bag.Slots[i] == kind && !lower.Contains(i));
    }

    internal sealed record Bag(SekoBot.Bot.BotEngine.SlotKind[] Slots, int Free, int Sell, int Throw, string LastShop)
    {
        /// <summary>GÖRÜNTÜ: each slot's picture as the inventory showed it (null: none kept; then coloured squares).</summary>
        public Image?[]? Pictures { get; init; }
        /// <summary>GÖRÜNTÜ: each slot's item (name, how many, the seller's price for one, sure or a guess): shown when
        /// the pointer is over it.</summary>
        public (string? Name, int Count, long? Price, bool Sure, bool Tall)[]? Items { get; init; }
    }

    /// <summary>The quick controls under the pages (farm only): the most mobs −/+, throw / sell now, attack on / off.</summary>
    public Action<int>? PullBy { get; set; }
    public Action? CleanNow { get; set; }
    /// <summary>GÖRÜNTÜ: "Satışa şimdi git" on DURUM.</summary>
    public Action? SellNow { get; set; }
    /// <summary>GÖRÜNTÜ: an item's picture taught by hand (EŞYALAR's "Eşya tanıt").</summary>
    public Action? TeachItem { get; set; }
    private RectangleF _teachButton;
    public Action? ToggleAttack { get; set; }
    /// <summary>"Alanı kaydet": where the character stands becomes the farm area.</summary>
    public Action? SaveSpot { get; set; }
    /// <summary>A settings page opened in the big window (a card or a warning clicked).</summary>
    public Action<int>? OpenSettings { get; set; }
    /// <summary>The failures card clicked: cleared (seen).</summary>
    public Action? ClearFailures { get; set; }
    /// <summary>GÜNLÜK's "Önemliler": only the lines that matter.</summary>
    public Func<IReadOnlyList<Line>>? ImportantLog { get; set; }

    /// <summary>GÜNLÜK shows only the important lines.</summary>
    private int _logView;
    /// <summary>GÜNLÜK's views: all, the important, the sales, the warnings and deaths.</summary>
    private const int LogAll = 0, LogImportant = 1, LogSales = 2, LogWarnings = 3;
    private static readonly string[] LogViews = ["Tümü", "Önemli", "Satış", "Uyarı"];
    /// <summary>EŞYALAR's views: all, still in the bag, sold, thrown.</summary>
    private static readonly string[] ItemViews = ["Hepsi", "Elde", "Satılan", "Atılan", "Çanta"];
    private const int BagViewId = 4;
    private int _itemView;

    private IReadOnlyList<Line> LogLines()
    {
        if (_logView == LogAll || ImportantLog is not { } important)
            return _log();
        return _logView switch
        {
            LogSales => [.. important().Where(l => l.Tag == "SATIŞ")],
            LogWarnings => [.. important().Where(l => l.Tag is "UYARI" or "ÖLÜM")],
            _ => important(),
        };
    }

    /// <summary>A row of view buttons (one chosen); a click on one does <paramref name="choose"/>. Its height is returned.</summary>
    private float DrawViews(Graphics g, RectangleF area, IReadOnlyList<(string Name, int Id)> views, int chosen, Font tiny, Action<int> choose)
    {
        float s = S, h = 26 * s;
        var bar = new RectangleF(area.X, area.Y, area.Width, h);
        using (var path = Theme.RoundRect(bar, 8 * s))
        using (var fill = new SolidBrush(Theme.Inset))
            g.FillPath(fill, path);
        float w = (bar.Width - 6 * s) / views.Count;
        for (int i = 0; i < views.Count; i++)
        {
            var (name, id) = views[i];
            var r = new RectangleF(bar.X + 3 * s + i * w, bar.Y + 3 * s, w, h - 6 * s);
            if (id == chosen)
                using (var path = Theme.RoundRect(r, 6 * s))
                {
                    using var fill = new SolidBrush(Color.FromArgb(46, Theme.Gold));
                    g.FillPath(fill, path);
                    using var pen = new Pen(Color.FromArgb(150, Theme.Gold));
                    g.DrawPath(pen, path);
                }
            TextRenderer.DrawText(g, name, tiny, Rectangle.Round(r), id == chosen ? Theme.GoldLight : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            _clicks.Add((r, () => choose(id)));
        }
        return h;
    }

    /// <summary>What can be clicked on DURUM (drawn this time): a card or a warning and what it does.</summary>
    private readonly List<(RectangleF Area, Action Do)> _clicks = [];

    /// <summary>The settings page a tile opens: İksir · Beceri, Alan, Güvenlik · Mola.</summary>
    private static int TabOf(string caption) => caption switch
    {
        "İKSİR YETER" or "BONUS" => 3,
        "KONUM" => 4,
        "ÇIKIŞ MOLASI" or "HEDEF" or "YAKINDA" => 5,
        _ => -1,
    };

    private void Clickable(RectangleF area, int tab)
    {
        if (tab >= 0 && OpenSettings is { } open)
            _clicks.Add((area, () => open(tab)));
    }

    /// <summary>A line of the log as the panel shows it.</summary>
    internal readonly record struct Line(DateTime At, string Tag, Tone Tone, string Text);

    private readonly Func<MiniInfo> _read;
    private readonly Func<Summary> _summary;
    private readonly Func<IReadOnlyList<Line>> _log;
    private readonly Action _start, _stop, _big, _close, _market;
    private readonly Control _map;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 }; // drawing it all takes 10-25 ms: once a second
    private MiniInfo _info = new("", "", Theme.Muted, null, null, "—", "—", false, null);
    private Summary _now = new("", Tone.Neutral, []);
    private IReadOnlyList<Line> _lines = [];
    private int _hover = -1, _page, _scroll;
    /// <summary>How many lines the log is gone back from the newest (0: follows the newest).</summary>
    private int _logBack;
    private IReadOnlyList<Line> _logParts = [];

    internal static IEnumerable<string> SplitLogText(string text, Func<string, bool> fits)
    {
        if (fits(text) || text.Length == 0) { yield return text; yield break; }
        int[] starts = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        for (int first = 0; first < starts.Length;)
        {
            int low = first + 1, high = starts.Length;
            string Slice(int end) => text[starts[first]..(end == starts.Length ? text.Length : starts[end])];
            while (low < high)
            {
                int mid = low + (high - low + 1) / 2;
                if (fits(Slice(mid))) low = mid;
                else high = mid - 1;
            }
            yield return Slice(low);
            first = low;
        }
    }

    private readonly Dictionary<(string, int), float> _logHeights = [];

    /// <summary>
    /// The log lines in view, top to bottom: a full page ending <paramref name="back"/> lines before the newest — never
    /// further back than the page that starts with the oldest line (going up showed one line alone, the others gone).
    /// Few lines: all of them, from the top.
    /// </summary>
    internal static (int First, int Last, int Back) LogPage(IReadOnlyList<float> heights, float room, int back)
    {
        int n = heights.Count;
        if (n == 0)
            return (0, -1, 0);
        float used = 0;
        int fromTop = 0;
        while (fromTop < n && used + heights[fromTop] <= room)
            used += heights[fromTop++];
        back = Math.Clamp(back, 0, Math.Max(0, n - Math.Max(1, fromTop)));
        int last = n - 1 - back, first = last;
        used = 0;
        for (int i = last; i >= 0; i--)
        {
            if (used + heights[i] > room && i != last)
                break;
            used += heights[i];
            first = i;
        }
        return (first, last, back);
    }
    private nint _tiedTo, _hook;
    private Win32.WinEventProc? _onMove;

    private const int PageStatus = 0, PageItems = 1, PageLog = 2, PageMap = 3;
    private static readonly string[] AllPages = ["Durum", "Eşyalar", "Günlük", "Harita"];
    private static readonly string[] AllPageIcons = ["grid", "bag", "list", "map"];
    /// <summary>The pages shown (by number): GÖRÜNTÜ has only Durum and Günlük.</summary>
    private int[] PageIds => [PageStatus, PageItems, PageLog, PageMap];
    private string[] Pages => MarketTabs ? MarketPages : FishTabs ? FishPages : AllPages;
    private string[] PageIcons => MarketTabs ? MarketPageIcons : FishTabs ? FishPageIcons : AllPageIcons;
    /// <summary>Hit areas: the page tabs 0–3, the buttons 10–13.</summary>
    private const int TabBase = 0, ButtonBase = 10;
    private const int StartStop = 0, Big = 1, Arrange = 2, CloseButton = 3, Market = 4;
    /// <summary>Hit areas of the quick controls: the most mobs down / up, throw now, attack.</summary>
    private const int QuickLess = 20, QuickMore = 21, QuickClean = 22, QuickAttack = 23, QuickSpot = 24;

    /// <summary>The quick controls show: the farm (not the market watch or fishing).</summary>
    private bool QuickRow => _info.Market == null && PullBy != null && !_now.Vision;

    /// <summary>The notifications list is open (the "!" in the header clicked).</summary>
    private bool _notesOpen;
    /// <summary>How far the list is scrolled (pixels): in a small game window the last ones didn't fit and weren't shown at all.</summary>
    private float _noteScroll;
    private RectangleF _bellArea, _notesBox, _searchArea;
    /// <summary>Opens the item search over the panel (none: no button; GÖRÜNTÜ).</summary>
    public Action? FindItem { get; set; }
    private readonly List<(RectangleF Area, Action Do)> _noteClicks = [];

    /// <summary>How many notifications: the failures and the warnings.</summary>
    private int NoteCount => _now.Failures.Count + _now.Alerts.Count;

    /// <summary>
    /// The "!" button in the header (the user: the failures took much room on DURUM; "ünlem işareti gibi bişey
    /// yapalım basınca açılsın hataları göstersin bildirim gibi"): red with failures, amber with only warnings,
    /// faint with none; a badge with how many.
    /// </summary>
    private void DrawBell(Graphics g, RectangleF r, Font tiny)
    {
        float s = S;
        int n = NoteCount;
        var c = _now.Failures.Count > 0 ? Tones.Of(Tone.Red) : n > 0 ? Tones.Of(Tone.Amber) : Theme.Faint;
        using (var path = Theme.RoundRect(r, r.Height / 2))
        {
            using var fill = new SolidBrush(Color.FromArgb(_notesOpen ? 90 : n > 0 ? 50 : 20, c));
            g.FillPath(fill, path);
            using var pen = new Pen(Color.FromArgb(n > 0 ? 200 : 90, c), 1.2f * s);
            g.DrawPath(pen, path);
        }
        Icons.Draw(g, "alert", RectangleF.Inflate(r, -4.5f * s, -4.5f * s), n > 0 ? c : Theme.Muted, 1.7f);
        if (n > 0)
        {
            string count = n > 9 ? "9+" : n.ToString();
            float bw = Math.Max(14 * s, TextRenderer.MeasureText(g, count, tiny, Size.Empty, TextFormatFlags.NoPrefix).Width + 4 * s);
            var badge = new RectangleF(r.Right - bw + 5 * s, r.Y - 5 * s, bw, 14 * s);
            using (var path = Theme.RoundRect(badge, 7 * s))
            using (var fill = new SolidBrush(c))
                g.FillPath(fill, path);
            TextRenderer.DrawText(g, count, tiny, Rectangle.Round(badge), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>
    /// The notifications list over the page (under the header): the warnings first (a click opens their settings
    /// page), then the failures, newest first, each with when and how often; "Temizle" marks them seen.
    /// </summary>
    private void DrawNotes(Graphics g, float top)
    {
        _noteClicks.Clear();
        if (!_notesOpen)
        {
            _notesBox = RectangleF.Empty;
            return;
        }
        float s = S, pad = Pad;
        using var bold = PanelFont(9f, FontStyle.Bold);
        using var small = PanelFont(8f);
        using var tiny = PanelFont(7.5f, FontStyle.Bold);
        var left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var wrap = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        float w = Width - 2 * pad, inner = w - 24 * s, textX = 30 * s, textW = inner - textX + 12 * s - 12 * s;
        float most = Height - top - pad;

        // The rows and their heights (a failure's text on up to 3 lines).
        var rows = new List<(string When, string Text, Color Color, string Icon, Action? Do, float H)>();
        foreach (var (text, tone, tab) in _now.Alerts)
        {
            Action? open = tab >= 0 && OpenSettings is { } os ? () => { _notesOpen = false; os(tab); } : null;
            float h = Math.Min(3 * 15 * s, TextRenderer.MeasureText(g, text, bold, new Size((int)textW, 0), wrap).Height) + 12 * s;
            rows.Add(("", text, Tones.Of(tone), tone == Tone.Red ? "alert" : "bell", open, Math.Max(30 * s, h)));
        }
        foreach (var f in _now.Failures.OrderByDescending(f => f.Last))
        {
            string when = f.Last.ToString("HH:mm") + (f.Count > 1 ? $"  ·  {f.Count} kez" : "")
                + (f.Last.Date != DateTime.Today ? "  ·  " + f.Last.ToString("d MMM") : "");
            float h = Math.Min(3 * 14 * s, TextRenderer.MeasureText(g, f.Text, small, new Size((int)textW, 0), wrap).Height) + 26 * s;
            rows.Add((when, f.Text, Tones.Of(Tone.Red), "alert", null, h));
        }
        float headH = 34 * s, footH = rows.Count == 0 ? 40 * s : 8 * s;
        float h0 = headH + footH + rows.Sum(r => r.H);
        var box = new RectangleF(pad, top, w, Math.Min(most, h0));
        _notesBox = box;
        // A shadow, then the card.
        using (var path = Theme.RoundRect(RectangleF.Inflate(box, 3 * s, 3 * s) with { Y = box.Y + 1 * s }, 12 * s))
        using (var shade = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
            g.FillPath(shade, path);
        using (var path = Theme.RoundRect(box, 10 * s))
        {
            using var fill = new SolidBrush(Blend(Theme.Background, Theme.Surface, 0.7f));
            g.FillPath(fill, path);
            using var pen = new Pen(Theme.Border, 1.2f * s);
            g.DrawPath(pen, path);
        }
        float x = box.X + 12 * s, y = box.Y;
        var head = new RectangleF(x, y + 6 * s, inner, 22 * s);
        TextRenderer.DrawText(g, "BİLDİRİMLER", tiny, Rectangle.Round(head), Theme.GoldLight, left);
        // "Temizle" (the failures seen) and "×" (closed).
        var closeR = new RectangleF(head.Right - 20 * s, head.Y + 1 * s, 20 * s, 20 * s);
        Icons.Draw(g, "x", RectangleF.Inflate(closeR, -5 * s, -5 * s), Theme.Muted, 1.6f);
        _noteClicks.Add((closeR, () => _notesOpen = false));
        if (_now.Failures.Count > 0 && ClearFailures is { } clear)
        {
            string label = "Hataları temizle";
            float lw = TextRenderer.MeasureText(g, label, tiny, Size.Empty, TextFormatFlags.NoPrefix).Width + 16 * s;
            var clean = new RectangleF(closeR.Left - 8 * s - lw, head.Y, lw, head.Height);
            using (var path = Theme.RoundRect(clean, 6 * s))
            using (var pen = new Pen(Theme.Border, 1f * s))
                g.DrawPath(pen, path);
            TextRenderer.DrawText(g, label, tiny, Rectangle.Round(clean), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            _noteClicks.Add((clean, clear));
        }
        y += headH;
        using var line = new Pen(Color.FromArgb(70, Theme.Border));
        g.DrawLine(line, box.X, y - 2 * s, box.Right, y - 2 * s);
        if (rows.Count == 0)
        {
            TextRenderer.DrawText(g, "Hata ya da uyarı yok.", small, Rectangle.Round(new RectangleF(x, y, inner, 32 * s)), Theme.Muted, left);
            return;
        }
        var clip = g.Clip;
        var list = RectangleF.FromLTRB(box.X, y, box.Right, box.Bottom - 6 * s);
        float all = rows.Sum(r => r.H), over = Math.Max(0, all - list.Height);
        _noteScroll = Math.Clamp(_noteScroll, 0, over);
        g.SetClip(list);
        y -= _noteScroll;
        // (TextRenderer draws past the clip unless told.)
        left |= TextFormatFlags.PreserveGraphicsClipping;
        right |= TextFormatFlags.PreserveGraphicsClipping;
        wrap |= TextFormatFlags.PreserveGraphicsClipping;
        foreach (var (when, text, color, icon, act, h) in rows)
        {
            if (y >= list.Bottom)
                break;
            if (y + h <= list.Top)
            {
                y += h;
                continue;
            }
            var row = new RectangleF(x, y, inner, h);
            Icons.Draw(g, icon, new RectangleF(x + 2 * s, y + 7 * s, 15 * s, 15 * s), color, 1.7f);
            if (when.Length > 0)
            {
                TextRenderer.DrawText(g, when, tiny, Rectangle.Round(new RectangleF(x + textX - 12 * s, y + 5 * s, textW, 16 * s)), Theme.Muted, left);
                TextRenderer.DrawText(g, text, small, Rectangle.Round(new RectangleF(x + textX - 12 * s, y + 21 * s, textW, h - 26 * s)), Theme.Text, wrap);
            }
            else
            {
                TextRenderer.DrawText(g, text, bold, Rectangle.Round(new RectangleF(x + textX - 12 * s, y + 6 * s, textW, h - 12 * s)), Theme.Text, wrap);
                if (act != null)
                {
                    TextRenderer.DrawText(g, "›", bold, Rectangle.Round(row), Theme.Muted, right);
                    _noteClicks.Add((RectangleF.Intersect(row, list), act));
                }
            }
            y += h;
            if (y < box.Bottom - 10 * s)
                g.DrawLine(line, x, y, x + inner, y);
        }
        if (over > 0)
        {
            float thumb = Math.Max(24 * s, list.Height * list.Height / all);
            using var path = Theme.RoundRect(new RectangleF(box.Right - 6 * s, list.Top + (list.Height - thumb) * _noteScroll / over, 3 * s, thumb), 1.5f * s);
            using var fill = new SolidBrush(Theme.Faint);
            g.FillPath(fill, path);
        }
        g.Clip = clip;
    }

    /// <summary>The fixed part (header, tabs, gaps, buttons), with the quick row when shown.</summary>
    private float Chrome => FrameHeight + (QuickRow ? QuickHeight + 8 : 0);
    private const float QuickHeight = 30, ButtonsHeight = 44;

    /// <summary>The market watch: a button for PARDUS's market window too (the user: nothing opened it from the panel).</summary>
    private bool MarketButtons => _info.Board != null;

    /// <summary>The buttons in order (what each one does).</summary>
    private int[] ButtonIds => MarketButtons ? [StartStop, Market, Big, Arrange, CloseButton] : [StartStop, Big, Arrange, CloseButton];

    public SidePanel(Func<MiniInfo> read, Func<Summary> summary, Func<IReadOnlyList<Line>> log, Control map,
        Action start, Action stop, Action big, Action arrange, Action close, Action market)
    {
        (_read, _summary, _log, _map, _start, _stop, _big, _arrangeAction, _close, _market) = (read, summary, log, map, start, stop, big, arrange, close, market);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Background;
        ClientSize = new Size(WindowLayout.SidePanelWidth, 720);
        DoubleBuffered = true;
        Font = new Font("Segoe UI", 9f);
        Text = "PARDUS";
        AppIcon.Use(this);
        _map.Visible = false;
        Controls.Add(_map);
        _timer.Tick += (_, _) => Background.Step("Küçük mod paneli", Pull);
        FormClosed += (_, _) =>
        {
            _timer.Dispose();
            Tie(0);
        };
    }

    private readonly Action _arrangeAction;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x00000080; // no activation (the game keeps the focus), not in Alt+Tab
            return p;
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            Pull();
            _timer.Start();
        }
        else
            _timer.Stop();
    }

    /// <summary>Put beside the game again (after the game was arranged).</summary>
    public void Place()
    {
        if (Visible)
            Pull();
    }

    private float S { get; set; } = 1f;

    /// <summary>DURUM's cards: as <see cref="S"/>, smaller when they don't fit the room between the tabs and the buttons.</summary>
    private float _contentScale = 1f;
    private DateTime _contentGrowSince = DateTime.MinValue;
    private (float S, Size Client) _contentFor;

    /// <summary>
    /// DURUM's scale: smaller at once when its cards need it; bigger again only after the room was there for a while (cards
    /// come and go while farming: a run's chart, an event; the page shouldn't jump with each).
    /// </summary>
    private (int Squeeze, float Scale) ContentFit(DateTime now)
    {
        // The cards a little smaller at most; then the least needed parts left out, one after another (the events to
        // come, the run's chart, the tiles' spare height); only then smaller still.
        float room = ContentRect.Height;
        int squeeze = 0;
        float fits = S;
        for (; squeeze <= MostSqueeze; squeeze++)
        {
            float need = StatusHeightAt(squeeze);
            fits = need <= 0 ? S : Math.Min(S, room / need);
            if (fits >= S * LeastContentScale)
                break;
        }
        squeeze = Math.Min(squeeze, MostSqueeze);
        if (_contentFor != (S, ClientSize))
        {
            _contentFor = (S, ClientSize);
            _contentGrowSince = DateTime.MinValue;
            return (squeeze, fits);
        }
        bool bigger = squeeze < _squeeze || squeeze == _squeeze && fits > _contentScale + 0.001f;
        if (!bigger)
        {
            _contentGrowSince = DateTime.MinValue;
            return (squeeze, fits);
        }
        if (_contentGrowSince == DateTime.MinValue)
            _contentGrowSince = now;
        return now - _contentGrowSince >= ContentGrowAfter ? (squeeze, fits) : (_squeeze, _contentScale);
    }

    /// <summary>How much of DURUM is left out to fit (0 nothing; 1 the events to come; 2 also the run's chart; 3 also the
    /// tiles' spare height; 4 also the run's pace line, the tiles one slim row each: caption and value).</summary>
    private int _squeeze;
    private const int MostSqueeze = 4;
    /// <summary>DURUM's cards are made at most this much smaller than the rest before parts are left out.</summary>
    internal const float LeastContentScale = 0.86f;

    internal static readonly TimeSpan ContentGrowAfter = TimeSpan.FromSeconds(30);
    private RectangleF _previousPage, _nextPage;
    private int _previousOffset, _nextOffset;
    private Font PanelFont(float points, FontStyle style = FontStyle.Regular) =>
        new("Segoe UI", points * (96f / 72f) * S, style, GraphicsUnit.Pixel);

    private void Tie(nint game)
    {
        if (game == _tiedTo || IsDisposed)
            return;
        if (_hook != 0)
            Win32.UnhookWinEvent(_hook);
        _hook = 0;
        _tiedTo = game;
        if (!IsHandleCreated)
            return;
        Win32.SetWindowLongPtr(Handle, Win32.GWLP_HWNDPARENT, game);
        TopMost = game == 0;
        if (game == 0)
            return;
        Win32.GetWindowThreadProcessId(game, out uint pid);
        _onMove = (_, _, hwnd, idObject, _, _, _) =>
        {
            if (hwnd == _tiedTo && idObject == 0 && Visible)
                Pull();
        };
        _hook = Win32.SetWinEventHook(Win32.EVENT_OBJECT_LOCATIONCHANGE, Win32.EVENT_OBJECT_LOCATIONCHANGE, 0, _onMove, pid, 0, Win32.WINEVENT_OUTOFCONTEXT);
    }

    private void Pull()
    {
        // Closed already (seen: its ✕ closed PARDUS, then the same click measured the closed panel and PARDUS crashed).
        if (IsDisposed || Disposing)
            return;
        _info = _read();
        _now = _summary();
        // Gone to GÖRÜNTÜ on a page it doesn't have: DURUM.
        if (Array.IndexOf(PageIds, _page) < 0)
        {
            _page = PageStatus;
            PlaceMap();
        }
        _lines = LogLines();
        Tie(_info.GameWindow);
        var work = (_info.Game is { IsEmpty: false } seen ? Screen.FromRectangle(seen) : Screen.FromControl(this)).WorkingArea;
        float scale = WindowLayout.SideScale(work.Size, _info.GameWindow == 0 ? DeviceDpi : WindowLayout.GameDpi(_info.GameWindow));
        int width = Math.Min(work.Width, (int)Math.Ceiling(WindowLayout.SidePanelWidth * scale));
        float statusHeight = _page == PageStatus ? StatusHeight() : 0;
        int preferredHeight = (int)Math.Ceiling(Math.Max(920, Chrome + statusHeight) * scale);
        if (_info.Game is { IsEmpty: false } game)
        {
            int height = Math.Min(work.Height, Math.Max(preferredHeight, game.Height));
            int top = Math.Clamp(game.Top, work.Top, work.Bottom - height);
            // On the game's right; no room there: on its left; neither: over its right edge.
            int x = game.Right + width <= work.Right ? game.Right : game.Left - width >= work.Left ? game.Left - width : work.Right - width;
            // The game at the screen's left: the panel fills the rest of the screen, top to bottom, no gaps.
            var bounds = WindowLayout.SideFill(work, game, width) ?? new Rectangle(x, top, width, height);
            if (Bounds != bounds)
                Bounds = bounds;
        }
        else if (_info.GameWindow == 0)
        {
            var bounds = new Rectangle(work.Right - width, work.Top, width, Math.Min(work.Height, preferredHeight));
            if (Bounds != bounds)
                Bounds = bounds;
        }
        // The header, tabs and buttons: the same size on every page (on a low screen DURUM made them all smaller than the
        // other pages, and smaller again whenever its cards grew: "paneller değişiyor", the user's laptop 2026-12-18).
        float fitted = FitScale(scale, ClientSize, Chrome - FrameHeight);
        if (fitted != S) _logHeights.Clear();
        S = fitted;
        (_squeeze, _contentScale) = ContentFit(DateTime.UtcNow);
        PlaceMap();
        if (_page == PageMap)
            _map.Invalidate();
        Invalidate();
    }

    // ── Layout (pixels) ──

    private float Pad => 12 * S;
    private float HeaderBottom => 196 * S;
    private RectangleF TabsRect => new(Pad, HeaderBottom, Width - 2 * Pad, 30 * S);
    private RectangleF ButtonRect(int i)
    {
        // One row: the main action wide, the others small squares with their name under the icon.
        float gap = 6 * S, h = ButtonsHeight * S, small = 54 * S;
        int others = ButtonIds.Length - 1;
        float first = Width - 2 * Pad - others * (small + gap);
        return i == 0 ? new RectangleF(Pad, Height - Pad - h, first, h)
            : new RectangleF(Pad + first + gap + (i - 1) * (small + gap), Height - Pad - h, small, h);
    }
    private RectangleF ContentRect
    {
        get
        {
            float top = TabsRect.Bottom + 10 * S, bottom = (QuickRow ? QuickRect.Top : ButtonRect(0).Top) - 10 * S;
            return new RectangleF(Pad, top, Width - 2 * Pad, Math.Max(0, bottom - top));
        }
    }
    /// <summary>The quick controls' row, over the buttons.</summary>
    private RectangleF QuickRect => new(Pad, ButtonRect(0).Top - 8 * S - QuickHeight * S, Width - 2 * Pad, QuickHeight * S);

    /// <summary>The quick row's parts: the mob count with − and +, throw now, attack.</summary>
    private RectangleF QuickPart(int id)
    {
        var r = QuickRect;
        // The mob count a little wider (its − and + at the ends), the other three alike.
        float gap = 5 * S, first = (r.Width - 3 * gap) * 0.31f, w = (r.Width - 3 * gap - first) / 3, side = 24 * S;
        float Left(int i) => r.X + first + gap + i * (w + gap);
        return id switch
        {
            QuickLess => new RectangleF(r.X, r.Y, side, r.Height),
            QuickMore => new RectangleF(r.X + first - side, r.Y, side, r.Height),
            QuickClean => new RectangleF(Left(0), r.Y, w, r.Height),
            QuickSpot => new RectangleF(Left(1), r.Y, w, r.Height),
            _ => new RectangleF(Left(2), r.Y, w, r.Height),
        };
    }

    private RectangleF TabRect(int i)
    {
        var t = TabsRect;
        float w = (t.Width - 6 * S) / Pages.Length;
        return new RectangleF(t.X + 3 * S + i * w, t.Y + 3 * S, w, t.Height - 6 * S);
    }

    // Header (196), tabs (30), gaps (10 + 10), the buttons (44) and the edge under them (12).
    internal const float FrameHeight = 302;
    internal static float FitScale(float preferred, Size client, float statusHeight) =>
        Math.Min(preferred, Math.Min(Math.Max(1, client.Width) / (float)WindowLayout.SidePanelWidth,
            Math.Max(1, client.Height) / (FrameHeight + statusHeight)));

    /// <summary>The live events shown in full: those the character's level allows (the others: one slim row).</summary>
    private static List<LiveEvent> FullEvents(EventCard events) => [.. events.Live.Where(e => e.LevelOk).Take(2)];

    private static float EventHeight(EventCard events)
    {
        int live = FullEvents(events).Count;
        return live == 0 ? 34 : 32 + live * 54 + events.Next.Count * 17 + (events.Next.Count > 0 ? 8 : 0);
    }

    private float StatusHeight() => StatusHeightAt(_squeeze);

    /// <summary>The run card's height: with the last hour's chart; without; without the pace under the numbers too.</summary>
    private float RunHeight(int squeeze) => squeeze < 2 && SparkData ? 122 : squeeze >= 4 || _now.Rates.Count == 0 && _now.Pace.Length == 0 ? 74 : 90;

    /// <summary>The tiles stand two a row; exactly three share one row.</summary>
    private static int TileColumns(int count) => count == 3 ? 3 : 2;
    private static int TileRows(int count) => (count + TileColumns(count) - 1) / TileColumns(count);

    /// <summary>The events shown: those to come left out when DURUM is squeezed.</summary>
    private static EventCard EventsShown(EventCard events, int squeeze) => squeeze >= 1 && events.Next.Count > 0 ? events with { Next = [] } : events;

    private float StatusHeightAt(int squeeze)
    {
        if (_info.Board is { } board)
        {
            // The cards take what room there is (DrawMarket): asked for here only a few rows each, so a low screen
            // doesn't shrink their text.
            return 28 + 8 + 2 * (26 + 6 + 8) + 4 * 19;
        }
        var (tiles, slim) = StatusTiles();
        int tileRows = TileRows(tiles.Count);
        return (_now.Run is { Count: > 0 } ? RunHeight(squeeze) + 8 : 0)
            + (_info.Market == null && _info.Events is { } events ? EventHeight(EventsShown(events, squeeze)) + 8 : 0)
            + (_now.BagView is { } bagView ? BagHeightOf(bagView, squeeze) + 8 : 0)
            + tileRows * (squeeze >= 4 ? 34 : squeeze >= 3 ? 48 : 56) + Math.Max(0, tileRows - 1) * 8
            + slim.Count * 38;
    }

    private void PlaceMap()
    {
        bool show = _page == PageMap && !MarketTabs && !FishTabs;
        if (show)
        {
            var c = Rectangle.Round(ContentRect);
            if (_map.Bounds != c)
                _map.Bounds = c;
        }
        if (_map.Visible != show)
            _map.Visible = show;
    }

    // ── Mouse ──

    private int HitTest(Point p)
    {
        for (int i = 0; i < Pages.Length; i++)
            if (TabRect(i).Contains(p))
                return TabBase + i;
        for (int i = 0; i < ButtonIds.Length; i++)
            if (ButtonRect(i).Contains(p))
                return ButtonBase + i;
        if (QuickRow)
            foreach (int id in new[] { QuickLess, QuickMore, QuickClean, QuickSpot, QuickAttack })
                if (QuickPart(id).Contains(p))
                    return id;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // Over an item of the bag: its name and price shown.
        var over = (_page == PageStatus || _page == PageItems) && !_notesOpen ? _bagCells.FirstOrDefault(c => c.Area.Contains(e.Location)) : default;
        (int, Point)? tip = over.Area.IsEmpty ? null : (over.Slot, e.Location);
        if (tip?.Item1 != _bagTip?.Slot)
        {
            _bagTip = tip;
            Invalidate();
        }
        else if (tip != null)
            _bagTip = tip;
        int hover = HitTest(e.Location);
        bool clickable = _bellArea.Contains(e.Location) || _searchArea.Contains(e.Location) || _notesOpen && _noteClicks.Any(c => c.Area.Contains(e.Location))
                         || !_notesOpen && _clicks.Any(c => c.Area.Contains(e.Location));
        Cursor = hover >= 0 || clickable || _page == PageItems && _teachButton.Contains(e.Location) || OverPriceTab(e.Location) || _previousPage.Contains(e.Location) || _nextPage.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _bagTip = null;
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_notesOpen)
        {
            _noteScroll = Math.Max(0, _noteScroll - Math.Sign(e.Delta) * 60 * S); // kept to the end when drawn
            Invalidate();
        }
        else if (_page == PageItems || _page == PageMap && (MarketTabs || FishTabs))
        {
            _scroll = Math.Max(0, _scroll - Math.Sign(e.Delta) * (MarketTabs && _page == PageItems ? 1 : 3));
            Invalidate();
        }
        else if (_page == PageLog)
        {
            // Up: older lines, down: back to the newest (as in the game's chat).
            _logBack = Math.Max(0, _logBack + Math.Sign(e.Delta) * 3); // kept to a full page when drawn
            Invalidate();
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        if (_searchArea.Contains(e.Location) && !_notesOpen)
        {
            FindItem?.Invoke();
            return;
        }
        if (_bellArea.Contains(e.Location) || _notesOpen)
        {
            if (_bellArea.Contains(e.Location))
            {
                _notesOpen = !_notesOpen;
                _noteScroll = 0;
            }
            else if (_notesBox.Contains(e.Location))
                _noteClicks.LastOrDefault(c => c.Area.Contains(e.Location)).Do?.Invoke();
            else
                _notesOpen = false; // a click beside the list: closed
            if (!IsDisposed && !Disposing)
                Pull();
            return;
        }
        if (_page == PageItems && _teachButton.Contains(e.Location))
        {
            TeachItem?.Invoke();
            return;
        }
        if (PriceTabClick(e.Location))
            return;
        if (_previousPage.Contains(e.Location) || _nextPage.Contains(e.Location))
        {
            int offset = _previousPage.Contains(e.Location) ? _previousOffset : _nextOffset;
            if (_page == PageItems) _scroll = offset;
            if (_page == PageLog) _logBack = offset;
            Invalidate();
            return;
        }
        if (_clicks.LastOrDefault(c => c.Area.Contains(e.Location)) is { Do: { } act })
        {
            act();
            if (!IsDisposed && !Disposing)
                Pull();
            return;
        }
        int hit = HitTest(e.Location);
        if (hit >= TabBase && hit < TabBase + Pages.Length)
        {
            _page = PageIds[hit - TabBase];
            _scroll = _logBack = 0;
            _previousPage = _nextPage = RectangleF.Empty;
            PlaceMap();
        }
        else if (hit == QuickLess) PullBy?.Invoke(-1);
        else if (hit == QuickMore) PullBy?.Invoke(1);
        else if (hit == QuickClean) CleanNow?.Invoke();
        else if (hit == QuickAttack) ToggleAttack?.Invoke();
        else if (hit == QuickSpot) SaveSpot?.Invoke();
        else if (hit >= ButtonBase && hit - ButtonBase < ButtonIds.Length)
            switch (ButtonIds[hit - ButtonBase])
            {
                case Market: _market(); break;
                case StartStop: if (_info.Running) _stop(); else _start(); break;
                case Big: _big(); break;
                case Arrange: _arrangeAction(); break;
                case CloseButton: _close(); break;
            }
        if (!IsDisposed && !Disposing)
            Pull();
    }

    // ── Drawing ──

    protected override void OnPaint(PaintEventArgs e)
    {
        var from = Bot.WorkShare.Begin();
        _bagCells.Clear();
        PaintAll(e);
        if (_notesOpen)
            DrawNotes(e.Graphics, Pad + 44 * S + 4 * S);
        else
        {
            _notesBox = RectangleF.Empty;
            DrawBagTip(e.Graphics);
        }
        Bot.WorkShare.Add("yan panel", from);
    }

    /// <summary>The item the pointer is over: its name, how many, the seller's price (over everything else).</summary>
    private void DrawBagTip(Graphics g)
    {
        if (_bagTip is not { } tip || _now.BagView is not { Items: { } items } || tip.Slot >= items.Length)
            return;
        float s = S;
        var (name, count, price, sure, _) = items[tip.Slot];
        var lines = new List<(string Text, Color Color)>
        {
            (name ?? "Bilinmiyor (bot bu eşyanın resmini henüz öğrenmedi)", name != null ? Theme.Text : Theme.Muted),
        };
        if (count > 1)
            lines.Add(($"{count:N0} adet", Theme.Muted));
        if (price is long one)
        {
            if (!_now.Vision)
            {
                lines.Add(($"Satıcı {one:N0} yang verir" + (count > 1 ? $" (tanesi) · hepsi {one * count:N0}" : ""), Theme.GoldLight));
                goto kind;
            }
            string each = $"Satış fiyatı: {one:N0} yang" + (count > 1 ? $" (tanesi) · hepsi {one * count:N0} yang" : "");
            lines.Add((each, Theme.GoldLight));
            long paid = SekoBot.Bot.VisionPriceBook.AfterTax(one * count);
            lines.Add(($"Eline geçen: {paid:N0} yang (satıcı %{SekoBot.Bot.VisionPriceBook.TaxPercent} vergi keser)", Theme.Text));
            lines.Add((sure ? "fiyat satıcıda görüldü (kesin)" : "fiyat eşya listesinden (tahmini; satılınca kesinleşir)", Theme.Faint));
        }
        else if (name != null)
            lines.Add(("Satıcı fiyatı bilinmiyor", Theme.Faint));
        kind:
        if (!_now.Vision && _now.BagView is { } bagNow && tip.Slot < bagNow.Slots.Length)
            lines.Add(bagNow.Slots[tip.Slot] switch
            {
                SekoBot.Bot.BotEngine.SlotKind.Sell => ("satıcıya satılacak", Theme.Yellow),
                SekoBot.Bot.BotEngine.SlotKind.Throw => ("atılacak", Theme.Red),
                _ => ("çantada kalacak", Theme.Muted),
            });
        using var bold = PanelFont(9f, FontStyle.Bold);
        using var small = PanelFont(8f);
        var one2 = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        float w = 0, h = 10 * s;
        for (int k = 0; k < lines.Count; k++)
        {
            var size = TextRenderer.MeasureText(g, lines[k].Text, k == 0 ? bold : small, Size.Empty, one2);
            w = Math.Max(w, size.Width);
            h += size.Height + 2 * s;
        }
        w += 20 * s;
        float x = Math.Min(tip.At.X + 14 * s, Width - w - 4 * s), y = tip.At.Y + 18 * s;
        if (y + h > Height - 4 * s)
            y = tip.At.Y - h - 8 * s;
        var box = new RectangleF(Math.Max(4 * s, x), y, w, h);
        using (var path = Theme.RoundRect(box, 6 * s))
        {
            using (var back = new SolidBrush(Color.FromArgb(245, Theme.Background)))
                g.FillPath(back, path);
            using (var edge = new Pen(Theme.Border, 1f * s))
                g.DrawPath(edge, path);
        }
        float ty = box.Y + 5 * s;
        for (int k = 0; k < lines.Count; k++)
        {
            var font = k == 0 ? bold : small;
            int lh = TextRenderer.MeasureText(g, lines[k].Text, font, Size.Empty, one2).Height;
            TextRenderer.DrawText(g, lines[k].Text, font, new Point((int)(box.X + 10 * s), (int)ty), lines[k].Color, one2);
            ty += lh + 2 * s;
        }
    }

    private void PaintAll(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Background);
        _clicks.Clear();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = S, pad = Pad;
        using var title = PanelFont(11.5f, FontStyle.Bold);
        using var bold = PanelFont(9f, FontStyle.Bold);
        using var big = PanelFont(11f, FontStyle.Bold);
        using var small = PanelFont(8f);
        using var tiny = PanelFont(7.5f, FontStyle.Bold);
        var left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        // The edge against the game, a soft gold glow at the top.
        using (var edge = new SolidBrush(Theme.Border))
            g.FillRectangle(edge, 0, 0, Math.Max(1, s), Height);
        using (var glow = new LinearGradientBrush(new RectangleF(0, 0, Width, 90 * s), Color.FromArgb(34, Theme.Gold), Color.FromArgb(0, Theme.Gold), 90f))
            g.FillRectangle(glow, 0, 0, Width, 90 * s);

        // ── Who ──
        float y = pad;
        float av = 44 * s;
        var avatar = new RectangleF(pad, y, av, av);
        using (var path = Theme.RoundRect(avatar, 11 * s))
        using (var fill = new LinearGradientBrush(avatar, Theme.GoldLight, Theme.Gold, 45f))
            g.FillPath(fill, path);
        if (_info.Level > 0)
        {
            // The level on the picture's lower edge.
            string lv = _info.Level.ToString();
            float lw = Math.Max(22 * s, TextRenderer.MeasureText(lv, tiny).Width + 6 * s);
            var pill = new RectangleF(avatar.X + (av - lw) / 2, avatar.Bottom - 9 * s, lw, 14 * s);
            using var path = Theme.RoundRect(pill, 7 * s);
            using (var fill = new SolidBrush(Theme.Background))
                g.FillPath(fill, path);
            using (var pen = new Pen(Theme.Gold, Math.Max(1, s)))
                g.DrawPath(pen, path);
            TextRenderer.DrawText(g, lv, tiny, Rectangle.Round(pill), Theme.GoldLight,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
        string initials = new(_info.Name.Where(char.IsLetterOrDigit).Take(2).ToArray());
        TextRenderer.DrawText(g, initials.Length > 0 ? initials.ToUpperInvariant() : "?", big, Rectangle.Round(_info.Level > 0 ? avatar with { Height = av - 7 * s } : avatar), Theme.OnGold,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        float tx = pad + av + 10 * s;
        string version = "v" + BuildInfo.Version;
        int versionWidth = TextRenderer.MeasureText(g, version, small, Size.Empty, right).Width;
        var versionBounds = new RectangleF(Width - pad - versionWidth, y, versionWidth, 24 * s);
        _bellArea = new RectangleF(versionBounds.Left - 10 * s - 24 * s, y + 1 * s, 24 * s, 22 * s);
        DrawBell(g, _bellArea, tiny);
        _searchArea = FindItem == null ? RectangleF.Empty : _bellArea with { X = _bellArea.X - 30 * s };
        if (!_searchArea.IsEmpty)
        {
            using (var path = Theme.RoundRect(_searchArea, _searchArea.Height / 2))
            {
                using var fill = new SolidBrush(Color.FromArgb(40, Theme.Gold));
                g.FillPath(fill, path);
                using var pen = new Pen(Color.FromArgb(150, Theme.Gold), 1.2f * s);
                g.DrawPath(pen, path);
            }
            Icons.Draw(g, "search", RectangleF.Inflate(_searchArea, -5.5f * s, -5f * s), Theme.GoldLight, 1.7f);
        }
        var nameBounds = new RectangleF(tx, y, Math.Max(0, (_searchArea.IsEmpty ? _bellArea : _searchArea).Left - tx - 8 * s), versionBounds.Height);
        TextRenderer.DrawText(g, _info.Name.Length > 0 ? _info.Name : _info.GameWindow != 0 ? "Karakter okunuyor…" : "Oyun bağlı değil", title, Rectangle.Round(nameBounds), Theme.Text, left);
        TextRenderer.DrawText(g, version, small, Rectangle.Round(versionBounds), Theme.Muted, right);
        string sub = string.Join("  ·  ", new[] { _info.Place, _info.Elapsed }.Where(t => t.Length > 0));
        var inputMode = _now.InputMode;
        int modeWidth = TextRenderer.MeasureText(g, inputMode.Text, tiny, Size.Empty, right).Width;
        var modeBounds = new RectangleF(Width - pad - modeWidth, y + 24 * s, modeWidth, 18 * s);
        var detailBounds = new RectangleF(tx, modeBounds.Top, Math.Max(0, modeBounds.Left - tx - 4 * s), modeBounds.Height);
        TextRenderer.DrawText(g, sub, small, Rectangle.Round(detailBounds), Theme.Muted, left);
        TextRenderer.DrawText(g, inputMode.Text, tiny, Rectangle.Round(modeBounds), inputMode.Color, right);
        y += av + 12 * s;

        // ── What it does now ──
        float nowH = 28 * s;
        var strip = new RectangleF(pad, y, Width - 2 * pad, nowH);
        var tone = _now.NowTone == Tone.Neutral ? Theme.Muted : Tones.Of(_now.NowTone);
        using (var path = Theme.RoundRect(strip, 8 * s))
        {
            // Tinted by what it does (green: working, amber: waiting, red: trouble), the colour fading to the right.
            using var fill = new SolidBrush(Theme.Inset);
            g.FillPath(fill, path);
            using (var tint = new LinearGradientBrush(new RectangleF(strip.X - 1, strip.Y, strip.Width + 2, strip.Height), Color.FromArgb(46, tone), Color.FromArgb(0, tone), 0f))
                g.FillPath(tint, path);
            using var pen = new Pen(Color.FromArgb(90, tone));
            g.DrawPath(pen, path);
        }
        float d = 8 * s;
        using (var halo = new SolidBrush(Color.FromArgb(60, tone)))
            g.FillEllipse(halo, strip.X + 8 * s, strip.Y + (nowH - d * 2) / 2, d * 2, d * 2);
        using (var dot = new SolidBrush(tone))
            g.FillEllipse(dot, strip.X + 12 * s, strip.Y + (nowH - d) / 2, d, d);
        // The why in brackets left out (it is in the log): the line fits.
        string nowText = _now.Now.Length > 0 ? _now.Now : _info.Status;
        if (nowText.IndexOf(" (", StringComparison.Ordinal) is int cut and > 12)
            nowText = nowText[..cut].TrimEnd('.', ';', ',');
        nowText = Plain(nowText);
        TextRenderer.DrawText(g, nowText, bold, Rectangle.Round(new RectangleF(strip.X + 30 * s, strip.Y, strip.Width - 36 * s, nowH)), Theme.Text, left);
        y += nowH + 7 * s;

        // ── HP / MP side by side, the EXP (or the market's round, the fishing's luck) under them: the words in the bars ──
        float half = (Width - 2 * pad - 6 * s) / 2, barH = 19 * s;
        static string Of(double? share) => share is double v ? $"%{v * 100:0}" : "—";
        DrawBar(g, new RectangleF(pad, y, half, barH), _info.Hp, Color.FromArgb(214, 52, 70), Color.FromArgb(255, 96, 110), "HP " + Of(_info.Hp),
            _info.HpPotions is int hpLeft && _info.Market == null ? $"{hpLeft:N0} iksir" : "", tiny);
        DrawBar(g, new RectangleF(pad + half + 6 * s, y, half, barH), _info.Mp, Color.FromArgb(38, 100, 214), Color.FromArgb(84, 156, 255), "MP " + Of(_info.Mp),
            _info.MpPotions is int mpLeft && _info.Market == null ? $"{mpLeft:N0} iksir" : "", tiny);
        y += barH + 5 * s;
        bool work = _info.Market != null;
        var line3 = new RectangleF(pad, y, Width - 2 * pad, barH);
        if (_info.Board is { Running: true } round)
            DrawRound(g, round, line3, tiny);
        else if (_info.Fish is { Casts: > 0 } fish)
            DrawBar(g, line3, fish.Caught / (double)fish.Casts, Color.FromArgb(28, 130, 92), Color.FromArgb(66, 190, 136),
                $"BAŞARI %{100.0 * fish.Caught / fish.Casts:0}", $"{fish.Caught:N0} yakalandı / {fish.Casts:N0} atış", tiny);
        else if (work)
            DrawBar(g, line3, null, Theme.Muted, Theme.Muted, Plain(_info.Market!), "", tiny);
        else if (_now.Vision && _info.ExpPercent == null)
            DrawBar(g, line3, null, Theme.Muted, Theme.Muted, "GÖRÜNTÜ MODU", "sadece ekrana bakarak oynuyor", tiny);
        else
        {
            // How far into the level, how long to the next one.
            string when = _info.ToLevel.Length > 0 ? $"Sv {_info.Level + 1}: {_info.ToLevel}" : "";
            if (_info.ExpLeft.Length > 0)
                when += (when.Length > 0 ? "  ·  " : "") + $"{_info.ExpLeft} kaldı";
            DrawBar(g, line3, _info.ExpPercent / 100, Accent.Tint(178, 118, 22), Accent.Tint(232, 178, 74),
                _info.ExpPercent is double ep ? $"EXP %{ep:0.00}" : "EXP —", when, tiny);
        }
        y += barH + 8 * s;

        // ── The hour's numbers: three chips ──
        (string Caption, string Value)[] chips = work
            ? [.. (_info.WorkChips ?? []).Take(3)]
            : _now.Chips is { Count: > 0 } farmChips ? [.. farmChips.Take(3)]
            :
            [
                ("SAATTE EXP", _info.ExpRate.Length > 0 ? _info.ExpRate : "—"),
                ("MOB", _info.Mobs.Length > 0 ? _info.Mobs : "—"),
                ("İKSİR HP · MP", _info.HpPotions is int hp && _info.MpPotions is int mp ? $"{hp:N0} · {mp:N0}" : "—"),
            ];
        float cw = (Width - 2 * pad - 12 * s) / 3, ch = 38 * s;
        for (int i = 0; i < chips.Length; i++)
        {
            var r = new RectangleF(pad + i * (cw + 6 * s), y, cw, ch);
            using (var path = Theme.RoundRect(r, 8 * s))
                Fx.Surface(g, path, r, Theme.Surface);
            TextRenderer.DrawText(g, chips[i].Caption, tiny, Rectangle.Round(new RectangleF(r.X + 8 * s, r.Y + 3 * s, r.Width - 12 * s, 14 * s)), Theme.Faint, left);
            TextRenderer.DrawText(g, chips[i].Value, bold, Rectangle.Round(new RectangleF(r.X + 8 * s, r.Y + 17 * s, r.Width - 12 * s, 18 * s)), Theme.Text, left);
        }

        // ── The page tabs ──
        var tabs = TabsRect;
        using (var path = Theme.RoundRect(tabs, 9 * s))
        using (var fill = new SolidBrush(Theme.Inset))
            g.FillPath(fill, path);
        for (int i = 0; i < Pages.Length; i++)
        {
            var r = TabRect(i);
            bool on = _page == PageIds[i], over = _hover == TabBase + i;
            if (on)
            {
                // The open page: raised, its edge gold, a gold line glowing under it.
                using var path = Theme.RoundRect(r, 7 * s);
                Fx.Surface(g, path, r, Theme.Secondary, Theme.Gold, 0.05f);
                float lw = r.Width * 0.4f, lh = Math.Max(2f, 2 * s);
                var line = new RectangleF(r.X + (r.Width - lw) / 2, r.Bottom - lh - 2 * s, lw, lh);
                using var glow = new LinearGradientBrush(new RectangleF(line.X - 1, line.Y, line.Width + 2, line.Height), Theme.Gold, Theme.Gold, 0f)
                {
                    InterpolationColors = new ColorBlend { Colors = [Color.FromArgb(0, Theme.Gold), Theme.GoldLight, Color.FromArgb(0, Theme.Gold)], Positions = [0f, 0.5f, 1f] },
                };
                using var linePath = Theme.RoundRect(line, lh / 2);
                g.FillPath(glow, linePath);
            }
            else if (over)
            {
                using var path = Theme.RoundRect(r, 7 * s);
                using var fill = new SolidBrush(Color.FromArgb(140, Theme.Secondary));
                g.FillPath(fill, path);
            }
            var color = on ? Theme.GoldLight : over ? Theme.Text : Theme.Muted;
            float isz = 13 * s;
            var size = TextRenderer.MeasureText(Pages[i], tiny);
            float total = isz + 5 * s + size.Width, x0 = r.X + (r.Width - total) / 2;
            Icons.Draw(g, PageIcons[i], new RectangleF(x0, r.Y + (r.Height - isz) / 2, isz, isz), color, 1.7f);
            TextRenderer.DrawText(g, Pages[i], tiny, new Point((int)(x0 + isz + 5 * s), (int)(r.Y + (r.Height - size.Height) / 2)), color, TextFormatFlags.NoPrefix);
        }

        // ── The page ──
        var content = ContentRect;
        _previousPage = _nextPage = _teachButton = RectangleF.Empty;
        var pageState = g.Save();
        switch (_page)
        {
            case PageStatus:
            {
                // DURUM's cards at their own scale (the header, tabs and buttons stay as they are).
                float chrome = S;
                S = Math.Min(chrome, _contentScale);
                try
                {
                    using var cBold = PanelFont(9f, FontStyle.Bold);
                    using var cSmall = PanelFont(8f);
                    using var cTiny = PanelFont(7.5f, FontStyle.Bold);
                    if (_info.Board is { } board)
                        DrawMarket(g, content, board, cBold, cSmall, cTiny);
                    else
                        DrawStatus(g, content, cBold, cSmall, cTiny);
                }
                finally { S = chrome; }
                break;
            }
            case PageItems when _info.Board is { } deals:
                DrawDeals(g, content, deals, bold, small, tiny);
                break;
            case PageMap when _info.Board is { } prices:
                DrawPrices(g, content, prices, bold, small, tiny);
                break;
            case PageMap when _info.Fish is { } pulls:
                DrawPulls(g, content, pulls, bold, small, tiny);
                break;
            case PageItems when _now.Vision && TeachItem != null && _info.Market == null:
                DrawItems(g, new RectangleF(content.X, content.Y, content.Width, content.Height - 42 * S), bold, small, tiny);
                DrawTeachButton(g, new RectangleF(content.X, content.Bottom - 34 * S, content.Width, 34 * S), bold);
                break;
            case PageItems: DrawItems(g, content, bold, small, tiny); break;
            case PageLog: DrawLog(g, content, tiny); break;
        }

        g.Restore(pageState);

        if (QuickRow)
            DrawQuick(g, bold, tiny);

        // ── The buttons ──
        var buttons = ButtonIds.Select<int, (string Text, string Icon, bool Gold, bool Danger)>(id => id switch
        {
            // (Text, Icon, Gold, Danger): the names are on the Select's type above.
            StartStop => (_info.Running ? "Durdur" : _info.Market is { } m ? (m.StartsWith("🎣", StringComparison.Ordinal) ? "Balık tut" : "Takip et") : "Başlat",
                _info.Running ? "stop" : "play", !_info.Running, _info.Running),
            Market => ("Pazar", "cart", false, false),
            Big => ("Büyüt", "expand", false, false),
            Arrange => ("Yerleştir", "layers", false, false),
            _ => ("Kapat", "x", false, false),
        }).ToArray();
        for (int i = 0; i < buttons.Length; i++)
        {
            var r = ButtonRect(i);
            var (text, icon, gold, danger) = buttons[i];
            bool over = _hover == ButtonBase + i;
            Color back = gold ? (over ? Theme.PrimaryHover : Theme.Gold) : danger ? (over ? Theme.DangerHover : Theme.Danger) : over ? Theme.SecondaryHover : Theme.Secondary;
            Color fore = gold ? Theme.OnGold : danger ? Color.FromArgb(255, 200, 206) : ButtonIds[i] == CloseButton && over ? Theme.Red : ButtonIds[i] == Market ? Theme.GoldLight : Theme.Text;
            using (var path = Theme.RoundRect(r, 9 * s))
            {
                if (gold)
                {
                    // The main action: deep gold, a shine on top, a light rim (as the main window's).
                    using (var fill = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2),
                               over ? Accent.Tint(252, 222, 140) : Accent.Tint(245, 205, 110), over ? Accent.Tint(226, 166, 58) : Accent.Tint(212, 152, 46), 90f))
                        g.FillPath(fill, path);
                    Fx.Shine(g, path, r, over ? 110 : 70);
                    using var pen = new Pen(Color.FromArgb(over ? 230 : 150, 255, 236, 180));
                    g.DrawPath(pen, path);
                }
                else if (danger)
                {
                    using (var fill = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Tones.Soft(Theme.Red, over ? 64 : 42), Tones.Soft(Theme.Red, over ? 42 : 24), 90f))
                        g.FillPath(fill, path);
                    using var pen = new Pen(Tones.Soft(Theme.Red, over ? 160 : 100));
                    g.DrawPath(pen, path);
                }
                else
                    Fx.Surface(g, path, r, back, over ? Theme.Gold : null, 0.05f);
            }
            float isz = 14 * s;
            if (i > 0)
            {
                Icons.Draw(g, icon, new RectangleF(r.X + (r.Width - 15 * s) / 2, r.Y + 7 * s, 15 * s, 15 * s), fore, 1.7f);
                TextRenderer.DrawText(g, text, tiny, Rectangle.Round(new RectangleF(r.X, r.Y + 25 * s, r.Width, 15 * s)), over ? fore : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                continue;
            }
            var textSize = TextRenderer.MeasureText(text, bold);
            float total = isz + 6 * s + textSize.Width, x0 = r.X + (r.Width - total) / 2;
            Icons.Draw(g, icon, new RectangleF(x0, r.Y + (r.Height - isz) / 2, isz, isz), fore);
            TextRenderer.DrawText(g, text, bold, new Point((int)(x0 + isz + 6 * s), (int)(r.Y + (r.Height - textSize.Height) / 2)), fore, TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>The market's round in the header: which round, the share done and the time left at this pace (between
    /// rounds: when the next one starts).</summary>
    private void DrawRound(Graphics g, MarketBoard b, RectangleF r, Font tiny)
    {
        bool between = b.NextRoundIn != null;
        string name = b.Watching ? $"TUR {b.Round}" : "TARAMA";
        string said = between ? $"{name} bitti" : b.Progress is double p ? $"{name}  %{p * 100:0}" : name;
        string when = b.NextRoundIn is TimeSpan next ? $"yeni tur {MarketBoard.Span(next)}" : b.RoundEta is TimeSpan eta ? $"~{MarketBoard.Span(eta)} kaldı" : "süre ölçülüyor";
        if (b.NewWaiting > 0 && !between)
            when = $"{b.NewWaiting} yeni  ·  {when}";
        DrawBar(g, r, between ? 1 : b.Progress ?? 0, between ? Theme.Faint : Color.FromArgb(38, 100, 214), between ? Theme.Muted : Color.FromArgb(84, 156, 255), said, when, tiny);
    }

    /// <summary>A bar with its words in it: the name and share on the left, a note on the right.</summary>
    private void DrawBar(Graphics g, RectangleF r, double? share, Color from, Color to, string text, string note, Font tiny)
    {
        float s = S, radius = 6 * s;
        using var path = Theme.RoundRect(r, radius);
        using (var back = new SolidBrush(Theme.Inset))
            g.FillPath(back, path);
        if (share is double f && f > 0.005)
        {
            var clip = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            var done = r with { Width = (float)(r.Width * Math.Clamp(f, 0, 1)) };
            using (var fill = new LinearGradientBrush(new RectangleF(done.X - 1, done.Y, done.Width + 2, done.Height), from, to, 0f))
                g.FillRectangle(fill, done);
            using (var shine = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
                g.FillRectangle(shine, done.X, done.Y, done.Width, done.Height * 0.42f);
            g.Restore(clip);
        }
        using (var pen = new Pen(Color.FromArgb(90, share == null ? Theme.Border : to)))
            g.DrawPath(pen, path);
        var inside = new RectangleF(r.X + 5 * s, r.Y, r.Width - 10 * s, r.Height);
        int noteW = note.Length > 0 ? TextRenderer.MeasureText(note, tiny).Width : 0;
        // The words over a coloured bar: a dark shadow first, readable over the filled and the empty part.
        void Word(string t, RectangleF at, Color color, TextFormatFlags flags)
        {
            var down = at;
            down.Offset(0, Math.Max(1, s));
            TextRenderer.DrawText(g, t, tiny, Rectangle.Round(down), Color.FromArgb(10, 12, 18), flags);
            TextRenderer.DrawText(g, t, tiny, Rectangle.Round(at), color, flags);
        }
        Word(text, inside with { Width = Math.Max(0, inside.Width - noteW - 2 * s) }, Color.White, LeftText);
        if (noteW > 0 && noteW < inside.Width * 0.75f)
            Word(note, inside, Color.FromArgb(225, 230, 240), RightText);
    }

    /// <summary>A line without the picture it starts with (drawn in one colour they are blots).</summary>
    internal static string Plain(string text)
    {
        int i = 0;
        while (i < text.Length && !char.IsLetterOrDigit(text[i]) && text[i] is not ('"' or '(' or '%' or '+' or '~'))
            i++;
        return i < text.Length ? text[i..] : text;
    }

    /// <summary>
    /// DURUM in the market watch: ARANANLAR (each wanted item against the cheapest piece now), SON BULUNANLAR (the latest
    /// deals and wanted items, with the time), FİYAT HAREKETİ (falling and rising most over a week) and a line on how
    /// fresh the list is. Each card gets the rows the panel has room for, the wanted items first.
    /// </summary>
    private void DrawMarket(Graphics g, RectangleF area, MarketBoard b, Font bold, Font small, Font tiny)
    {
        float s = S, gap = 8 * s, head = 26 * s, rowH = 19 * s, padY = 6 * s;
        // The connection (ping, IP) at the very bottom as on the farm's and fishing's DURUM (the user 2026-12-21).
        // The MAC address under it: placed first, from the bottom up.
        foreach (string caption in (string[])[CardCaption, "BAĞLANTI"])
        {
            if (_now.Tiles.FirstOrDefault(t => t.Caption == caption) is not { } link || area.Height <= 240 * s)
                continue;
            area = area with { Height = area.Height - 38 * s };
            var linkRow = new RectangleF(area.X, area.Bottom + gap, area.Width, 30 * s);
            Clickable(linkRow, TabOf(link.Caption));
            DrawSlim(g, linkRow, link, bold, small, tiny);
        }
        var left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;

        // The rows of each card: (left text, right text, right colour, left colour).
        var wanted = b.Wanted.Select(w => (w.Name,
            w.Cheapest is double c ? (w.Hit ? $"✓ {MarketBoard.Short(c)}" : $"{MarketBoard.Short(c)} · +%{(w.Over ?? 0) * 100:0}") : "pazarda yok",
            w.Hit ? Theme.Green : w.Cheapest != null ? Tones.Of(Tone.Amber) : Theme.Faint, w.Hit ? Theme.Text : Theme.Muted)).ToList();
        if (wanted.Count == 0)
            wanted.Add(("Aranan eşya yok — Pazar penceresinden ekle", "", Theme.Faint, Theme.Faint));
        var finds = b.Finds.Select(f => MarketBoard.FindRow(f.Text)).Select(r => (r.Left, r.Right, Theme.GoldLight, Theme.Text)).ToList();
        if (finds.Count == 0)
            finds.Add(("Bu takipte henüz kelepir ya da aranan çıkmadı", "", Theme.Faint, Theme.Faint));
        if (finds.Count == 1 && b.Finds.Count == 0 && !b.DealsOn)
            finds[0] = ("Kelepir bulma kapalı — Pazar penceresinden açılır", "", Theme.Faint, Theme.Faint);
        var shops = (b.Recent ?? []).Select(x => ($"{x.Owner} · Sv {x.Level}",
            x.Items == 0 ? "boş" : $"{x.Items} ürün · {MarketBoard.Short(x.DearestPrice)}" + (x.Deals > 0 ? $" · {x.Deals}💎" : ""),
            x.Deals > 0 ? Theme.GoldLight : Theme.Muted, Theme.Text)).ToList();
        if (shops.Count == 0)
            shops.Add(("Takip başlayınca okunan dükkânlar burada", "", Theme.Faint, Theme.Faint));
        var moves = b.Down.Take(3).Select(m => (m.Name, $"▼ %{-m.Change * 100:0} · {MarketBoard.Short(m.Price)}", Theme.Green, Theme.Text))
            .Concat(b.Up.Take(3).Select(m => (m.Name, $"▲ %{m.Change * 100:0} · {MarketBoard.Short(m.Price)}", Tones.Of(Tone.Amber), Theme.Text))).ToList();
        if (moves.Count == 0)
            moves.Add(("Fiyat geçmişi birkaç gün sonra burada görünür", "", Theme.Faint, Theme.Faint));
        var cards = new List<(string Title, string Icon, string Note, List<(string, string, Color, Color)> Rows)>
        {
            ("ARANANLAR", "target", b.Wanted.Count > 0 ? $"{b.Wanted.Count(w => w.Hit)} / {b.Wanted.Count} hedefte" : "", wanted),
            ("SON BULUNANLAR", "spark", b.Deals + b.WantedHits > 0 ? $"{b.Deals} kelepir · {b.WantedHits} aranan" + (b.Finds.Count > 0 ? $" · son {b.Finds[0].At:HH:mm}" : "") : "", finds),
            ("SON OKUNAN DÜKKÂNLAR", "cart", b.Recent is { Count: > 0 } ? "ürün · en pahalısı" : "", shops),
            ("FİYAT HAREKETİ", "coin", "son ~7 gün · ayrıntı Fiyatlar'da", moves),
        };

        // The freshness line at the bottom; then the cards, each with one row at least, the rest of the room to the
        // wanted items, the finds, the moves in that order.
        float freshH = 28 * s;
        // A low screen: rather fewer cards than smaller text — the price moves go first (they have their own tab), then
        // an empty wanted list, then the shops read; each card left has room for three rows.
        int[] share = [6, 8, 8, 6];
        float Need() => freshH + gap + cards.Sum(c => head + padY + gap + Math.Min(c.Rows.Count, 3) * rowH);
        foreach (string drop in new[] { "FİYAT HAREKETİ", b.Wanted.Count == 0 ? "ARANANLAR" : "", "SON OKUNAN DÜKKÂNLAR" })
            if (Need() > area.Height && drop.Length > 0 && cards.FindIndex(c => c.Title == drop) is int at and >= 0)
            {
                cards.RemoveAt(at);
                share = [.. share.Where((_, i) => i != at)];
            }
        int findsAt = cards.FindIndex(c => c.Title == "SON BULUNANLAR"), shopsAt = cards.FindIndex(c => c.Title == "SON OKUNAN DÜKKÂNLAR");
        // Each card one row at least; then up to its share (wanted 6, finds 8, shops 8, moves 6); the rest of the room to
        // the finds and the shops.
        var rows = cards.Select(card => Math.Min(card.Rows.Count, 1)).ToArray();
        float room = area.Height - freshH - gap - cards.Sum(c => head + padY + gap) - rows.Sum() * rowH;
        foreach (bool capped in new[] { true, false })
            for (int i = 0; i < cards.Count; i++)
            {
                if (!capped && i != findsAt && i != shopsAt)
                    continue;
                int more = Math.Max(0, Math.Min((capped ? Math.Min(share[i], cards[i].Rows.Count) : cards[i].Rows.Count) - rows[i], (int)(room / rowH)));
                rows[i] += more;
                room -= more * rowH;
            }
        // What is left over: the rows a little taller, so the cards reach the bottom.
        if (room > 0 && rows.Sum() > 0)
            rowH = Math.Min(24 * s, rowH + room / rows.Sum());

        float y = area.Y;
        for (int i = 0; i < cards.Count; i++)
        {
            if (rows[i] == 0)
                continue;
            var (title, icon, note, list) = cards[i];
            var card = new RectangleF(area.X, y, area.Width, head + rows[i] * rowH + padY);
            Card(g, card);
            float x = card.X + 10 * s, w = card.Width - 20 * s;
            Icons.Draw(g, icon, new RectangleF(x, card.Y + 7 * s, 13 * s, 13 * s), Theme.GoldLight, 1.7f);
            TextRenderer.DrawText(g, title, tiny, Rectangle.Round(new RectangleF(x + 18 * s, card.Y + 4 * s, w - 18 * s, 18 * s)), Theme.GoldLight, left);
            TextRenderer.DrawText(g, note, tiny, Rectangle.Round(new RectangleF(x, card.Y + 4 * s, w, 18 * s)), Theme.Muted, right);
            using (var line = new Pen(Theme.Border))
                g.DrawLine(line, x, card.Y + head - 3 * s, x + w, card.Y + head - 3 * s);
            for (int k = 0; k < rows[i]; k++)
            {
                var (text, value, valueColor, textColor) = list[k];
                var row = new RectangleF(x, card.Y + head + k * rowH, w, rowH);
                if (value.Length > 0 && title != "SON OKUNAN DÜKKÂNLAR")
                {
                    Cells.Small(g, new RectangleF(x - 2 * s, row.Y + s, rowH - 2 * s, rowH - 2 * s), text.Split(" · ")[0]);
                    row = row with { X = x + rowH + 2 * s, Width = w - rowH - 2 * s };
                }
                var valueSize = value.Length > 0 ? TextRenderer.MeasureText(value, small) : Size.Empty;
                TextRenderer.DrawText(g, text, small, Rectangle.Round(row with { Width = row.Width - valueSize.Width - 8 * s }), textColor, left);
                if (value.Length > 0)
                    TextRenderer.DrawText(g, value, small, Rectangle.Round(row), valueColor, right);
            }
            y = card.Bottom + gap;
        }

        // How fresh the list is.
        var fresh = new RectangleF(area.X, Math.Max(y, area.Bottom - freshH), area.Width, freshH);
        if (fresh.Bottom <= area.Bottom + 1)
        {
            Card(g, fresh);
            Icons.Draw(g, "eye", new RectangleF(fresh.X + 10 * s, fresh.Y + (freshH - 13 * s) / 2, 13 * s, 13 * s), Theme.Muted, 1.6f);
            string age = b.Oldest is TimeSpan old ? $"en eski {MarketBoard.Span(old)}" : "";
            var ageSize = TextRenderer.MeasureText(age, small);
            var text = new RectangleF(fresh.X + 28 * s, fresh.Y, fresh.Width - 38 * s, freshH);
            // The shops never opened only when the line has room for them (the round above tells what is left anyway).
            string said = b.Shops > 0 || b.OnMap > 0 ? $"{Math.Max(b.OnMap, b.Shops):N0} dükkan · {b.Items:N0} ürün" : "Pazar listesi henüz yok";
            string never = b.NeverRead > 0 ? $"{said} · {b.NeverRead:N0} açılmadı" : said;
            if (TextRenderer.MeasureText(never, small).Width <= text.Width - ageSize.Width - 6 * s)
                said = never;
            TextRenderer.DrawText(g, said, small, Rectangle.Round(text with { Width = text.Width - ageSize.Width - 6 * s }), Theme.Muted, left);
            TextRenderer.DrawText(g, age, small, Rectangle.Round(text), b.Oldest > TimeSpan.FromHours(2) ? Tones.Of(Tone.Amber) : Theme.Text, right);
        }
    }

    private void Card(Graphics g, RectangleF r)
    {
        using var path = Theme.RoundRect(r, 9 * S);
        Fx.Surface(g, path, r, Theme.Surface);
    }

    /// <summary>A button outlined in gold (an action of the page: to the seller, teach an item), lit under the mouse.</summary>
    private void GoldOutline(Graphics g, RectangleF r, bool over)
    {
        using var path = Theme.RoundRect(r, 9 * S);
        Fx.Surface(g, path, r, over ? Theme.SecondaryHover : Theme.Secondary, Theme.Gold, 0.05f);
        using (var tint = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y, r.Width + 2, r.Height), Color.FromArgb(over ? 40 : 22, Theme.Gold), Color.FromArgb(0, Theme.Gold), 0f))
            g.FillPath(tint, path);
        using var pen = new Pen(Color.FromArgb(over ? 220 : 130, Theme.Gold));
        g.DrawPath(pen, path);
    }

    /// <summary>
    /// DURUM: on top this run in big numbers (how long it has played, mobs, EXP, yang, deaths and the pace), under it
    /// the tiles two a row, each with its icon, its value and — where it has one — a bar (the bag, the break).
    /// </summary>
    /// <summary>The items picked up most this run, one row each (as many as fit): name, how many, what became of them.</summary>
    private void DrawPickedCard(Graphics g, RectangleF card, IReadOnlyList<(string Name, int Picked, int Thrown, int Sold)> picked,
        Font bold, Font small, Font tiny, string title = "EN ÇOK TOPLANANLAR")
    {
        float s = S;
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        Card(g, card);
        float x = card.X + 12 * s, w = card.Width - 24 * s, y = card.Y + 8 * s;
        Icons.Draw(g, "bag", new RectangleF(x, y + 2 * s, 13 * s, 13 * s), Theme.GoldLight, 1.6f);
        TextRenderer.DrawText(g, title, tiny, Rectangle.Round(new RectangleF(x + 18 * s, y, w - 18 * s, 17 * s)), Theme.GoldLight, flags);
        TextRenderer.DrawText(g, $"{picked.Sum(p => p.Picked):N0} eşya · {picked.Count} çeşit", small, Rectangle.Round(new RectangleF(x, y, w, 17 * s)), Theme.Muted, right);
        y += 24 * s;
        float rowH = 21 * s;
        int fit = Math.Max(0, (int)((card.Bottom - 8 * s - y) / rowH));
        Color sell = Color.FromArgb(80, 170, 255), junk = Theme.Red;
        foreach (var (name, count, thrown, sold) in picked.OrderByDescending(p => p.Picked).ThenBy(p => p.Name).Take(fit))
        {
            var row = new RectangleF(x, y, w, rowH);
            // A dot: red when thrown, blue when sold, grey while still in the bag.
            var dot = thrown > 0 && thrown >= sold ? junk : sold > 0 ? sell : Theme.Muted;
            using (var b = new SolidBrush(dot))
                g.FillEllipse(b, row.X, row.Y + (rowH - 7 * s) / 2, 7 * s, 7 * s);
            string what = string.Join(" · ", new[] { sold > 0 ? $"{sold} satıldı" : "", thrown > 0 ? $"{thrown} atıldı" : "" }.Where(t => t.Length > 0));
            int whatW = what.Length > 0 ? TextRenderer.MeasureText(g, what, small, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width : 0;
            int countW = TextRenderer.MeasureText(g, $"×{count}", bold, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            TextRenderer.DrawText(g, name, small, Rectangle.Round(new RectangleF(row.X + 13 * s, row.Y, row.Width - 13 * s - countW - whatW - 14 * s, rowH)), Theme.Text, flags);
            TextRenderer.DrawText(g, $"×{count}", bold, Rectangle.Round(new RectangleF(row.Right - whatW - countW - 8 * s, row.Y, countW + 2, rowH)), Theme.Text, right);
            if (what.Length > 0)
                TextRenderer.DrawText(g, what, small, Rectangle.Round(new RectangleF(row.Right - whatW, row.Y, whatW, rowH)), Theme.Muted, right);
            y += rowH;
            if (y + rowH <= card.Bottom - 8 * s)
                using (var line = new Pen(Color.FromArgb(60, Theme.Border)))
                    g.DrawLine(line, row.X, y, row.Right, y);
        }
    }

    /// <summary>A big number shortened for a narrow column: "4.001.603" → "4 Mn", "55.109" → "55,1 bin".</summary>
    internal static string Shorten(string text)
    {
        return long.TryParse(text.Replace(".", "").Replace(",", ""), out long n) && n >= 10_000 ? Numbers.Short(n) : text;
    }

    private void DrawStatus(Graphics g, RectangleF area, Font bold, Font small, Font tiny)
    {
        float s = S, gap = 8 * s, y = area.Y;
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        var center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        using var number = PanelFont(13f, FontStyle.Bold);
        using var value = PanelFont(11f, FontStyle.Bold);

        var (tiles, slim) = StatusTiles();
        // ── This run ──
        if (_now.Run is { Count: > 0 } run)
        {
            float heroH = RunHeight(_squeeze) * s;
            var hero = new RectangleF(area.X, y, area.Width, heroH);
            using (var path = Theme.RoundRect(hero, 10 * s))
            {
                using var fill = new LinearGradientBrush(hero, Color.FromArgb(255, Blend(Theme.Surface, Theme.Gold, 0.10f)), Theme.Surface, 90f);
                g.FillPath(fill, path);
                using var pen = new Pen(Color.FromArgb(90, Theme.Gold));
                g.DrawPath(pen, path);
            }
            float hx = hero.X + 12 * s, hw = hero.Width - 24 * s;
            Icons.Draw(g, "spark", new RectangleF(hx, hero.Y + 9 * s, 13 * s, 13 * s), Theme.GoldLight, 1.7f);
            TextRenderer.DrawText(g, _now.Rates.Count > 0 && _now.Pace.Length > 0 ? "BU OTURUM  ·  " + _now.Pace : "BU OTURUM", tiny, Rectangle.Round(new RectangleF(hx + 18 * s, hero.Y + 7 * s, hw, 17 * s)), Theme.GoldLight, flags);
            TextRenderer.DrawText(g, _now.RunTime.Length > 0 ? _now.RunTime : "—", bold, Rectangle.Round(new RectangleF(hx, hero.Y + 7 * s, hw, 17 * s)), Theme.Text, right);
            float colW = hw / run.Count, vy = hero.Y + 28 * s;
            for (int i = 0; i < run.Count; i++)
            {
                var (caption, text, tone) = run[i];
                var col = new RectangleF(hx + i * colW, vy, colW, 24 * s);
                // Too wide for its column: a smaller font, else the number shortened ("4 Mn").
                var font = number;
                if (TextRenderer.MeasureText(g, text, number, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width > colW - 4 * s)
                {
                    font = value;
                    if (TextRenderer.MeasureText(g, text, value, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width > colW - 4 * s)
                        text = Shorten(text);
                }
                TextRenderer.DrawText(g, text, font, Rectangle.Round(col), tone == Tone.Neutral ? Theme.Text : Tones.Of(tone), center);
                TextRenderer.DrawText(g, caption, tiny, Rectangle.Round(col with { Y = vy + 24 * s, Height = 14 * s }), Theme.Faint, center);
                if (_squeeze < 4 && i < _now.Rates.Count)
                    TextRenderer.DrawText(g, _now.Rates[i], tiny, Rectangle.Round(col with { Y = vy + 38 * s, Height = 15 * s }), Theme.GoldLight, center);
                if (i > 0)
                    using (var sep = new Pen(Theme.Border))
                        g.DrawLine(sep, col.X, vy + 4 * s, col.X, vy + (_squeeze < 4 && _now.Rates.Count > 0 ? 50 : 36) * s);
            }
            if (Spark)
                DrawSpark(g, new RectangleF(hx, vy + 58 * s, hw, 28 * s), tiny);
            if (_now.Pace.Length > 0 && _now.Rates.Count == 0 && _squeeze < 4)
                TextRenderer.DrawText(g, _now.Pace, small, Rectangle.Round(new RectangleF(hx, vy + 38 * s, hw, 16 * s)), Theme.Muted, center);
            y += heroH + gap;
        }

        // ── The game's drop events (the farm's) ──
        if (_info.Market == null && !_now.Vision && _info.Events is { } events)
            y = DrawEvents(g, area, y, EventsShown(events, _squeeze), bold, small, tiny) + gap;

        // ── The bag, slot by slot ──
        if (_now.BagView is { } bag)
        {
            _clicks.Add((new RectangleF(area.X, y, area.Width, BagHeightOf(bag, _squeeze) * s), () => { _page = PageItems; _scroll = 0; if (!_now.Vision) _itemView = BagViewId; PlaceMap(); }));
            y = DrawBag(g, new RectangleF(area.X, y, area.Width, BagHeightOf(bag, _squeeze) * s), bag, bold, small, tiny) + gap;
        }

        // ── GÖRÜNTÜ: off to the seller now ──
        if (_now.Vision && SellNow is { } sellNow)
        {
            var button = new RectangleF(area.X, y, area.Width, 32 * s);
            _clicks.Add((button, sellNow));
            bool over = button.Contains(PointToClient(Cursor.Position));
            GoldOutline(g, button, over);
            const string text = "Satışa şimdi git";
            float isz = 14 * s;
            var size = TextRenderer.MeasureText(text, bold);
            float x0 = button.X + (button.Width - isz - 6 * s - size.Width) / 2;
            Icons.Draw(g, "cart", new RectangleF(x0, button.Y + (button.Height - isz) / 2, isz, isz), Theme.GoldLight);
            TextRenderer.DrawText(g, text, bold, Rectangle.Round(new RectangleF(x0 + isz + 6 * s, button.Y, size.Width + 4, button.Height)), Theme.GoldLight, flags);
            y += button.Height + gap;
        }

        // ── The slim rows (the connection, the break when off) at the bottom ──
        float slimTop = area.Bottom - slim.Count * 38 * s + gap;
        for (int i = 0; i < slim.Count; i++)
        {
            var slimRow = new RectangleF(area.X, slimTop + i * 38 * s, area.Width, 30 * s);
            Clickable(slimRow, TabOf(slim[i].Caption));
            DrawSlim(g, slimRow, slim[i], bold, small, tiny);
        }

        // ── GÖRÜNTÜ: the room left down to the slim rows filled with what was picked up most (no empty band) ──
        if (_now.Vision && tiles.Count == 0 && _info.Items is { Count: > 0 } picked && slimTop - gap - y >= 84 * s)
        {
            var card = new RectangleF(area.X, y, area.Width, slimTop - gap - y);
            _clicks.Add((card, () => { _page = PageItems; _scroll = 0; PlaceMap(); }));
            DrawPickedCard(g, card, picked, bold, small, tiny);
            return;
        }
        // ── The tiles ──
        if (tiles.Count == 0)
            return;
        int cols = TileColumns(tiles.Count), rows = TileRows(tiles.Count);
        float cw = (area.Width - gap * (cols - 1)) / cols;
        // A tall panel: the latest events under the tiles (the user 2026-12-18: no empty band, "ultra, kullanışlı");
        // not room enough for them: the tiles a little taller, their content kept in the middle.
        float free = slimTop - gap - y - gap * (rows - 1);
        float ch = Math.Min(84 * s, free / rows);
        bool slimTiles = _squeeze >= 4 && free / rows < 48 * s;
        bool feed = !slimTiles && free - rows * 56 * s >= 96 * s;
        if (feed)
            ch = 56 * s;
        if (slimTiles)
            ch = Math.Min(ch, 34 * s);
        for (int i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            var cell = new RectangleF(area.X + i % cols * (cw + gap), y + i / cols * (ch + gap), cw, ch);
            if (i == tiles.Count - 1 && cols == 2 && tiles.Count % 2 == 1)
                cell.Width = area.Width; // the last one alone: the whole row
            Clickable(cell, TabOf(t.Caption));
            Card(g, cell);
            var tone = t.Tone == Tone.Neutral ? Theme.Muted : Tones.Of(t.Tone);
            // A coloured mark on the left when the tile says something (amber, red).
            if (t.Tone != Tone.Neutral)
                using (var mark = new SolidBrush(tone))
                    g.FillRectangle(mark, cell.X + 1, cell.Y + 10 * s, 3 * s, cell.Height - 20 * s);
            float ix = cell.X + 11 * s, iw = cell.Width - 20 * s;
            if (slimTiles)
            {
                // A low screen: the caption and the value on one line.
                var dot = new RectangleF(ix, cell.Y + (ch - 14 * s) / 2, 14 * s, 14 * s);
                if (t.Icon.Length > 0)
                    Icons.Draw(g, t.Icon, dot, t.Tone == Tone.Neutral ? Theme.GoldLight : tone, 1.6f);
                var line = new RectangleF(ix + 19 * s, cell.Y, iw - 19 * s, ch);
                int valueW = Math.Min((int)(line.Width * 0.62f), TextRenderer.MeasureText(g, t.Value, bold, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 2);
                TextRenderer.DrawText(g, t.Caption.Replace("DAKİKA", "DK"), tiny, Rectangle.Round(line with { Width = line.Width - valueW - 4 * s }), Theme.Faint, flags);
                TextRenderer.DrawText(g, t.Value, bold, Rectangle.Round(line with { X = line.Right - valueW, Width = valueW }), t.Tone == Tone.Neutral ? Theme.Text : tone,
                    (flags & ~TextFormatFlags.Left) | TextFormatFlags.Right);
                continue;
            }
            bool withBar = t.Bar != null, narrow = cols == 3;
            // Too low for three lines: the caption and the value (the caption stood on the card's edge).
            bool noted = t.Note.Length > 0 && ch >= 50 * s, low = ch < 50 * s;
            float iy = cell.Y + (ch - (low ? 33 : 46) * s) / 2 - (withBar ? 2 * s : 0);
            // The icon in a round badge on the left (three a row: a small one beside the caption), the words beside it.
            float bd = narrow ? 14 * s : 26 * s, tx = ix + (narrow ? 0 : bd + 8 * s), tw = cell.Right - 7 * s - tx;
            var badge = new RectangleF(ix, narrow ? iy : cell.Y + (ch - bd) / 2, bd, bd);
            if (!narrow)
                using (var b = new SolidBrush(Color.FromArgb(34, t.Tone == Tone.Neutral ? Theme.Gold : tone)))
                    g.FillEllipse(b, badge);
            if (t.Icon.Length > 0)
                Icons.Draw(g, t.Icon, narrow ? RectangleF.Inflate(badge, -1 * s, -1 * s) : RectangleF.Inflate(badge, -6 * s, -6 * s), t.Tone == Tone.Neutral ? Theme.GoldLight : tone, 1.6f);
            float capX = narrow ? tx + bd + 3 * s : tx + 2 * s;
            TextRenderer.DrawText(g, t.Caption, tiny, Rectangle.Round(new RectangleF(capX, iy, cell.Right - 5 * s - capX, 14 * s)), Theme.Faint, flags);
            float by = iy + 46 * s;
            var valueFont = TextRenderer.MeasureText(g, t.Value, value, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width > tw ? bold : value;
            TextRenderer.DrawText(g, t.Value, valueFont, Rectangle.Round(new RectangleF(tx, iy + (noted || low ? 13 : 18) * s, tw, 19 * s)), t.Tone == Tone.Neutral ? Theme.Text : tone, flags);
            if (noted)
                TextRenderer.DrawText(g, t.Note, small, Rectangle.Round(new RectangleF(tx, iy + 32 * s, tw, 14 * s)), Theme.Muted, flags);
            if (withBar && t.Bar is double share)
            {
                var track = new RectangleF(tx, Math.Min(by + 1 * s, cell.Bottom - 6 * s), tw - 4 * s, 3 * s);
                using (var path = Theme.RoundRect(track, 2 * s))
                using (var back = new SolidBrush(Theme.Inset))
                    g.FillPath(back, path);
                if (share > 0.01)
                {
                    var done = track with { Width = (float)(track.Width * Math.Clamp(share, 0, 1)) };
                    using var path = Theme.RoundRect(done, 2 * s);
                    using var fill = new SolidBrush(t.Tone == Tone.Neutral ? Theme.Gold : tone);
                    g.FillPath(fill, path);
                }
            }
        }
        if (feed)
        {
            float fy = y + rows * (ch + gap);
            // Fishing: what was caught most, over the latest events.
            if (_info.Fish != null && _info.Items is { Count: > 0 } caught && slimTop - gap - fy >= 200 * s)
            {
                float most = 42 * s + Math.Min(caught.Count, 12) * 21 * s;
                var fishes = new RectangleF(area.X, fy, area.Width, Math.Min(most, (slimTop - gap - fy) * 0.55f));
                _clicks.Add((fishes, () => { _page = PageItems; _scroll = 0; PlaceMap(); }));
                DrawPickedCard(g, fishes, caught, bold, small, tiny, "EN ÇOK TUTULANLAR");
                fy = fishes.Bottom + gap;
            }
            var card = new RectangleF(area.X, fy, area.Width, slimTop - gap - fy);
            _clicks.Add((card, () => { _page = PageLog; _logBack = 0; PlaceMap(); }));
            DrawFeed(g, card, small, tiny);
        }
    }

    /// <summary>SON OLAYLAR: the newest log lines (the important ones when known), one row each, newest on top.</summary>
    private void DrawFeed(Graphics g, RectangleF card, Font small, Font tiny)
    {
        float s = S;
        Card(g, card);
        var one = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                  TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        float x = card.X + 11 * s, w = card.Width - 22 * s, y = card.Y + 8 * s;
        var badge = new RectangleF(x, y, 18 * s, 18 * s);
        using (var b = new SolidBrush(Color.FromArgb(34, Theme.Gold)))
            g.FillEllipse(b, badge);
        Icons.Draw(g, "list", RectangleF.Inflate(badge, -4 * s, -4 * s), Theme.GoldLight, 1.6f);
        TextRenderer.DrawText(g, "SON OLAYLAR", tiny, Rectangle.Round(new RectangleF(x + 24 * s, y, w - 24 * s, 18 * s)), Theme.Faint, one);
        TextRenderer.DrawText(g, "tümü ›", tiny, Rectangle.Round(new RectangleF(x, y, w, 18 * s)), Theme.Faint,
            (one & ~TextFormatFlags.Left) | TextFormatFlags.Right);
        y += 26 * s;
        var lines = ImportantLog?.Invoke() is { Count: > 0 } important ? important : _log();
        float rowH = 21 * s;
        int fit = Math.Max(0, (int)((card.Bottom - 6 * s - y) / rowH));
        if (lines.Count == 0 || fit == 0)
        {
            TextRenderer.DrawText(g, "Henüz bir olay yok.", small, Rectangle.Round(new RectangleF(x, y, w, rowH)), Theme.Faint, one);
            return;
        }
        float timeW = TextRenderer.MeasureText("00:00", tiny).Width + 6 * s;
        for (int i = lines.Count - 1, k = 0; i >= 0 && k < fit; i--, k++)
        {
            var l = lines[i];
            var color = l.Tone == Tone.Neutral ? Theme.Faint : Tones.Of(l.Tone);
            var row = new RectangleF(x, y + k * rowH, w, rowH);
            if (k > 0)
                using (var sep = new Pen(Color.FromArgb(50, Theme.Border)))
                    g.DrawLine(sep, row.X, row.Y, row.Right, row.Y);
            using (var dot = new SolidBrush(color))
                g.FillEllipse(dot, row.X, row.Y + rowH / 2 - 2.5f * s, 5 * s, 5 * s);
            TextRenderer.DrawText(g, l.At.ToString("HH:mm"), tiny, Rectangle.Round(new RectangleF(row.X + 10 * s, row.Y, timeW, rowH)), Theme.Faint, one);
            TextRenderer.DrawText(g, l.Text, small, Rectangle.Round(new RectangleF(row.X + 10 * s + timeW, row.Y, w - 10 * s - timeW, rowH)),
                l.Tone == Tone.Neutral ? Theme.Muted : Theme.Text, one);
        }
    }

    /// <summary>
    /// ETKİNLİK: the drop event going on — its item, the level it needs, the time left (a bar running out), how many
    /// this run took — and the next ones; a slim grey row when none is on. The card's bottom is returned.
    /// </summary>
    private float DrawEvents(Graphics g, RectangleF area, float y, EventCard events, Font bold, Font small, Font tiny)
    {
        float s = S;
        var now = DateTime.Now;
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        var mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        float x = area.X + 12 * s, w = area.Width - 24 * s;
        var live = FullEvents(events);
        if (live.Count == 0 && events.Live.FirstOrDefault() is { } tooHigh)
        {
            // On, but the level doesn't allow it: one quiet row (it took half the panel in red).
            var row = new RectangleF(area.X, y, area.Width, 34 * s);
            Card(g, row);
            Icons.Draw(g, "bell", new RectangleF(x, row.Y + 10 * s, 14 * s, 14 * s), Theme.Faint, 1.6f);
            TextRenderer.DrawText(g, $"{tooHigh.Item} · Sv {tooHigh.MinLevel}+", bold, Rectangle.Round(new RectangleF(x + 22 * s, row.Y, w * 0.62f, row.Height)), Theme.Muted, flags);
            TextRenderer.DrawText(g, $"seviye yetmiyor · {EventCard.Left(tooHigh.End - now)}", small,
                Rectangle.Round(new RectangleF(x + w * 0.5f, row.Y, w * 0.5f, row.Height)), Theme.Faint, right);
            return row.Bottom;
        }
        string NextText(NextEvent e) => $"{e.Start:HH:mm} · {e.Item}" + (e.MinLevel > 1 ? $" (Sv {e.MinLevel}+)" : "") + $" · {EventCard.Left(e.Start - now)} sonra";

        if (live.Count == 0)
        {
            // Nothing on: one quiet row, with when the next one starts.
            var row = new RectangleF(area.X, y, area.Width, 34 * s);
            Card(g, row);
            Icons.Draw(g, "bell", new RectangleF(x, row.Y + 10 * s, 14 * s, 14 * s), Theme.Faint, 1.6f);
            TextRenderer.DrawText(g, "Şu an etkinlik yok", bold, Rectangle.Round(new RectangleF(x + 22 * s, row.Y, w * 0.45f, row.Height)), Theme.Muted, flags);
            if (events.Next.FirstOrDefault() is { } first)
                TextRenderer.DrawText(g, $"sıradaki {first.Start:HH:mm} ({EventCard.Left(first.Start - now)})", small,
                    Rectangle.Round(new RectangleF(x + w * 0.45f, row.Y, w * 0.55f, row.Height)), Theme.Faint, right);
            return row.Bottom;
        }

        using var name = PanelFont(11f, FontStyle.Bold);
        float h = EventHeight(events) * s;
        var card = new RectangleF(area.X, y, area.Width, h);
        using (var path = Theme.RoundRect(card, 10 * s))
        {
            using var fill = new LinearGradientBrush(card, Color.FromArgb(255, Blend(Theme.Surface, Theme.Gold, 0.16f)), Theme.Surface, 90f);
            g.FillPath(fill, path);
            using var pen = new Pen(Color.FromArgb(150, Theme.Gold));
            g.DrawPath(pen, path);
        }
        float cy = card.Y + 8 * s;
        Icons.Draw(g, "bell", new RectangleF(x, cy + 1 * s, 14 * s, 14 * s), Theme.GoldLight, 1.7f);
        TextRenderer.DrawText(g, live.Count > 1 ? $"ETKİNLİK · {live.Count} TANE" : "ETKİNLİK", tiny, Rectangle.Round(new RectangleF(x + 20 * s, cy, w, 16 * s)), Theme.GoldLight, flags);
        // A small "now" mark.
        var on = new RectangleF(card.Right - 12 * s - 50 * s, cy, 50 * s, 16 * s);
        using (var path = Theme.RoundRect(on, on.Height / 2))
        using (var fill = new SolidBrush(Color.FromArgb(60, Theme.Green)))
            g.FillPath(fill, path);
        TextRenderer.DrawText(g, "● ŞİMDİ", tiny, Rectangle.Round(on), Theme.Green, mid);
        cy += 22 * s;
        foreach (var e in live)
        {
            var left = e.End - now;
            // The item, the level it needs on the right.
            float pillW = 0;
            if (e.MinLevel > 1)
            {
                string lv = $"Sv {e.MinLevel}+";
                pillW = TextRenderer.MeasureText(lv, tiny).Width + 12 * s;
                var pill = new RectangleF(x + w - pillW, cy + 3 * s, pillW, 16 * s);
                var tone = e.LevelOk ? Theme.GoldLight : Theme.Red;
                using (var path = Theme.RoundRect(pill, pill.Height / 2))
                using (var fill = new SolidBrush(Color.FromArgb(44, tone)))
                    g.FillPath(fill, path);
                TextRenderer.DrawText(g, lv, tiny, Rectangle.Round(pill), tone, mid);
            }
            TextRenderer.DrawText(g, e.Item, name, Rectangle.Round(new RectangleF(x, cy, w - pillW - 6 * s, 22 * s)), Theme.Text, flags);
            cy += 22 * s;
            // Until when, how much is left / too low a level; what this run took.
            string note = e.LevelOk
                ? $"{e.End:HH:mm}'e kadar · {EventCard.Left(left)} kaldı"
                : $"Seviyen yetmiyor (Sv {e.MinLevel}) · {EventCard.Left(left)} kaldı";
            TextRenderer.DrawText(g, note, small, Rectangle.Round(new RectangleF(x, cy, w * 0.66f, 16 * s)), e.LevelOk ? Theme.Muted : Theme.Red, flags);
            if (e.LevelOk)
                TextRenderer.DrawText(g, e.Taken > 0 ? $"{e.Taken} adet alındı" : "henüz düşmedi", small,
                    Rectangle.Round(new RectangleF(x + w * 0.6f, cy, w * 0.4f, 16 * s)), e.Taken > 0 ? Theme.Green : Theme.Faint, right);
            cy += 20 * s;
            // The time left, running out.
            double total = (e.End - e.Start).TotalSeconds;
            double share = total > 0 ? Math.Clamp(left.TotalSeconds / total, 0, 1) : 0;
            var track = new RectangleF(x, cy, w, 5 * s);
            using (var path = Theme.RoundRect(track, 2.5f * s))
            using (var back = new SolidBrush(Theme.Inset))
                g.FillPath(back, path);
            if (share > 0.01)
            {
                using var path = Theme.RoundRect(track with { Width = (float)(track.Width * share) }, 2.5f * s);
                using var fill = new SolidBrush(share < 0.15 ? Tones.Of(Tone.Amber) : Theme.Gold);
                g.FillPath(fill, path);
            }
            cy += 12 * s;
        }
        if (events.Next.Count > 0)
        {
            using (var sep = new Pen(Color.FromArgb(70, Theme.Border)))
                g.DrawLine(sep, x, cy, x + w, cy);
            cy += 5 * s;
            foreach (var e in events.Next)
            {
                TextRenderer.DrawText(g, "SIRADAKİ", tiny, Rectangle.Round(new RectangleF(x, cy, 60 * s, 16 * s)), Theme.Faint, flags);
                TextRenderer.DrawText(g, NextText(e), small, Rectangle.Round(new RectangleF(x + 60 * s, cy, w - 60 * s, 16 * s)), Theme.Muted, flags);
                cy += 17 * s;
            }
        }
        return card.Bottom;
    }

    /// <summary>The tile with the network card's MAC address, a slim row under the connection's.</summary>
    internal const string CardCaption = "MAC ADRESİ";

    /// <summary>The DURUM tiles (two a row) and the slim rows under them: the connection, the break when it is off.</summary>
    private (List<StatusSummary.Tile> Tiles, List<StatusSummary.Tile> Slim) StatusTiles()
    {
        var tiles = _now.Tiles.Where(t => _now.Run == null || t.Caption != "BU OTURUM").ToList();
        if (_info.Market == null && !_now.Vision && !tiles.Any(t => t.Caption == "SON 10 DAKİKA"))
            tiles.Add(new("SON 10 DAKİKA", _info.Exp10.Length > 0 ? _info.Exp10 + " EXP" : "—", _info.Exp10.Length > 0 ? (_info.Exp10Average.Length > 0 ? _info.Exp10Average : "bu sürede kazanılan") : "ölçülüyor", Icon: "bolt"));
        if (_now.BagView != null)
            tiles.RemoveAll(t => t.Caption == "ÇANTA");
        var slim = tiles.Where(t => t.Caption is "BAĞLANTI" or CardCaption or "HEDEF" || t.Caption == "ÇIKIŞ MOLASI" && t.Value == "Kapalı")
            .OrderBy(t => t.Caption == "HEDEF" ? 0 : 1).ToList();
        tiles.RemoveAll(slim.Contains);
        if (_now.Bonus is { } bonus)
            slim.Insert(slim.FindIndex(t => t.Caption == "HEDEF") + 1, bonus);
        return (tiles, slim);
    }

    /// <summary>The run card's chart shows: at least two of the last hour's 5 minutes have EXP.</summary>
    private bool Spark => _squeeze < 2 && SparkData;
    private bool SparkData => _now.ExpHistory.Count(x => x > 0) >= 2;

    /// <summary>The bag card's height (logical pixels).</summary>
    private const float BagHeight = 132;
    /// <summary>With the slots' pictures: taller, the items big enough to tell apart.</summary>
    /// <summary>The picture bag's card: as high as its grid at the panel's width needs (no empty band under it).</summary>
    private float BagHeightOf(Bag bag, int squeeze)
    {
        if (bag.Pictures == null)
            return squeeze >= 4 ? 34 : BagWide(bag) ? 28 + 8 * WideCell(bag) + 10 : BagHeight;
        const int cols = SekoBot.Vision.ScreenInventory.Columns, rows = SekoBot.Vision.ScreenInventory.Rows;
        int pages = Math.Max(1, (bag.Slots.Length + cols * rows - 1) / (cols * rows));
        float w = (Width - 2 * Pad) / S - 24;
        float cell = Math.Min(34, (w - 6 * (pages - 1)) / (pages * cols));
        return 8 + 21 + 20 + rows * cell + 12;
    }

    /// <summary>Three pages and more: the squares over the card's whole width, the numbers in its title line.</summary>
    private static bool BagWide(Bag bag) => BagPages(bag) >= 3;
    private static int BagPages(Bag bag) => Math.Max(1, (bag.Slots.Length + 47) / 48);
    private float WideCell(Bag bag) => Math.Min(16, ((Width - 2 * Pad) / S - 24 - 8 * (BagPages(bag) - 1)) / (BagPages(bag) * SekoBot.Memory.CharacterProgress.Columns));

    /// <summary>The bag card's title line: its free places on the left, what is to be sold and thrown on the right.</summary>
    private void DrawBagHead(Graphics g, RectangleF line, Bag bag, Font bold, Font small, Font tiny)
    {
        float s = S, x = line.X;
        Icons.Draw(g, "bag", new RectangleF(x, line.Y + (line.Height - 13 * s) / 2, 13 * s, 13 * s), Theme.GoldLight, 1.6f);
        x += 18 * s;
        var one = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        void Word(string text, Font font, Color color)
        {
            int w = TextRenderer.MeasureText(g, text, font, Size.Empty, one).Width;
            TextRenderer.DrawText(g, text, font, Rectangle.Round(new RectangleF(x, line.Y, w + 2, line.Height)), color, LeftText);
            x += w + 5 * s;
        }
        Word("ÇANTA", tiny, Theme.GoldLight);
        Word($"{bag.Free} boş", bold, bag.Free <= 0 ? Theme.Red : bag.Free <= 2 ? Theme.Yellow : Theme.Text);
        Word($"/ {bag.Slots.Length}", small, Theme.Muted);
        float right = line.Right;
        foreach (var (count, word, color) in new[] { (bag.Throw, "atılacak", Theme.Red), (bag.Sell, "satılacak", Theme.Yellow) })
        {
            string text = $"{count} {word}";
            int w = TextRenderer.MeasureText(g, text, small, Size.Empty, one).Width;
            TextRenderer.DrawText(g, text, small, Rectangle.Round(new RectangleF(right - w, line.Y, w + 2, line.Height)), count > 0 ? Theme.Text : Theme.Faint, LeftText);
            right -= w + 9 * s;
            using (var dot = new SolidBrush(color))
                g.FillEllipse(dot, right, line.Y + (line.Height - 6 * s) / 2, 6 * s, 6 * s);
            right -= 9 * s;
        }
    }

    /// <summary>The last hour's EXP, 5 minutes a bar (the newest on the right, gold; the others dimmer).</summary>
    private void DrawSpark(Graphics g, RectangleF r, Font tiny)
    {
        float s = S;
        var h = _now.ExpHistory;
        long most = Math.Max(1, h.Max());
        float labelW = 82 * s, bw = (r.Width - labelW) / Math.Max(1, h.Count), barW = Math.Max(2 * s, bw - 3 * s);
        TextRenderer.DrawText(g, "SON 1 SAAT", tiny, Rectangle.Round(new RectangleF(r.X, r.Y, labelW, r.Height / 2)), Theme.Faint, LeftText);
        TextRenderer.DrawText(g, "toplam " + Shorten(h.Sum().ToString()), tiny, Rectangle.Round(new RectangleF(r.X, r.Y + r.Height / 2, labelW, r.Height / 2)), Theme.Muted, LeftText);
        for (int i = 0; i < h.Count; i++)
        {
            float share = (float)h[i] / most, bh = Math.Max(2 * s, r.Height * share);
            var bar = new RectangleF(r.X + labelW + i * bw, r.Bottom - bh, barW, bh);
            bool last = i == h.Count - 1;
            using var path = Theme.RoundRect(bar, Math.Min(2 * s, barW / 2));
            using var fill = new SolidBrush(h[i] == 0 ? Theme.Inset : last ? Theme.GoldLight : Color.FromArgb(150, Theme.Gold));
            g.FillPath(fill, path);
        }
    }

    /// <summary>
    /// ÇANTA: the bag's pages as small squares (empty, kept, to be sold, to be thrown), beside them the free places, what
    /// is to be sold and thrown and when the market was last visited. The card's bottom is returned.
    /// </summary>
    private float DrawBag(Graphics g, RectangleF card, Bag bag, Font bold, Font small, Font tiny)
    {
        if (bag.Pictures != null)
            return DrawBagPictures(g, card, bag, small, tiny);
        float s = S;
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        Card(g, card);
        if (bag.Free <= 2)
            using (var mark = new SolidBrush(Tones.Of(bag.Free <= 0 ? Tone.Red : Tone.Amber)))
                g.FillRectangle(mark, card.X + 1, card.Y + 10 * s, 3 * s, card.Height - 20 * s);
        const int cols = SekoBot.Memory.CharacterProgress.Columns, rows = 8;
        int pages = Math.Max(1, (bag.Slots.Length + cols * rows - 1) / (cols * rows));
        bool wide = BagWide(bag) || _squeeze >= 4;
        if (wide)
            DrawBagHead(g, new RectangleF(card.X + 12 * s, card.Y, card.Width - 24 * s, _squeeze >= 4 ? card.Height : 28 * s), bag, bold, small, tiny);
        if (_squeeze >= 4)
            return card.Bottom;
        float inner = card.Height - 24 * s, pageGap = 6 * s;
        float gridRoom = card.Width * 0.58f - 12 * s;
        float cell = Math.Min(inner / rows, (gridRoom - pageGap * (pages - 1)) / (pages * cols));
        float gx = card.X + 12 * s, gy = card.Y + (card.Height - cell * rows) / 2;
        if (wide)
        {
            pageGap = 8 * s;
            cell = WideCell(bag) * s;
            gx = card.X + (card.Width - pages * cols * cell - (pages - 1) * pageGap) / 2;
            gy = card.Y + 28 * s;
        }
        Color kept = Blend(Theme.Secondary, Theme.Gold, 0.30f), sell = Theme.Yellow, junk = Theme.Red;
        Color own = Blend(Theme.Inset, Theme.Muted, 0.45f), bot = Color.FromArgb(80, 170, 255);
        for (int i = 0; i < bag.Slots.Length; i++)
        {
            int page = i / (cols * rows), inPage = i % (cols * rows);
            var r = new RectangleF(gx + page * (cols * cell + pageGap) + inPage % cols * cell, gy + inPage / cols * cell, cell - 1.5f * s, cell - 1.5f * s);
            if (bag.Items != null && bag.Slots[i] != SekoBot.Bot.BotEngine.SlotKind.Empty)
                _bagCells.Add((r, i));
            Color c = bag.Slots[i] switch
            {
                // GÖRÜNTÜ mode: the user's own items (never touched), plain.
                SekoBot.Bot.BotEngine.SlotKind.Kept when _now.Vision => own,
                SekoBot.Bot.BotEngine.SlotKind.Kept => kept,
                SekoBot.Bot.BotEngine.SlotKind.Sell => sell,
                SekoBot.Bot.BotEngine.SlotKind.Throw => junk,
                SekoBot.Bot.BotEngine.SlotKind.Bot => bot,
                _ => Theme.Inset,
            };
            using var path = Theme.RoundRect(r, Math.Min(2 * s, r.Width / 3));
            using var fill = new SolidBrush(c);
            g.FillPath(fill, path);
        }
        if (wide)
            return card.Bottom;
        // The numbers beside the grid.
        float tx = gx + pages * cols * cell + (pages - 1) * pageGap + 12 * s, tw = card.Right - 10 * s - tx, ty = card.Y + 10 * s;
        using var value = PanelFont(13f, FontStyle.Bold);
        Icons.Draw(g, "bag", new RectangleF(tx, ty + 2 * s, 13 * s, 13 * s), Theme.GoldLight, 1.6f);
        TextRenderer.DrawText(g, "ÇANTA", tiny, Rectangle.Round(new RectangleF(tx + 18 * s, ty, tw - 18 * s, 17 * s)), Theme.Faint, flags);
        ty += 18 * s;
        TextRenderer.DrawText(g, $"{bag.Free} boş", value, Rectangle.Round(new RectangleF(tx, ty, tw, 24 * s)),
            bag.Free <= 0 ? Theme.Red : bag.Free <= 2 ? Theme.Yellow : Theme.Text, flags);
        ty += 24 * s;
        TextRenderer.DrawText(g, $"{bag.Slots.Length} yerden", small, Rectangle.Round(new RectangleF(tx, ty, tw, 16 * s)), Theme.Muted, flags);
        ty += 20 * s;
        void Legend(Color c, string text, Color fore)
        {
            using (var dot = new SolidBrush(c))
                g.FillEllipse(dot, tx, ty + 5 * s, 7 * s, 7 * s);
            TextRenderer.DrawText(g, text, small, Rectangle.Round(new RectangleF(tx + 12 * s, ty, tw - 12 * s, 16 * s)), fore, flags);
            ty += 17 * s;
        }
        if (_now.Vision)
        {
            // Only what the bot picked up may be thrown; the user's own items are never touched.
            int mine = ItemsOf(bag, SekoBot.Bot.BotEngine.SlotKind.Kept), bots = ItemsOf(bag, SekoBot.Bot.BotEngine.SlotKind.Bot),
                throws = ItemsOf(bag, SekoBot.Bot.BotEngine.SlotKind.Throw);
            Legend(own, $"{mine} senin", Theme.Text);
            Legend(bot, $"{bots} bot · satılacak", bots > 0 ? Theme.Text : Theme.Faint);
            Legend(junk, $"{throws} bot · atılacak", throws > 0 ? Theme.Text : Theme.Faint);
        }
        else
        {
            Legend(sell, $"{bag.Sell} satılacak", bag.Sell > 0 ? Theme.Text : Theme.Faint);
            Legend(junk, $"{bag.Throw} atılacak", bag.Throw > 0 ? Theme.Text : Theme.Faint);
        }
        TextRenderer.DrawText(g, bag.LastShop, small, Rectangle.Round(new RectangleF(tx, ty, tw, 16 * s)), Theme.Faint, flags);
        return card.Bottom;
    }

    /// <summary>
    /// GÖRÜNTÜ: the bag with its real items (the slots' pictures from the last look at the inventory), the whole card
    /// wide; the bot's own framed (blue: to sell, red: to throw), a slot filled since the look a plain square.
    /// </summary>
    /// <summary>The bag's slots as last drawn (for the pointer) and the one the pointer is over.</summary>
    private readonly List<(RectangleF Area, int Slot)> _bagCells = [];
    private (int Slot, Point At)? _bagTip;

    private float DrawBagPictures(Graphics g, RectangleF card, Bag bag, Font small, Font tiny)
    {
        float s = S;
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        Card(g, card);
        if (bag.Free <= 2)
            using (var mark = new SolidBrush(Tones.Of(bag.Free <= 0 ? Tone.Red : Tone.Amber)))
                g.FillRectangle(mark, card.X + 1, card.Y + 10 * s, 3 * s, card.Height - 20 * s);
        const int cols = SekoBot.Vision.ScreenInventory.Columns, rows = SekoBot.Vision.ScreenInventory.Rows;
        var K = new { Kept = SekoBot.Bot.BotEngine.SlotKind.Kept, Bot = SekoBot.Bot.BotEngine.SlotKind.Bot, Throw = SekoBot.Bot.BotEngine.SlotKind.Throw, Empty = SekoBot.Bot.BotEngine.SlotKind.Empty };
        Color own = Blend(Theme.Inset, Theme.Muted, 0.45f), bot = Color.FromArgb(80, 170, 255), junk = Theme.Red;
        // The numbers on one line over the grid.
        float x = card.X + 12 * s, y = card.Y + 8 * s, w = card.Width - 24 * s;
        Icons.Draw(g, "bag", new RectangleF(x, y + 2 * s, 13 * s, 13 * s), Theme.GoldLight, 1.6f);
        int bots = ItemsOf(bag, K.Bot), throws = ItemsOf(bag, K.Throw);
        string line = $"{bag.Free} boş / {bag.Slots.Length}  ·  bot: {bots} satılacak, {throws} atılacak";
        TextRenderer.DrawText(g, line, small, Rectangle.Round(new RectangleF(x + 18 * s, y, w - 18 * s, 17 * s)),
            bag.Free <= 0 ? Theme.Red : bag.Free <= 2 ? Theme.Yellow : Theme.Text, flags);
        y += 21 * s;
        // What the colours mean (the user: "hangi renk ne anlama geliyo onu da yaz oraya"): a square for an item of the
        // bot's whose picture isn't kept yet, the frame round every item of the bot's.
        float lx = x;
        foreach (var (color, text) in new[] { (bot, "satılacak"), (junk, "atılacak"), (own, "senin eşyan") })
        {
            using (var mark = new SolidBrush(color))
                g.FillRectangle(mark, lx, y + 4 * s, 9 * s, 9 * s);
            int tw = TextRenderer.MeasureText(g, text, tiny, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            TextRenderer.DrawText(g, text, tiny, Rectangle.Round(new RectangleF(lx + 12 * s, y, tw + 4, 17 * s)), Theme.Muted, flags);
            lx += 12 * s + tw + 12 * s;
        }
        y += 20 * s;
        int pages = Math.Max(1, (bag.Slots.Length + cols * rows - 1) / (cols * rows));
        float pageGap = 6 * s;
        float cell = Math.Min((card.Bottom - 8 * s - y) / rows, (w - pageGap * (pages - 1)) / (pages * cols));
        float gx = x + (w - (pages * cols * cell + (pages - 1) * pageGap)) / 2;
        var mode = g.InterpolationMode;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        try
        {
            var lower = new HashSet<int>();
            for (int i = 0; i < bag.Slots.Length; i++)
            {
                int page = i / (cols * rows), inPage = i % (cols * rows);
                // The slots touching, as the game draws them (each picture is its whole slot, frame and all: a tall
                // item's two halves join).
                var r = new RectangleF(gx + page * (cols * cell + pageGap) + inPage % cols * cell, y + inPage / cols * cell, cell, cell);
                var kind = bag.Slots[i];
                if (lower.Contains(i))
                    continue; // drawn with the tall item over it
                // A tall item: one picture over its two slots (its two halves joined, no gap between).
                if (bag.Items is { } its && i < its.Length && its[i].Tall && inPage / cols + 1 < rows && i + cols < bag.Slots.Length)
                {
                    lower.Add(i + cols);
                    var whole = new RectangleF(r.X, r.Y, r.Width, 2 * cell);
                    _bagCells.Add((whole, i));
                    using var tallPath = new System.Drawing.Drawing2D.GraphicsPath();
                    tallPath.AddRectangle(RectangleF.Inflate(whole, -0.8f * s, -0.8f * s));
                    using (var back = new SolidBrush(Theme.Inset))
                        g.FillPath(back, tallPath);
                    var upper = bag.Pictures![i];
                    var under = i + cols < bag.Pictures.Length ? bag.Pictures[i + cols] : null;
                    try
                    {
                        if (upper != null)
                            g.DrawImage(upper, new RectangleF(whole.X, whole.Y, whole.Width, whole.Height / 2));
                        if (under != null)
                            g.DrawImage(under, new RectangleF(whole.X, whole.Y + whole.Height / 2, whole.Width, whole.Height / 2));
                    }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
                    if (upper == null && under == null)
                        using (var fill = new SolidBrush(kind == K.Kept ? own : kind == K.Throw ? junk : bot))
                            g.FillPath(fill, tallPath);
                    if (_bagTip is { } tallTip && tallTip.Slot == i)
                        using (var lit = new Pen(Theme.GoldLight, 1.6f * s))
                            g.DrawPath(lit, tallPath);
                    else if (kind == K.Bot || kind == K.Throw)
                        using (var edge = new Pen(kind == K.Throw ? junk : bot, 1.6f * s))
                            g.DrawPath(edge, tallPath);
                    continue;
                }
                if (kind != K.Empty)
                    _bagCells.Add((r, i));
                using var path = new System.Drawing.Drawing2D.GraphicsPath();
                path.AddRectangle(RectangleF.Inflate(r, -0.8f * s, -0.8f * s));
                using (var back = new SolidBrush(Theme.Inset))
                    g.FillRectangle(back, r);
                if (kind == K.Empty)
                {
                    // An empty slot: a soft square in a thin frame, every page alike (the grid reads as the game's).
                    using (var hole = new SolidBrush(Blend(Theme.Surface, Theme.Muted, 0.10f)))
                        g.FillRectangle(hole, RectangleF.Inflate(r, -1f * s, -1f * s));
                    using (var seam = new Pen(Theme.Background, 1f))
                        g.DrawRectangle(seam, r.X, r.Y, r.Width, r.Height);
                    continue;
                }
                if (i < bag.Pictures!.Length && bag.Pictures[i] is { } pic)
                {
                    try { g.DrawImage(pic, r); }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
                }
                else
                    using (var fill = new SolidBrush(kind == K.Kept ? own : kind == K.Throw ? junk : bot))
                        g.FillPath(fill, path);
                // The one under the pointer lit; else the bot's framed.
                if (_bagTip is { } tip && tip.Slot == i)
                    using (var lit = new Pen(Theme.GoldLight, 1.6f * s))
                        g.DrawPath(lit, path);
                else if (kind == K.Bot || kind == K.Throw)
                    using (var edge = new Pen(kind == K.Throw ? junk : bot, 1.6f * s))
                        g.DrawPath(edge, path);
            }
        }
        finally
        {
            g.InterpolationMode = mode;
        }
        return card.Bottom;
    }

    /// <summary>A tile as one slim row: its icon and caption, the value, the note on the right.</summary>
    private void DrawSlim(Graphics g, RectangleF row, StatusSummary.Tile t, Font bold, Font small, Font tiny)
    {
        float s = S;
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
        Card(g, row);
        var tone = t.Tone == Tone.Neutral ? Theme.GoldLight : Tones.Of(t.Tone);
        float x = row.X + 10 * s;
        if (t.Icon.Length > 0)
            Icons.Draw(g, t.Icon, new RectangleF(x, row.Y + (row.Height - 13 * s) / 2, 13 * s, 13 * s), tone, 1.6f);
        x += 20 * s;
        var one = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        int capW = TextRenderer.MeasureText(g, t.Caption, tiny, Size.Empty, one).Width;
        TextRenderer.DrawText(g, t.Caption, tiny, Rectangle.Round(new RectangleF(x, row.Y, capW + 2, row.Height)), Theme.Faint, flags);
        x += capW + 8 * s;
        int valueW = Math.Min(TextRenderer.MeasureText(g, t.Value, bold, Size.Empty, one).Width + 2, (int)(row.Right - 10 * s - x));
        TextRenderer.DrawText(g, t.Value, bold, Rectangle.Round(new RectangleF(x, row.Y, valueW, row.Height)), t.Tone == Tone.Neutral ? Theme.Text : tone, flags);
        x += valueW + 8 * s;
        if (t.Note.Length > 0 && row.Right - 10 * s - x > 30 * s)
            TextRenderer.DrawText(g, t.Note, small, Rectangle.Round(new RectangleF(x, row.Y, row.Right - 10 * s - x, row.Height)), Theme.Muted, right);
        // The goal: how far, a thin bar along the bottom.
        if (t.Caption == "HEDEF" && t.Bar is double share)
        {
            var track = new RectangleF(row.X + 10 * s, row.Bottom - 5 * s, row.Width - 20 * s, 2.5f * s);
            using (var back = new SolidBrush(Theme.Inset))
                g.FillRectangle(back, track);
            using (var fill = new SolidBrush(Theme.Gold))
                g.FillRectangle(fill, track with { Width = (float)(track.Width * Math.Clamp(share, 0, 1)) });
        }
    }

    /// <summary>The quick controls: "− Mob en fazla N +", "Şimdi at / sat", "Saldırı açık / kapalı".</summary>
    private void DrawQuick(Graphics g, Font bold, Font tiny)
    {
        float s = S;
        var mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        void Pill(RectangleF r, bool over, Color? edge = null)
        {
            using var path = Theme.RoundRect(r, 8 * s);
            Fx.Surface(g, path, r, over ? Theme.SecondaryHover : Theme.Secondary, over ? Theme.Gold : null, 0.05f);
            if (edge is { } line)
            {
                using var pen = new Pen(line);
                g.DrawPath(pen, path);
            }
        }
        // The mob count: one pill, − and + at its ends.
        var less = QuickPart(QuickLess);
        var more = QuickPart(QuickMore);
        var count = RectangleF.FromLTRB(less.X, less.Y, more.Right, less.Bottom);
        Pill(count, false);
        foreach (var (r, id, sign) in new[] { (less, QuickLess, "−"), (more, QuickMore, "+") })
        {
            if (_hover == id)
                using (var path = Theme.RoundRect(RectangleF.Inflate(r, -2 * s, -2 * s), 6 * s))
                using (var fill = new SolidBrush(Theme.SecondaryHover))
                    g.FillPath(fill, path);
            TextRenderer.DrawText(g, sign, bold, Rectangle.Round(r), _hover == id ? Theme.GoldLight : Theme.Muted, mid);
        }
        var label = RectangleF.FromLTRB(less.Right, count.Y, more.Left, count.Bottom);
        // "EN FAZLA MOB" over the number (the most mobs gathered at once).
        TextRenderer.DrawText(g, "MOB", tiny, Rectangle.Round(label with { Height = label.Height * 0.5f, Y = label.Y + 1 * s }), Theme.Faint, mid);
        TextRenderer.DrawText(g, _now.PullMax.ToString(), bold, Rectangle.Round(label with { Y = label.Y + label.Height * 0.42f, Height = label.Height * 0.55f }), Theme.Text, mid);
        // Throw / sell now, save the area: an icon and a word (the icon left out when it doesn't fit).
        void Labelled(int id, string icon, string text)
        {
            var r = QuickPart(id);
            Pill(r, _hover == id);
            float isz = 12 * s;
            var size = TextRenderer.MeasureText(text, tiny);
            bool withIcon = isz + 4 * s + size.Width <= r.Width - 8 * s;
            float x0 = r.X + (r.Width - (withIcon ? isz + 4 * s : 0) - size.Width) / 2;
            if (withIcon)
                Icons.Draw(g, icon, new RectangleF(x0, r.Y + (r.Height - isz) / 2, isz, isz), _hover == id ? Theme.GoldLight : Theme.Muted, 1.6f);
            TextRenderer.DrawText(g, text, tiny, new Point((int)(x0 + (withIcon ? isz + 4 * s : 0)), (int)(r.Y + (r.Height - size.Height) / 2)), Theme.Text, TextFormatFlags.NoPrefix);
        }
        Labelled(QuickClean, "bag", "At / sat");
        Labelled(QuickSpot, "pin", "Alanı kaydet");
        // Attack on / off.
        var attack = QuickPart(QuickAttack);
        Pill(attack, _hover == QuickAttack, _now.Attack ? null : Color.FromArgb(150, Theme.Yellow));
        string attackText = _now.Attack ? "Saldırı" : "Saldırı yok";
        using (var dot = new SolidBrush(_now.Attack ? Theme.Green : Theme.Yellow))
        {
            var ts = TextRenderer.MeasureText(attackText, tiny);
            float d = 7 * s, ax = attack.X + (attack.Width - d - 6 * s - ts.Width) / 2;
            g.FillEllipse(dot, ax, attack.Y + (attack.Height - d) / 2, d, d);
            TextRenderer.DrawText(g, attackText, tiny, new Point((int)(ax + d + 6 * s), (int)(attack.Y + (attack.Height - ts.Height) / 2)), Theme.Text, TextFormatFlags.NoPrefix);
        }
    }

    private static Color Blend(Color a, Color b, float k) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));

    /// <summary>EŞYALAR: this run's items — picked, thrown, sold — as a table (the wheel scrolls it), the totals under it.</summary>
    private void DrawPager(Graphics g, RectangleF footer, Font font, int previous, int next, string range)
    {
        float w = 56 * S;
        _previousPage = new RectangleF(footer.Left, footer.Top, w, footer.Height);
        _nextPage = new RectangleF(footer.Right - w, footer.Top, w, footer.Height);
        _previousOffset = previous;
        _nextOffset = next;
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, "‹ Geri", font, Rectangle.Round(_previousPage), Theme.GoldLight, flags);
        TextRenderer.DrawText(g, range, font, Rectangle.Round(footer), Theme.Muted, flags);
        TextRenderer.DrawText(g, "İleri ›", font, Rectangle.Round(_nextPage), Theme.GoldLight, flags);
    }

    /// <summary>EŞYALAR's button under the table: an item's picture taught by hand.</summary>
    private void DrawTeachButton(Graphics g, RectangleF button, Font bold)
    {
        float s = S;
        _teachButton = button;
        bool over = button.Contains(PointToClient(Cursor.Position));
        GoldOutline(g, button, over);
        TextRenderer.DrawText(g, "🔍  Eşya tanıt (resminden öğret)", bold, Rectangle.Round(button), Theme.GoldLight,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    /// <summary>
    /// The bag as in the game: every page with its items' pictures, those to sell framed yellow, those to throw red; over an
    /// item: its name, how many, what the shop gives. The pages beside or under each other, whichever draws them biggest.
    /// </summary>
    private void DrawBagPage(Graphics g, RectangleF area, Bag bag, Font bold, Font small, Font tiny)
    {
        float s = S;
        const int cols = SekoBot.Memory.CharacterProgress.Columns, rows = 8;
        int pages = BagPages(bag);
        float head = 28 * s, gap = 8 * s;
        float CellOf(int across)
        {
            int down = (pages + across - 1) / across;
            return Math.Min((area.Width - 20 * s - (across - 1) * gap) / (across * cols), (area.Height - head - 10 * s - (down - 1) * gap) / (down * rows));
        }
        int across = Enumerable.Range(1, pages).MaxBy(CellOf), down = (pages + across - 1) / across;
        float cell = Math.Min(34 * s, CellOf(across));
        // A low panel: the squares big enough to know the items, the pages scrolled.
        float room = area.Height - head - 10 * s;
        if (cell < 20 * s)
        {
            (across, down) = (Math.Min(2, pages), (pages + 1) / Math.Min(2, pages));
            cell = Math.Min(26 * s, (area.Width - 24 * s - (across - 1) * gap) / (across * cols));
        }
        float gridW = across * cols * cell + (across - 1) * gap, gridH = down * rows * cell + (down - 1) * gap, viewH = Math.Min(gridH, room);
        _scroll = Math.Clamp(_scroll, 0, (int)Math.Ceiling(Math.Max(0, gridH - viewH - 0.5f) / cell));
        float gone = Math.Min(_scroll * cell, gridH - viewH);
        var card = new RectangleF(area.X, area.Y, area.Width, head + viewH + 10 * s);
        Card(g, card);
        DrawBagHead(g, new RectangleF(card.X + 12 * s, card.Y, card.Width - 24 * s, head), bag, bold, small, tiny);
        float gx = card.X + (card.Width - gridW) / 2, gy = card.Y + head - gone;
        var view = new RectangleF(card.X, card.Y + head - 1, card.Width, viewH + 2);
        if (gridH > viewH + 1)
            ScrollThumb(g, view, _scroll, (int)(viewH / cell), (int)Math.Ceiling(gridH / cell));
        var clip = g.Save();
        g.SetClip(view, System.Drawing.Drawing2D.CombineMode.Intersect);
        var lower = new HashSet<int>();
        for (int i = 0; i < bag.Slots.Length; i++)
        {
            if (lower.Contains(i))
                continue;
            int page = i / (cols * rows), inPage = i % (cols * rows);
            var item = i < bag.Items!.Length ? bag.Items[i] : default;
            bool tall = item.Tall && inPage / cols + 1 < rows;
            if (tall)
                lower.Add(i + cols);
            var r = new RectangleF(gx + page % across * (cols * cell + gap) + inPage % cols * cell, gy + page / across * (rows * cell + gap) + inPage / cols * cell,
                cell - 1.5f * s, (tall ? 2 : 1) * cell - 1.5f * s);
            if (r.Bottom < view.Y || r.Y > view.Bottom)
                continue;
            var kind = bag.Slots[i];
            bool empty = kind == SekoBot.Bot.BotEngine.SlotKind.Empty;
            using var path = Theme.RoundRect(r, 3 * s);
            using (var fill = new SolidBrush(empty ? Blend(Theme.Inset, Theme.Secondary, 0.35f) : Theme.Secondary))
                g.FillPath(fill, path);
            if (empty)
                continue;
            _bagCells.Add((RectangleF.Intersect(r, view), i));
            if (item.Name is { Length: > 0 } called)
                CardClick(RectangleF.Intersect(r, view), called);
            Cells.Small(g, RectangleF.Inflate(r, -2 * s, -2 * s), item.Name ?? "");
            if (item.Count > 1 && cell >= 17 * s)
            {
                // How many: on a dark strip, so it reads on any picture.
                string count = item.Count.ToString();
                var size = TextRenderer.MeasureText(g, count, tiny, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                var at = new RectangleF(r.Right - size.Width - 2 * s, r.Bottom - size.Height + s, size.Width + 2 * s, size.Height - s);
                using (var strip = new SolidBrush(Color.FromArgb(170, Theme.Background)))
                    g.FillRectangle(strip, at);
                TextRenderer.DrawText(g, count, tiny, Rectangle.Round(at), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
            }
            Color? frame = _bagTip?.Slot == i ? Theme.GoldLight : kind == SekoBot.Bot.BotEngine.SlotKind.Sell ? Theme.Yellow : kind == SekoBot.Bot.BotEngine.SlotKind.Throw ? Theme.Red : null;
            using var pen = new Pen(frame ?? Theme.BorderStrong, frame != null ? 1.5f * s : 1);
            g.DrawPath(pen, path);
        }
        g.Restore(clip);
        if (bag.LastShop.Length > 0 && area.Bottom - card.Bottom > 24 * s)
            TextRenderer.DrawText(g, "Son satış: " + bag.LastShop, small, Rectangle.Round(new RectangleF(area.X, card.Bottom + 4 * s, area.Width, 18 * s)), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    private void DrawItems(Graphics g, RectangleF area, Font bold, Font small, Font tiny)
    {
        float s = S;
        var items = _info.Items ?? [];
        if (_info.Market is { } m && !m.StartsWith("🎣", StringComparison.Ordinal))
        {
            Card(g, area);
            TextRenderer.DrawText(g, "Pazar takibinde eşya toplanmaz.\nBulunan kelepir ve aranan ürünler Günlük'te.", small, Rectangle.Round(area), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        var flagsL = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var flagsR = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        bool bagHere = !_now.Vision && _now.BagView is { Items: not null } && _info.Market == null;
        if (items.Count == 0 && !bagHere)
        {
            Card(g, area);
            TextRenderer.DrawText(g, "Bot çalışınca bu turda alınan, atılan\nve satılan eşyalar burada listelenir.", small, Rectangle.Round(area), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        var fate = items;
        // Which items: only when something was sold or thrown (fishing keeps it all).
        if (bagHere || items.Any(i => i.Sold > 0 || i.Thrown > 0))
        {
            float bar = DrawViews(g, area, [.. ItemViews.Select((name, id) => (name, id)).Where(v => v.id != BagViewId || bagHere)], _itemView, tiny, id => { _itemView = id; _scroll = 0; });
            area = RectangleF.FromLTRB(area.Left, area.Top + bar + 6 * s, area.Right, area.Bottom);
            if (bagHere && _itemView == BagViewId)
            {
                DrawBagPage(g, area, _now.BagView!, bold, small, tiny);
                return;
            }
            items = _itemView switch
            {
                1 => [.. fate.Where(i => i.Picked - i.Sold - i.Thrown > 0)],
                2 => [.. fate.Where(i => i.Sold > 0).OrderByDescending(i => i.Sold)],
                3 => [.. fate.Where(i => i.Thrown > 0).OrderByDescending(i => i.Thrown)],
                _ => fate,
            };
        }
        // The totals on top: how many were picked up, sold, thrown.
        var totals = new[] { ("ALINAN", fate.Sum(r => r.Picked), Theme.Green), ("SATILAN", fate.Sum(r => r.Sold), Theme.GoldLight), ("ATILAN", fate.Sum(r => r.Thrown), Theme.Red), ("ÇEŞİT", fate.Count, Theme.Text) };
        using (var number = PanelFont(12f, FontStyle.Bold))
        {
            float gapT = 6 * s, tw = (area.Width - 3 * gapT) / 4;
            for (int i = 0; i < 4; i++)
            {
                var box = new RectangleF(area.X + i * (tw + gapT), area.Y, tw, 42 * s);
                Card(g, box);
                var mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
                TextRenderer.DrawText(g, totals[i].Item2.ToString("N0"), number, Rectangle.Round(new RectangleF(box.X, box.Y + 4 * s, tw, 20 * s)), totals[i].Item2 > 0 ? totals[i].Item3 : Theme.Faint, mid);
                TextRenderer.DrawText(g, totals[i].Item1, tiny, Rectangle.Round(new RectangleF(box.X, box.Y + 24 * s, tw, 14 * s)), Theme.Faint, mid);
            }
        }
        area = RectangleF.FromLTRB(area.Left, area.Top + 48 * s, area.Right, area.Bottom);
        Card(g, area);
        if (items.Count == 0)
        {
            TextRenderer.DrawText(g, "Bu bölümde eşya yok.", small, Rectangle.Round(area), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        // The columns as wide as their captions ("ALINANSATILAN" ran together on a narrow panel).
        float num = Math.Max(46 * s, TextRenderer.MeasureText(g, "SATILAN", tiny, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + 8 * s), x = area.X + 10 * s, w = area.Width - 22 * s, nameW = w - 3 * num;
        float rowH = 25 * s, top = area.Y + 5 * s;
        void Row(float ry, string name, string a, string b, string c, Font font, Color color, Color ca, Color cb, Color cc)
        {
            TextRenderer.DrawText(g, name, font, Rectangle.Round(new RectangleF(x + 32 * s, ry, nameW - 32 * s, rowH)), color, flagsL);
            TextRenderer.DrawText(g, a, font, Rectangle.Round(new RectangleF(x + nameW, ry, num, rowH)), ca, flagsR);
            TextRenderer.DrawText(g, b, font, Rectangle.Round(new RectangleF(x + nameW + num, ry, num, rowH)), cb, flagsR);
            TextRenderer.DrawText(g, c, font, Rectangle.Round(new RectangleF(x + nameW + 2 * num, ry, num, rowH)), cc, flagsR);
        }
        Row(top, "EŞYA", "ALINAN", "SATILAN", "ATILAN", tiny, Theme.Faint, Theme.Faint, Theme.Faint, Theme.Faint);
        using (var line = new Pen(Theme.Border))
            g.DrawLine(line, x, top + rowH, x + w, top + rowH);
        float listTop = top + rowH + 3 * s, totalsH = 6 * s;
        int fit = Math.Max(1, (int)((area.Bottom - listTop - totalsH) / rowH));
        if (items.Count > fit)
        {
            var footer = new RectangleF(area.X, area.Bottom - 24 * s, area.Width, 24 * s);
            area.Height -= footer.Height;
            fit = Math.Max(1, (int)((area.Bottom - listTop - totalsH) / rowH));
            int first = Math.Clamp(_scroll, 0, Math.Max(0, items.Count - fit));
            DrawPager(g, footer, tiny, Math.Max(0, first - fit), Math.Min(items.Count - fit, first + fit),
                $"{first + 1}–{Math.Min(first + fit, items.Count)} / {items.Count}");
        }
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, items.Count - fit));
        for (int i = 0; i < fit && i + _scroll < items.Count; i++)
        {
            var it = items[i + _scroll];
            float ry = listTop + i * rowH;
            if (i % 2 == 1)
                using (var band = new SolidBrush(Color.FromArgb(10, 255, 255, 255)))
                    g.FillRectangle(band, area.X + 4 * s, ry, area.Width - 8 * s, rowH);
            // A dot: what became of it (red thrown, gold sold, green still in the bag).
            var fateColor = it.Picked - it.Sold - it.Thrown > 0 ? Theme.Green : it.Sold >= it.Thrown ? Theme.Gold : Theme.Red;
            using (var dot = new SolidBrush(fateColor))
                g.FillRectangle(dot, x - 4 * s, ry + 5 * s, 2.5f * s, rowH - 10 * s);
            Cells.Small(g, new RectangleF(x + 4 * s, ry + 2 * s, rowH - 4 * s, rowH - 4 * s), it.Name);
            CardClick(new RectangleF(area.X, ry, area.Width, rowH), it.Name);
            static string N(int n) => n > 0 ? n.ToString("N0") : "·";
            Row(ry, it.Name, N(it.Picked), N(it.Sold), N(it.Thrown), small, Theme.Text, it.Picked > 0 ? Theme.Green : Theme.Faint, it.Sold > 0 ? Theme.GoldLight : Theme.Faint, it.Thrown > 0 ? Theme.Red : Theme.Faint);
        }
        if (items.Count > fit)
        {
            // Where in the list (a thin bar on the right).
            float trackH = fit * rowH, barH = Math.Max(14 * s, trackH * fit / items.Count), barY = listTop + (trackH - barH) * _scroll / Math.Max(1, items.Count - fit);
            using var bar = new SolidBrush(Theme.BorderStrong);
            g.FillRectangle(bar, area.Right - 5 * s, barY, 2.5f * s, barH);
        }
    }

    /// <summary>A click there opens the item's card (<see cref="ItemCard"/>).</summary>
    private void CardClick(RectangleF area, string item) => _clicks.Add((area, () => ItemCard.Open(item, onTop: FindForm()?.TopMost == true)));

    /// <summary>
    /// GÜNLÜK as in the game's chat: the older lines above, the newest at the bottom (the user: "eski mesajlar üstte
    /// kalsın yeni mesajlar alta gelsin"), each with its time, coloured tag and whole sentence over as many rows as it
    /// needs. Only whole lines are drawn, inside the card (they were drawn over the panel's edge: "günlük panelden
    /// taşıyor"); the wheel goes back and forth.
    /// </summary>
    private void DrawLog(Graphics g, RectangleF area, Font tiny)
    {
        float s = S;
        // Which lines, at a click: all, the important, the sales (the farm's), the warnings and deaths.
        if (ImportantLog != null)
        {
            var views = LogViews.Select((name, id) => (name, id)).Where(v => v.id != LogSales || _info.Market == null).ToList();
            float bar = DrawViews(g, area, views, _logView, tiny, id => { _logView = id; _logBack = 0; });
            area = RectangleF.FromLTRB(area.Left, area.Top + bar + 6 * s, area.Right, area.Bottom);
        }
        Card(g, area);
        using var text = PanelFont(8.75f);
        if (_lines.Count == 0)
        {
            TextRenderer.DrawText(g, _logView != LogAll ? "Bu bölümde henüz bir olay yok." : "Henüz günlükte bir şey yok.", text, Rectangle.Round(area), Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        float x = area.X + 8 * s, w = area.Width - 16 * s;
        float timeW = TextRenderer.MeasureText("00:00", tiny).Width + 4 * s, tagW = 52 * s;
        float textX = x + timeW + tagW;
        int textW = (int)(x + w - textX - 6 * s);
        // GDI text ignores the Graphics clip unless told: kept inside the card.
        const TextFormatFlags Keep = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix;
        var wrap = Keep | TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
        var one = Keep | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        float top = area.Y + 5 * s, bottom = area.Bottom - 5 * s;
        float Height(Line l)
        {
            var key = (l.Text, textW);
            if (!_logHeights.TryGetValue(key, out float h))
            {
                if (_logHeights.Count > 2000)
                    _logHeights.Clear();
                _logHeights[key] = h = Math.Max(17 * s, TextRenderer.MeasureText(g, l.Text, text, new Size(textW, int.MaxValue), wrap).Height) + 7 * s;
            }
            return h;
        }
        var heights = _lines.Select(Height).ToList();
        bool paged = heights.Sum() > bottom - top;
        IReadOnlyList<Line> parts = _lines;
        if (paged)
        {
            bottom -= 24 * s;
            float room = bottom - top;
            if (heights.Any(h => h > room))
            {
                parts = _lines.SelectMany(line => SplitLogText(line.Text,
                    part => Height(line with { Text = part }) <= room)
                    .Select(part => line with { Text = part })).ToList();
                heights = parts.Select(Height).ToList();
            }
        }
        if (_logBack > 0 && _logParts.Count > 0 && parts.Count > 0 && _logParts[^1] != parts[^1])
        {
            for (int i = parts.Count - 1; i >= 0; i--)
                if (parts[i] == _logParts[^1]) { _logBack += parts.Count - 1 - i; break; }
        }
        _logParts = parts;
        (int first, int last, _logBack) = LogPage(heights, bottom - top, _logBack);
        var state = g.Save();
        g.SetClip(RectangleF.FromLTRB(area.Left + 1, area.Top + 1, area.Right - 1, bottom));
        float y = top;
        for (int i = first; i <= last; i++)
        {
            var l = parts[i];
            float h = heights[i];
            var color = l.Tone == Tone.Neutral ? Theme.Faint : Tones.Of(l.Tone);
            if (l.Tone != Tone.Neutral)
                using (var path = Theme.RoundRect(new RectangleF(area.X + 4 * s, y + 1 * s, area.Width - 8 * s, h - 2 * s), 6 * s))
                using (var tint = new SolidBrush(Color.FromArgb(20, color)))
                    g.FillPath(tint, path);
            else if (i != first)
                using (var sep = new Pen(Color.FromArgb(60, Theme.Border)))
                    g.DrawLine(sep, x, y, x + w, y);
            float ly = y + 3.5f * s;
            TextRenderer.DrawText(g, l.At.ToString("HH:mm"), tiny, Rectangle.Round(new RectangleF(x, ly, timeW, 17 * s)), Theme.Faint, one);
            var tag = new RectangleF(x + timeW, ly + 1.5f * s, tagW - 6 * s, 14 * s);
            using (var path = Theme.RoundRect(tag, tag.Height / 2))
            using (var fill = new SolidBrush(Color.FromArgb(44, color)))
                g.FillPath(fill, path);
            TextRenderer.DrawText(g, l.Tag, tiny, Rectangle.Round(tag), color, one | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, l.Text, text, new Rectangle((int)textX, (int)(ly + 0.5f * s), textW, (int)(h - 4 * s)),
                l.Tone == Tone.Neutral ? Theme.Muted : Theme.Text, wrap);
            y += h;
        }
        g.Restore(state);
        // Gone back in the log: where (a thin bar), and how to come back.
        if (_logBack > 0)
        {
            float trackH = area.Height - 16 * s, barH = Math.Max(14 * s, trackH / Math.Max(1, parts.Count / 8f));
            float barY = area.Y + 8 * s + (trackH - barH) * (1 - (float)_logBack / Math.Max(1, parts.Count - 1));
            using (var bar = new SolidBrush(Theme.BorderStrong))
                g.FillRectangle(bar, area.Right - 5 * s, barY, 2.5f * s, barH);

        }
        if (paged)
        {
            int newer = last + 1;
            float used = 0;
            while (newer < heights.Count && (used + heights[newer] <= bottom - top || newer == last + 1))
                used += heights[newer++];
            DrawPager(g, new RectangleF(area.X, area.Bottom - 24 * s, area.Width, 24 * s), tiny,
                Math.Max(0, heights.Count - first), Math.Max(0, heights.Count - newer), _logBack > 0 ? "en yeniye dön ↓" : $"{first + 1}–{last + 1} / {heights.Count}");
            if (_logBack > 0)
                _clicks.Add((new RectangleF(area.X + 60 * s, area.Bottom - 24 * s, area.Width - 120 * s, 24 * s), () => _logBack = 0));
        }
    }

}
