using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// "PARDUS Merkez" (the user 2026-12-25: "pardus botun kendisini açmadan … tüm günlüklerini tüm işlemleri o ana panelden"): one
/// window for every bot on the computer that keeps their logs. The bots with their screens and buttons, the logs, the market,
/// Analiz: the windows PARDUS already has, as pages. Opened with "PARDUS.exe --merkez" no game is looked for here and no bot
/// plays (<see cref="MainForm.CenterOnly"/>), only the watching, Telegram, the pool and the updates go on.
/// </summary>
internal sealed class CenterForm : Form
{
    public const string Arg = "--merkez";
    internal enum Page { Home, Bots, Talks, Logs, Market, Insight, Plans, Settings }

    /// <param name="Order">A bot told something ("dur", "basla", "ekran"…): what it answered.</param>
    /// <param name="Market">The market window made anew, to be shown in here.</param>
    /// <param name="Junk">Whether an item is junk on the market.</param>
    /// <param name="OpenBot">This computer plays too: the bot's own window.</param>
    internal sealed record Links(Func<string, string, Task<(string Text, byte[]? Picture)>> Order, Func<MarketForm> Market, Func<string, bool> Junk, Action OpenBot, Action<string> Log)
    {
        /// <summary>The settings pages to show in here; null: the bot's own window has them open (<see cref="OwnSettings"/> shows it).</summary>
        public Func<CenterSettings.Source?> Settings { get; init; } = () => null;
        public Action OwnSettings { get; init; } = () => { };
        /// <summary>What was written in the box (or a button's command: true) done; each answer comes back.</summary>
        public Func<string, bool, Action<AskReply>, Task> Ask { get; init; } = (_, _, _) => Task.CompletedTask;
        /// <summary>The virtual machines on this computer; null: it has none.</summary>
        public MachineCare? Machines { get; init; }
    }

    private readonly Links _links;
    private readonly string _folder;
    private readonly RailPanel _rail;
    private readonly NavButton[] _nav;
    private readonly ProButton _openBot;
    private readonly Panel _stage;
    private readonly HomePage _home;
    private readonly BotsPage _bots;
    private readonly TalksPage _talks;
    private readonly PlansPage _plans;
    private CenterSettings? _settings;
    private int _unread;
    private readonly Dictionary<Page, Form> _forms = [];
    private Page _page = Page.Home;

