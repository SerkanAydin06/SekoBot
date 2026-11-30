using System.Drawing.Drawing2D;
using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>What the small bar shows (filled by the main window).</summary>
/// <param name="GameWindow">The game window the bot plays (0 when none): the bar is tied to it.</param>
/// <param name="HpPotions">HP and MP potions left in the bag (the ones on the potion keys), when known.</param>
internal sealed record MiniInfo(string Name, string Status, Color StatusColor, double? Hp, double? Mp, string ExpRate, string Mobs,
    bool Running, Rectangle? Game, nint GameWindow = 0, int? HpPotions = null, int? MpPotions = null, bool Attack = true, string? Market = null,
    string Exp10 = "", string Elapsed = "", IReadOnlyList<(string Name, int Picked, int Thrown, int Sold)>? Items = null, int Level = 0,
    string Place = "", double? ExpPercent = null, string ToLevel = "", string ExpLeft = "", string Exp10Average = "", EventCard? Events = null,
    IReadOnlyList<(string Caption, string Value)>? WorkChips = null, MarketBoard? Board = null);

/// <summary>
/// The bot made small: one bar (420×84) under its own game window, so many bots fit on one screen
/// next to their games. It shows the character, what the bot is doing, HP/MP and experience per
/// hour and the potions left, with start, stop and "big again" buttons. It is tied to its game
/// window (owned by it): it comes to the front with the game, goes when the game is minimized and
/// moves with it at once; it never takes the focus from the game. Double click (or ⤢): the full window again.
/// </summary>
internal sealed class MiniBar : Form
{
    /// <summary>One slim row (34 high): 6 games 480 high fit a 1920×1032 screen with a bar under each — the game's
    /// screens are cut off below 480 (seen: the bag's bottom out of the window, the bot clicking beside the items).</summary>
    public const int LogicalWidth = 420, LogicalHeight = 34;