    internal CenterForm(Links links, bool alone, string? folder = null)
    {
        _links = links;
        _folder = folder ?? AllLogs.HostFolder;
        Directory.CreateDirectory(_folder);
        Text = "PARDUS Merkez";
        AppIcon.Use(this);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        KeyPreview = true;
        DoubleBuffered = true;
        var screen = Screen.PrimaryScreen?.WorkingArea.Size ?? new Size(1600, 900);
        MinimumSize = new Size(Math.Min(P(980), screen.Width), Math.Min(P(600), screen.Height));
        ClientSize = new Size(Math.Min(P(1560), screen.Width - 40), Math.Min(P(940), screen.Height - 60));

        _rail = new RailPanel { BackColor = Theme.Rail };
        Controls.Add(_rail);
        (string Name, string Icon)[] pages = [("Bugün", "spark"), ("Botlar", "grid"), ("Mesajlar", "chat"), ("Günlükler", "list"), ("Pazar", "cart"), ("Analiz", "trend"), ("Planlar", "clock"), ("Ayarlar", "cog")];
        _nav = [.. pages.Select((p, i) =>
        {
            var button = new NavButton { Text = p.Name, Icon = p.Icon, Selected = i == 0, Font = new Font("Segoe UI", 10f) };
            button.Click += (_, _) => Go((Page)i);
            _rail.Controls.Add(button);
            return button;
        })];
        _openBot = new ProButton { Text = "Botu aç", Icon = "play", Kind = ButtonKind.Ghost, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Visible = alone };
        _openBot.Click += (_, _) => { _openBot.Visible = false; _links.OpenBot(); };
        new ProTip { InitialDelay = 400 }.SetToolTip(_openBot, "Bu bilgisayarda da oyun oynatmak için botun kendi penceresini açar");
        _rail.Controls.Add(_openBot);

        _stage = new Panel { BackColor = Theme.Background };
        Controls.Add(_stage);
        string? plans = _folder == AllLogs.HostFolder ? null : Path.Combine(_folder, "planlar.json");
        _home = new HomePage(_folder, links, plans) { Dock = DockStyle.Fill };
        _stage.Controls.Add(_home);
        _bots = new BotsPage(_folder, links, ShowLog) { Dock = DockStyle.Fill, Visible = false };
        _stage.Controls.Add(_bots);
        _talks = new TalksPage(_folder, links, Unread) { Dock = DockStyle.Fill, Visible = false };
        _stage.Controls.Add(_talks);
        _plans = new PlansPage(_folder, links, plans) { Dock = DockStyle.Fill, Visible = false };
        _stage.Controls.Add(_plans);

        Load += (_, _) => { Fx.Polish(this); Arrange(); _talks.Begin(); _home.Focus(false); };
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => BeginInvoke(Arrange);
        KeyDown += (_, e) =>
        {
            if (e is { Control: true, KeyCode: Keys.K })
            {
                Go(Page.Home);
                _home.Focus(true);
            }
            else if (e is { Control: true, KeyCode: >= Keys.D1 and <= Keys.D8 })
                Go((Page)(e.KeyCode - Keys.D1));
            else
                return;
            e.SuppressKeyPress = e.Handled = true;
        };
        FormClosing += (_, _) =>
        {
            _settings?.Release();
            // Each closes its own timers; a page thrown away with this window wouldn't.
            foreach (var form in _forms.Values)
                form.Close();
        };
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private void Arrange()
    {
        if (ClientSize.Width < 100 || ClientSize.Height < 100 || _nav == null)
            return;
        // A narrow window: the pages' signs only.
        bool slim = ClientSize.Width < P(1180);
        int rail = slim ? P(64) : P(182), pad = P(10), row = P(42);
        _rail.Slim = slim;
        _rail.SetBounds(0, 0, rail, ClientSize.Height);
        for (int i = 0; i < _nav.Length; i++)
        {
            _nav[i].SetBounds(pad, P(76) + i * (row + P(4)), rail - 2 * pad, row);
            string text = slim ? "" : Names[i];
            if (_nav[i].Text != text)
                _nav[i].Text = text;
        }
        _openBot.Text = slim ? "" : "Botu aç";
        _openBot.SetBounds(pad, ClientSize.Height - P(36) - P(40), rail - 2 * pad, P(38));
        _stage.SetBounds(rail, 0, ClientSize.Width - rail, ClientSize.Height);
        _rail.Invalidate();
    }

    private static readonly string[] Names = ["Bugün", "Botlar", "Mesajlar", "Günlükler", "Pazar", "Analiz", "Planlar", "Ayarlar"];

    /// <summary>So many people wrote something not read yet: beside the page's name and in the window's title (the taskbar).</summary>
    private void Unread(int people)
    {
        if (_unread == people)
            return;
        // Somebody new while the window isn't looked at: its button in the taskbar lights up.
        if (people > _unread && ActiveForm != this && IsHandleCreated)
            Native.Win32.Flash(Handle);
        _unread = people;
        _nav[(int)Page.Talks].Badge = people == 0 ? "" : people.ToString();
        Text = people == 0 ? "PARDUS Merkez" : $"({people}) PARDUS Merkez";
    }

    /// <summary>The settings pages go back to the bot's own window (it opens now).</summary>
    internal void GiveSettingsBack()
    {
        if (_page == Page.Settings)
            Go(Page.Bots);
        _settings?.Dispose();
        _settings = null;
    }

    internal Page Now => _page;

    /// <summary>A page shown; its window made the first time.</summary>
    internal Form? Go(Page page)
    {
        if (page == Page.Settings && _settings == null)
        {
            if (_links.Settings() is not { } source)
            {
                _links.OwnSettings();
                return null;
            }
            _settings = new CenterSettings(source) { Dock = DockStyle.Fill, Visible = false };
            _stage.Controls.Add(_settings);
        }
        _page = page;
        for (int i = 0; i < _nav.Length; i++)
            _nav[i].Selected = i == (int)page;
        Form? form = null;
        if (page is Page.Logs or Page.Market or Page.Insight && (!_forms.TryGetValue(page, out form) || form.IsDisposed))
        {
            form = page switch
            {
                Page.Logs => new AllLogsForm(_folder == AllLogs.HostFolder ? null : _folder),
                Page.Market => _links.Market(),
                _ => new InsightForm(_folder, _links.Junk),
            };
            _forms[page] = form;
            form.TopLevel = false;
            form.FormBorderStyle = FormBorderStyle.None;
            form.Dock = DockStyle.Fill;
            _stage.Controls.Add(form);
            form.Show();
            // As a window it asks for a least size and sets its own place: here it is as big as the page.
            form.MinimumSize = Size.Empty;
            _stage.PerformLayout();
        }
        foreach (var (at, other) in _forms)
            if (at != page && !other.IsDisposed)
                other.Hide();
        _home.Visible = page == Page.Home;
        _bots.Visible = page == Page.Bots;
        _talks.Visible = page == Page.Talks;
        _plans.Visible = page == Page.Plans;
        if (_settings != null)
        {
            _settings.Visible = page == Page.Settings;
            if (page == Page.Settings)
                _settings.Take();
            else
                _settings.Release();
        }
        if (form != null)
        {
            form.Show();
            form.BringToFront();
        }
        return form;
    }

    /// <summary>One bot's log fills the logs' page.</summary>
    private void ShowLog(string bot) => (Go(Page.Logs) as AllLogsForm)?.Only(bot);

    /// <summary>In front, whatever it was.</summary>
    internal void Front()
    {
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
        Native.Win32.SetForegroundWindow(Handle);
    }

    /// <summary>For a trial's pictures.</summary>
    internal BotsPage BotsView => _bots;
    internal HomePage HomeView => _home;

    private sealed class RailPanel : Panel
    {
        public bool Slim { get; set; }

        public RailPanel() => SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = DeviceDpi / 96f;
            int side = (int)(34 * k), x = Slim ? (Width - side) / 2 : (int)(16 * k), y = (int)(18 * k);
            Mark.Draw(g, new RectangleF(x, y, side, side));
            using var name = new Font("Segoe UI", 12f, FontStyle.Bold);
            using var small = new Font("Segoe UI", 8.25f);
            if (!Slim)
            {
                Cells.Line(g, "PARDUS", name, new Rectangle(x + side + (int)(10 * k), y - (int)(2 * k), Width - x - side - (int)(12 * k), (int)(22 * k)), Theme.Text);
                Cells.Line(g, "Merkez", small, new Rectangle(x + side + (int)(11 * k), y + (int)(19 * k), Width - x - side - (int)(12 * k), (int)(16 * k)), Theme.GoldLight);
            }
            TextRenderer.DrawText(g, "v" + BuildInfo.Version, small, new Rectangle(0, Height - (int)(30 * k), Width, (int)(20 * k)), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using var line = new Pen(Theme.Border);
            g.DrawLine(line, Width - 1, 0, Width - 1, Height);
        }
    }
}