    private readonly Func<MiniInfo> _read;
    private readonly Action _start, _stop, _big, _arrange, _attack, _close, _fill;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 300 };
    private MiniInfo _info = new("", "", Theme.Muted, null, null, "—", "—", false, null);
    private int _hover = -1;
    private readonly ToolTip _tip = new();

    // ── This run's items: the bar grows upwards to list them (the same window, no new one) ──
    private bool _itemsOpen;
    private int _itemsScroll;
    /// <summary>Rows of the item list shown at once (more: the mouse wheel scrolls).</summary>
    private const int ItemRows = 8;
    private const int ItemRowHeight = 17, ItemsHeader = 24;
    /// <summary>How much taller the bar is with the list open (96-dpi units).</summary>
    private const int ItemsLogicalHeight = ItemsHeader + ItemRows * ItemRowHeight + 20;
    /// <summary>The list's height now (pixels): 0 when closed. The bar itself is drawn under it.</summary>
    private int Top => _itemsOpen ? (int)(ItemsLogicalHeight * S) : 0;

    /// <summary>Changes the channel now (the bot running).</summary>
    public Action? ChangeChannel { get; set; }

    public MiniBar(Func<MiniInfo> read, Action start, Action stop, Action big, Action arrange, Action attack, Action close, Action fill)
    {
        _fill = fill;
        _close = close;
        _attack = attack;
        _read = read;
        _start = start;
        _stop = stop;
        _big = big;
        _arrange = arrange;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Background;
        ClientSize = new Size(LogicalWidth, LogicalHeight);
        DoubleBuffered = true;
        Text = "PARDUS";
        AppIcon.Use(this);
        // The menu opens and closes with a click (the user: not by the mouse coming over it).
        _timer.Tick += (_, _) => Pull(true);
        FormClosed += (_, _) =>
        {
            _timer.Dispose();
            Tie(0);
        };
    }

    /// <summary>The bar's height on the screen (pixels) at <paramref name="dpi"/>.</summary>
    public static int HeightAt(int dpi) => (int)Math.Ceiling(LogicalHeight * dpi / 96.0);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x00000080;   // WS_EX_NOACTIVATE: clicks don't take the focus from the game; WS_EX_TOOLWINDOW: not in Alt+Tab
            return p;
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            Pull(true);
            _timer.Start();
        }
        else
            _timer.Stop();
    }

    private nint _tiedTo, _hook;
    private Win32.WinEventProc? _onMove;

    /// <summary>Ties the bar to the game window: owned by it (above it, hidden with it), told at once when it moves.</summary>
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
        // Tied: above its game only (not above every other program); alone: on top so it can be seen.
        TopMost = game == 0;
        if (game == 0)
            return;
        Win32.GetWindowThreadProcessId(game, out uint pid);
        _onMove = (_, _, hwnd, idObject, _, _, _) =>
        {
            if (hwnd == _tiedTo && idObject == 0 && Visible)
                Pull(true);
        };
        _hook = Win32.SetWinEventHook(Win32.EVENT_OBJECT_LOCATIONCHANGE, Win32.EVENT_OBJECT_LOCATIONCHANGE, 0, _onMove, pid, 0, Win32.WINEVENT_OUTOFCONTEXT);
    }

    private void Pull(bool place)
    {
        _info = _read();
        Tie(_info.GameWindow);
        if (place)
        {
            // Exactly as wide as its game (the band under it is the bar's), so it never reaches over the next one.
            // The game minimized: the bar went with it (Windows hides what a window owns); nothing to place.
            if (_info.GameWindow != 0 && _info.Game is not { IsEmpty: false })
            {
                Invalidate();
                return;
            }
            int width = _info.Game is { IsEmpty: false } g
                ? Math.Clamp(g.Width, (int)(MinWidth * S), (int)(MaxWidth * S))
                : (int)(LogicalWidth * S);
            if (Width != width)
                Width = width;
            int height = HeightAt(DeviceDpi) + Top;
            if (Height != height)
                Height = height;
            var barSize = new Size(Width, HeightAt(DeviceDpi));
            var at = _info.Game is { IsEmpty: false } game
                ? WindowLayout.BarPlace(game, barSize, Screen.FromRectangle(game).WorkingArea)
                : Stacked();
            // The list opens above the bar: the bar row stays where it was.
            at.Y = Math.Max(Screen.FromPoint(at).WorkingArea.Top, at.Y - Top);
            if (Location != at)
                Location = at;
        }
        Invalidate();
    }

    /// <summary>No game yet: bottom right of the screen, one above the other by bot number.</summary>
    private Point Stacked()
    {
        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        return new Point(work.Right - Width - 8, work.Bottom - Height * Instance.Number - 8);
    }

    private float S => DeviceDpi / 96f;
    /// <summary>The bar's width now, in 96-dpi units.</summary>
    private float W => ClientSize.Width / S;
    private const int MaxWidth = 10000; // as wide as its game, also a game made big (the user: the bar stayed short under it)
    /// <summary>Narrowest the bar gets (small games in a big grid): still everything readable.</summary>
    private const int MinWidth = 440;

    /// <summary>Four buttons with words (the user: icons alone were hard to tell apart): start / pause, stop,
    /// this run's items, the menu with the rest.</summary>
    private const int StartButton = 0, ItemsButton = 2, FillButton = 3, ArrangeButton = 4, MenuButton = 5;
    private static int ButtonWidth(int kind) => kind switch { StartButton => 72, ItemsButton => 68, FillButton => 60, ArrangeButton => 46, _ => 60 };
    private const int ButtonGap = 4;
    /// <summary>The buttons shown: start (stop while running), this run's items (not for a market bot), the game
    /// big, arrange, the menu.</summary>
    private int[] Kinds => _info.Market != null && !_info.Market.StartsWith("🎣", StringComparison.Ordinal)
        ? [StartButton, FillButton, ArrangeButton, MenuButton]
        : [StartButton, ItemsButton, FillButton, ArrangeButton, MenuButton];
    private int ButtonsWidth => Kinds.Sum(ButtonWidth) + ButtonGap * (Kinds.Length - 1) + 6;
    /// <summary>A button by its kind, in the bar's own coordinates (under the item list).</summary>
    private Rectangle Button(int kind)
    {
        int x = (int)W - ButtonsWidth;
        foreach (int k in Kinds)
        {
            if (k == kind)
                return new((int)(x * S), (int)(4 * S), (int)(ButtonWidth(k) * S), (int)(26 * S));
            x += ButtonWidth(k) + ButtonGap;
        }
        return Rectangle.Empty;
    }

    private MiniMenu? _panel;
    private DateTime _panelClosedAt = DateTime.MinValue;
    private bool MenuOpen => _panel is { IsDisposed: false, Visible: true };

    /// <summary>The menu panel above the bar (a click on its button or a right click opens it; a click elsewhere closes it).</summary>
    private void OpenMenu(Point? near = null)
    {
        if (MenuOpen)
            return;
        _info = _read();
        var at = near ?? PointToScreen(new Point(Button(MenuButton).Right, Button(MenuButton).Top + Top));
        _panel = new MiniMenu(_info, Groups(), RectangleToScreen(new Rectangle(0, Top, Width, Height - Top)), at);
        _panel.FormClosed += (_, _) => { _panelClosedAt = DateTime.Now; _panel = null; Invalidate(); };
        _panel.Show(this);
        Invalidate();
    }

    /// <summary>The game fills most of its screen (made big with "Büyüt").</summary>
    private static bool GameIsBig(MiniInfo info) =>
        info.Game is Rectangle game && game.Height > 0 && game.Height >= Screen.FromRectangle(game).WorkingArea.Height * 0.7;

    /// <summary>The panel's buttons, written for what this bot does now (its own action first).</summary>
    private List<MiniMenu.Group> Groups()
    {
        Action Then(Action act) => () => { act(); Pull(false); };
        bool fishing = _info.Market?.StartsWith("🎣", StringComparison.Ordinal) == true;
        bool market = _info.Market != null && !fishing;
        var bot = new List<MiniMenu.Item>();
        if (_info.Running)
        {
            bot.Add(new("pause", "Duraklat", Then(_start)));
            bot.Add(new("stop", "Durdur", Then(_stop), ButtonKind.Danger));
            if (ChangeChannel != null && _info.Market == null)
                bot.Add(new("swap", "Kanal değiştir", Then(ChangeChannel)));
        }
        else
            bot.Add(new(fishing ? "fish" : market ? "refresh" : "play", fishing ? "Balık tut" : market ? "Takibi başlat" : "Başlat", Then(_start), ButtonKind.Gold));
        if (market)
            bot.Add(new("expand", "Pazar penceresi", Then(_attack)));
        else if (!fishing)
            bot.Add(_info.Attack ? new("bag", "Sadece topla", Then(_attack)) : new("sword", "Saldırıyı aç", Then(_attack), ButtonKind.Amber));
        if (!market)
            bot.Add(new("list", _itemsOpen ? "Eşyaları kapat" : "Bu tur eşyalar", () => { _itemsOpen = !_itemsOpen; _itemsScroll = 0; Pull(true); }));

        var window = new List<MiniMenu.Item>
        {
            new(GameIsBig(_info) ? "layers" : "expand", GameIsBig(_info) ? "Oyunu küçült" : "Oyunu büyüt", Then(_fill)),
            new("grid", "Hepsini diz", Then(_arrange)),
            new("layers", "PARDUS panelini aç", Then(_big), ButtonKind.Ghost, Wide: true),
        };

        // Every PARDUS at once (the same lines as the big window's menu).
        var all = WindowLayout.AllMenu();
        var every = new List<MiniMenu.Item>();
        string[] icons = ["play", "pause", "stop", "refresh"];
        string[] names = ["Hepsini başlat", "Hepsini duraklat", "Hepsini durdur", "Hepsini güncelle"];
        int k = 0;
        foreach (var item in all.Items.OfType<ToolStripMenuItem>())
        {
            string text = item.Text ?? "";
            int i = 0;
            while (i < text.Length && !char.IsLetter(text[i]))
                i++;
            text = text[i..].Replace(" (kaldığı yerden devam)", "");
            var menuItem = item;
            // Short words (the group's title says "every PARDUS"); the menu's own text when there are more lines.
            every.Add(new(icons[Math.Min(k, icons.Length - 1)], k < names.Length ? names[k] : text, () => menuItem.PerformClick()));
            k++;
        }
        var groups = new List<MiniMenu.Group>
        {
            new("BU BOT", bot),
            new("PENCERE", window),
            new("BÜTÜN PARDUS'LAR", every),
            new("", [new("x", "Bu PARDUS'u kapat", _close, ButtonKind.Quiet, Wide: true)]),
        };
        return groups;
    }

    /// <summary>The bar's tone: green running, amber busy elsewhere / paused, red trouble, grey stopped.</summary>
    private static Tone ToneOf(MiniInfo info)
    {
        var tone = Tones.From(info.StatusColor);
        if (tone == Tone.Red)
            return Tone.Red;
        if (!info.Running)
            return tone == Tone.Amber ? Tone.Amber : Tone.Neutral;
        return tone == Tone.Amber ? Tone.Amber : Tone.Green;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        float s = S;
        var info = _info;
        var tone = ToneOf(info);
        var toneColor = tone == Tone.Neutral ? Theme.Faint : Tones.Of(tone);
        g.Clear(Theme.Background);
        // The border in the bar's tone (red / amber stand out; green and grey stay quiet).
        using (var border = new Pen(tone is Tone.Red or Tone.Amber ? Tones.Soft(toneColor, 170) : Theme.BorderStrong))
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        if (_itemsOpen)
        {
            DrawItems(g, s, info);
            g.TranslateTransform(0, Top);
        }

        // Row 1: the mark, the status dot, the name, level and server, the time at the right.
        // Row 2: what it is doing (in its tone), the potions and the experience per hour at the right.
        // Under them: HP and MP as two thin lines.
        using var nameFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        using var small = new Font("Segoe UI", 7.5f);
        using var smallBold = new Font("Segoe UI", 7.5f, FontStyle.Bold);
        const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        const TextFormatFlags Right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.NoPrefix;
        Mark.Paint(g, new RectangleF(7 * s, 6 * s, 22 * s, 22 * s));
        float textX = 36;
        float textW = W - ButtonsWidth - textX - 8;
        var nameRow = new Rectangle((int)(textX * s), (int)(1 * s), (int)(textW * s), (int)(16 * s));
        string tail = info.Elapsed.Length > 0 ? info.Elapsed : "";
        if (tail.Length > 0)
        {
            TextRenderer.DrawText(g, tail, smallBold, nameRow, info.Running ? Theme.Text : Theme.Muted, Right);
            nameRow.Width -= TextRenderer.MeasureText(tail, smallBold).Width + (int)(6 * s);
        }
        // The experience per hour beside the time (the user: always in sight).
        string expRate = info.Market == null && info.ExpRate is { Length: > 0 } er && er != "—" ? er + "/sa" : "";
        if (expRate.Length > 0)
        {
            TextRenderer.DrawText(g, expRate, smallBold, nameRow, Theme.GoldLight, Right);
            nameRow.Width -= TextRenderer.MeasureText(expRate, smallBold).Width + (int)(6 * s);
        }
        // The status dot (with a soft ring).
        float d = 6 * s, cx = nameRow.X + d / 2 + 1, cy = nameRow.Y + nameRow.Height / 2f;
        using (var halo = new SolidBrush(Tones.Soft(toneColor, 60)))
            g.FillEllipse(halo, cx - d, cy - d, d * 2, d * 2);
        using (var dot = new SolidBrush(toneColor))
            g.FillEllipse(dot, cx - d / 2, cy - d / 2, d, d);
        nameRow.X += (int)(d + 7 * s);
        nameRow.Width -= (int)(d + 7 * s);
        // Every bar shows its PARDUS's number (the 1st too), so they can be told apart.
        string name = $"{Instance.Number} · " + (info.Name.Length > 0 ? info.Name : "PARDUS");
        TextRenderer.DrawText(g, name, nameFont, nameRow, Theme.Text, Left);
        int nameW = TextRenderer.MeasureText(name, nameFont, Size.Empty, TextFormatFlags.NoPrefix).Width;
        string meta = string.Join(" · ", new[] { info.Level > 0 ? $"Sv {info.Level}" : "", info.Place }.Where(x => x.Length > 0));
        if (meta.Length > 0 && nameW + 8 * s < nameRow.Width)
            TextRenderer.DrawText(g, meta, small, nameRow with { X = nameRow.X + nameW + (int)(2 * s), Width = nameRow.Width - nameW - (int)(2 * s) }, Theme.Faint, Left);

        bool market = info.Market != null;
        string status = market ? info.Market! : info.Attack ? info.Status : "✋ Sadece eşya · " + info.Status;
        var statusRow = new Rectangle((int)(textX * s), (int)(16 * s), (int)(textW * s), (int)(13 * s));
        if (!market)
        {
            // Potions left and the experience per hour, always in sight (the user: both matter).
            string Count(int? n) => n is int c ? c.ToString("N0") : "—";
            bool low = info.HpPotions is < 20 || info.MpPotions is < 10;
            string pots = $"HP {Count(info.HpPotions)} · MP {Count(info.MpPotions)}";
            TextRenderer.DrawText(g, pots, small, statusRow, low ? Theme.Red : Theme.Muted, Right);
            statusRow.Width -= TextRenderer.MeasureText(pots, small).Width + (int)(8 * s);
        }
        TextRenderer.DrawText(g, status, small, statusRow, market ? Theme.Text : tone == Tone.Neutral ? Theme.Muted : toneColor, Left);
        if (!market)
        {
            // HP and MP: two thin rounded lines under the text, red / blue (darker when few potions are left).
            float barW = textW / 2 - 3;
            bool low = info.HpPotions is < 20 || info.MpPotions is < 10;
            void Line(double? v, Color c, float x)
            {
                var track = new RectangleF(x * s, 30 * s, barW * s, 2.5f * s);
                using (var back = new SolidBrush(Theme.Inset))
                    g.FillRectangle(back, track);
                if (v is double f && f > 0)
                    using (var front = new SolidBrush(c))
                        g.FillRectangle(front, track with { Width = track.Width * (float)Math.Clamp(f, 0, 1) });
            }
            Line(info.Hp, low ? ControlPaint.Dark(Theme.Red) : Theme.Red, textX);
            Line(info.Mp, Theme.Blue, textX + barW + 6);
        }
        DrawButtons(g, s, info);
    }

    /// <summary>This run's items (picked up, thrown away / sold), above the bar.</summary>
    private void DrawItems(Graphics g, float s, MiniInfo info)
    {
        var rows = (info.Items ?? []).OrderByDescending(r => r.Picked).ThenBy(r => r.Name).ToList();
        _itemsScroll = Math.Clamp(_itemsScroll, 0, Math.Max(0, rows.Count - ItemRows));
        using var head = new Font("Segoe UI", 8f, FontStyle.Bold);
        using var font = new Font("Segoe UI", 8.5f);
        float right = W - 12, soldW = 52, thrownW = 52, pickedW = 52;
        var header = new Rectangle((int)(14 * s), (int)(4 * s), (int)((W - 28) * s), (int)(ItemsHeader * s - 6 * s));
        string title = rows.Count == 0 ? "BU TUR EŞYALAR · bot başlayınca dolar" : $"BU TUR EŞYALAR · {rows.Count} çeşit, {rows.Sum(r => r.Picked):N0} alındı";
        TextRenderer.DrawText(g, title, head, header, Theme.GoldLight, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, "Alınan", head, new Rectangle((int)((right - soldW - thrownW - pickedW) * s), header.Y, (int)(pickedW * s), header.Height), Theme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform);
        TextRenderer.DrawText(g, "Atılan", head, new Rectangle((int)((right - soldW - thrownW) * s), header.Y, (int)(thrownW * s), header.Height), Theme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform);
        TextRenderer.DrawText(g, "Satılan", head, new Rectangle((int)((right - soldW) * s), header.Y, (int)(soldW * s), header.Height), Theme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform);
        using (var inset = new SolidBrush(Theme.Inset))
            g.FillRectangle(inset, 10 * s, ItemsHeader * s, (W - 20) * s, ItemRows * ItemRowHeight * s + 2 * s);
        for (int i = 0; i < ItemRows && _itemsScroll + i < rows.Count; i++)
        {
            var (name, picked, thrown, sold) = rows[_itemsScroll + i];
            int y = (int)((ItemsHeader + 1 + i * ItemRowHeight) * s), h = (int)(ItemRowHeight * s);
            TextRenderer.DrawText(g, name, font, new Rectangle((int)(16 * s), y, (int)((right - soldW - thrownW - pickedW - 22) * s), h), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, picked > 0 ? picked.ToString("N0") : "", font, new Rectangle((int)((right - soldW - thrownW - pickedW) * s), y, (int)(pickedW * s), h), Theme.Text,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform);
            TextRenderer.DrawText(g, thrown > 0 ? thrown.ToString("N0") : "", font, new Rectangle((int)((right - soldW - thrownW) * s), y, (int)(thrownW * s), h), Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform);
            TextRenderer.DrawText(g, sold > 0 ? sold.ToString("N0") : "", font, new Rectangle((int)((right - soldW) * s), y, (int)(soldW * s), h), Theme.Green,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
        if (rows.Count > ItemRows)
            TextRenderer.DrawText(g, $"{_itemsScroll + 1}–{Math.Min(rows.Count, _itemsScroll + ItemRows)} / {rows.Count} (tekerlek)", font,
                new Rectangle((int)(14 * s), (int)((ItemsHeader + ItemRows * ItemRowHeight + 3) * s), (int)((W - 28) * s), (int)(15 * s)), Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.PreserveGraphicsTranslateTransform);
        using var line = new Pen(Theme.Border);
        g.DrawLine(line, 4 * s, Top - 1, Width, Top - 1);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!_itemsOpen || e.Y >= Top)
            return;
        _itemsScroll -= Math.Sign(e.Delta) * 3;
        Invalidate();
    }

    private void DrawButtons(Graphics g, float s, MiniInfo info)
    {
        bool fishing = info.Market?.StartsWith("🎣", StringComparison.Ordinal) == true;
        string startText = info.Running ? "■  Durdur" : fishing ? "▶  Balık tut" : info.Market != null ? "▶  Takip" : "▶  Başlat";
        using var font = new Font("Segoe UI", 8f, FontStyle.Bold);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (int kind in Kinds)
        {
            // Start: gold (the main action); stop: red; a list or menu that is open: gold-tinted; the rest quiet.
            bool open = kind == ItemsButton && _itemsOpen || kind == MenuButton && MenuOpen;
            string text = kind switch
            {
                StartButton => startText,
                ItemsButton => "🎒 Eşyalar",
                // Already big (most of its screen): the same button puts it back in its place among the others.
                FillButton => GameIsBig(info) ? "🗗 Küçült" : "⛶ Büyüt",
                ArrangeButton => "⊞ Diz",
                _ => "☰ Menü",
            };
            bool over = _hover == kind;
            Color fill, edge, color;
            if (kind == StartButton && !info.Running)
                (fill, edge, color) = (over ? Theme.PrimaryHover : Theme.Gold, Color.Transparent, Theme.OnGold);
            else if (kind == StartButton)
                (fill, edge, color) = (Tones.Soft(Theme.Red, over ? 60 : 40), Tones.Soft(Theme.Red, 120), Color.FromArgb(255, 141, 152));
            else if (open)
                (fill, edge, color) = (Tones.Soft(Theme.Gold, 40), Tones.Soft(Theme.Gold, 120), Theme.GoldLight);
            else
                (fill, edge, color) = (over ? Theme.SecondaryHover : Theme.Secondary, Theme.BorderStrong, over ? Theme.Text : Color.FromArgb(205, 212, 224));
            var r = Button(kind);
            using var path = Rounded(r, 6 * s);
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
            if (edge.A > 0)
                using (var pen = new Pen(edge))
                    g.DrawPath(pen, path);
            TextRenderer.DrawText(g, text, font, r, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.NoPrefix);
        }
        g.SmoothingMode = SmoothingMode.Default;
    }

    private static GraphicsPath Rounded(Rectangle r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private int HitButton(Point p)
    {
        p.Y -= Top;
        foreach (int kind in Kinds)
            if (Button(kind).Contains(p))
                return kind;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitButton(e.Location);
        if (hit != _hover)
        {
            _hover = hit;
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
            _tip.SetToolTip(this, hit switch
            {
                StartButton => _info.Running ? $"Durdur ({(Instance.IsFirst ? "F11 / " : "")}Ctrl+Shift+{Math.Min(Instance.Number, 9)}); duraklatmak için Menü"
                                             : "Başlat (F10)",
                ItemsButton => _itemsOpen ? "Eşya listesini kapat" : "Bu tur alınan, atılan ve satılan eşyalar (şerit yukarı doğru açılır)",
                FillButton => "Bu oyunu ekrana büyüt (bot altında kalır); tekrar bas: hepsini diz",
                ArrangeButton => "Tüm oyunları ve botları diz",
                MenuButton => "Tüm botlar, saldırı aç / kapat, paneli aç, kapat",
                _ => Details(),
            });
            Invalidate();
        }
    }

    /// <summary>What the slim bar has no room for: HP / MP, potions, experience (the tip on the bar).</summary>
    private string Details()
    {
        var i = _info;
        string Count(int? n) => n is int c ? c.ToString("N0") : "—";
        string Pct(double? v) => v is double f ? $"%{f * 100:0}" : "—";
        var lines = new List<string> { $"{Instance.Number} · {(i.Name.Length > 0 ? i.Name : "PARDUS")}  ·  v{BuildInfo.Version}", i.Status };
        if (i.Market != null)
            lines.Add(i.Market);
        else
        {
            lines.Add($"HP {Pct(i.Hp)} · MP {Pct(i.Mp)}  ·  İksir HP {Count(i.HpPotions)} · MP {Count(i.MpPotions)}");
            lines.Add($"{i.ExpRate} EXP/sa" + (i.Exp10.Length > 0 ? $" · son 10 dk {i.Exp10}" : "") + $" · {i.Mobs} mob");
        }
        lines.Add("Çift tık: PARDUS panelini aç · sağ tık: menü");
        return string.Join("\n", lines);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Right)
        {
            if (MenuOpen)
                _panel!.Close();
            else
                OpenMenu(Cursor.Position);
            return;
        }
        if (e.Button != MouseButtons.Left)
            return;
        switch (HitButton(e.Location))
        {
            case StartButton:
                if (_info.Running)
                    _stop();
                else
                    _start();
                break;
            case ItemsButton:
                _itemsOpen = !_itemsOpen;
                _itemsScroll = 0;
                _hover = -1;
                Pull(true);
                return;
            case FillButton: _fill(); break;
            case ArrangeButton: _arrange(); break;
            case MenuButton:
                // A click with the menu open (it closed on that same click): stays closed.
                // A click with the panel open (it closed on that same click): stays closed.
                if (MenuOpen)
                    _panel!.Close();
                else if (DateTime.Now - _panelClosedAt > TimeSpan.FromMilliseconds(300))
                    OpenMenu();
                return;
        }
        Pull(false);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && HitButton(e.Location) < 0 && e.Y >= Top)
            _big();
    }
}
