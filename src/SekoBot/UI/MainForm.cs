using System.Diagnostics;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Native;
using SekoBot.Recording;
using SekoBot.Update;
using SekoBot.Vision;

namespace SekoBot.UI;

/// <summary>
/// Layout: header (connection) → control bar (Start F10 / Stop F11, one-line status) →
/// live preview + session stats → settings tabs + log.
/// </summary>
internal sealed partial class MainForm : Form
{
    private const int CsDropShadow = 0x00020000;

    private readonly BotProfile _profile = Coloured(ProfileStore.Load());

    /// <summary>Before the first control is made: they take their colours when made.</summary>
    private static BotProfile Coloured(BotProfile profile)
    {
        Accent.Use(profile.AccentColor);
        return profile;
    }

    private readonly Button _gameButton;
    private readonly ProButton _startBot, _stopBot, _attackButton;
    private readonly ContextMenuStrip _gameMenu = new();
    private readonly PreviewControl _preview;
    private readonly Label _connection, _status;
    private readonly Label _statTime, _statMobs, _statRate, _statDeaths, _statPotions, _statExp, _statExpRate, _statLevel, _statYang;
    private readonly Button _scanMobs;
    private readonly LiveChart _liveChart;
    private readonly Meter _hpMeter, _mpMeter, _targetMeter;
    private readonly NavButton[] _tabButtons;
    private readonly Panel[] _tabPages;
    private readonly NavButton _dashButton;
    private readonly Panel _dashboard, _dashBottom;
    private readonly ItemTable _runItems;
    private readonly Label _runItemsInfo;
    private int _runItemsVersion = -1;
    private readonly Panel _settingsCard;
    private readonly Label _pageTitle, _pageInfo, _events, _identity, _inputMode;

    // ── Modes: what this SekoBot does (farm, market, fishing), one tab each at the top ──
    private const int FarmMode = 0, MarketMode = 1, FishingMode = 2, SettingsMode = 3;
    /// <summary>The work page chosen (farm, market, fishing); the Ayarlar page leaves it as it was.</summary>
    private int _mode;
    /// <summary>The Ayarlar page is shown (the settings of every mode: notifications, keys, safety, window, system).</summary>
    private bool _inSettings;
    /// <summary>The Ayarlar page's last page (opened again there).</summary>
    private int _settingsTab = NotifyTab;
    /// <summary>The settings pages in the left menu: the farm's own, and the ones of the Ayarlar page (the user: "farm
    /// sekmesinde sadece farm ile ilgili şeyler olsun").</summary>
    private static readonly int[] FarmTabs = [0, 1, 2, 3, 4, VisionAreaTab, VisionBagTab], GeneralTabs = [NotifyTab, 7, 5, 10, SystemTab];
    private const int NotifyTab = 6, SystemTab = 8, MarketTab = 9, VisionAreaTab = 11, VisionBagTab = 12;
    private readonly Label[] _railCaptions = new Label[3];
    /// <summary>The windows opened from the left menu, under the settings pages.</summary>
    private readonly List<NavButton> _windowButtons = [];
    private readonly NavButton[] _modeButtons;
    private readonly Panel _side;
    // ── The new panel: the card at the top (who, what, how long, start / stop), the numbers, what just happened ──
    private readonly Card _hero, _previewCard;
    private readonly Avatar _avatar;
    private readonly Label _heroName, _timer, _timerNote;
    private readonly StatCard _kExp, _kKills, _kYang, _kPotion, _kLevel;
    private readonly Feed _feed;
    private readonly StatusSummary _summary;
    private readonly IconButton _bigButton;
    private readonly NavButton[] _logFilters;
    private Rectangle _attackInPreview;
    private readonly Panel _marketDash, _fishingDash;
    private readonly PullChart _fChart;
    private readonly Card _mCard;
    private readonly Card _logCard, _itemsCard;
    private Rectangle _dashBottomFarm, _logCardFarm, _logFarm;
    private readonly Label _mState, _fState;
    private readonly MarketStrip _mWatch, _mList;
    private readonly StatCard _fTime, _fCasts, _fPulled, _fHooked, _fMissed;
    private readonly ListBox _fPulls;
    private readonly ProTable _fNoPulls;
    private readonly ProTable _mFinds;
    private readonly Card _mFindsCard;
    private DateTime _marketDashAt;

    /// <summary>Only F10 (start) and F11 (stop at once): the user: "sadece F10 ve F11 olacak".</summary>
    private const string StartKey = "F10", StopKey = "F11";

    /// <summary>When a game process started (to take the oldest free game first).</summary>
    private static DateTime GameStarted(uint processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)processId);
            return process.StartTime;
        }
        // Gone meanwhile, or not ours to look at (another user's / elevated): taken last.
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception
                                       or NotSupportedException)
        {
            return DateTime.MaxValue;
        }
    }
    private static readonly string[] PageInfo =
    [
        "Mobların nasıl kesileceği: menzil ve grupları toplayıp birden kesme.",
        "Hangi moblara gidileceği: seviye, Metin taşları, isimle seçme ya da atlama.",
        "Yerden neyin toplanacağı ve çanta dolunca neyin atılacağı.",
        "Can ve mana iksirleri, ölünce yeniden başlama, becerilerin otomatik kullanımı.",
        "Avlanılan alan: sınırı, en iyi alanı bulma, alanı kaydetme.",
        "Ne zaman durulacağı, molalar ve oyundan atılınca yeniden giriş.",
        "Telegram'a bildirim ve botu Telegram'dan yönetme (/durum, /dur, /yardim…).",
        "Oyunda kullandığın tuşlar. Değiştirmek için kutuya tıkla, sonra yeni tuşa bas.",
        "Analiz (kazanç geçmişi), bilgisayar bilgileri, ayar klasörü, güncelleme ve teknik araçlar.",
        "Pazardaki bütün dükkanları açıp fiyatları toplama, aranan ürünleri bulma (yalnız \"otomatik al\" yazılanlar satın alınır).",
        "Oyun penceresinin yeri ve boyutu; bilgisayar açılınca PARDUS'un kendiliğinden başlaması.",
        "Görüntü modu: farm alanının sınırı (küçük haritadan) ve mob toplama.",
        "Görüntü modu: botun topladığı eşyaların satılması, atılması ya da tutulması.",
    ];
    private readonly LogFeed _log;
    private readonly System.Windows.Forms.Timer _scanTimer, _previewTimer, _statsTimer, _updateTimer;
    private readonly GlobalHotkeys _hotkeys = new();

    private BotEngine? _engine;
    private Bitmap? _frameBitmap;
    private long _frameSequence;
    private bool _autoAttached, _updating, _gameMinimized, _replaying;
    private DateTime _restoreSince = DateTime.MinValue;
    private DateTime _nextRestore;
    private List<WindowInfo> _games = [], _others = [];
    /// <summary>Why the bot last stopped (shown in the status line until it starts again).</summary>
    private string? _stopReason;
    /// <summary>Verified update that arrived while the bot was running.</summary>
    private PreparedUpdate? _pendingUpdate;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= CsDropShadow;
            return cp;
        }
    }

    public MainForm(bool centerOnly = false)
    {
        CenterOnly = centerOnly;
        // Named profiles (2026-12-18): the first start makes "Profil1" from the settings in use; later ones take the profile.
        try
        {
            if (NamedProfiles.Begin(_profile))
                ProfileStore.Save(_profile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trouble.Tell("Profil hazırlanamadı", ex); }
        InputDriver.Way = _profile.UsbBoardKeys ? InputWay.Board : _profile.InterceptionKeys ? InputWay.Interception : InputWay.Normal;
        if (!string.IsNullOrWhiteSpace(_profile.GameWindowTitle))
            WindowService.GameTitles = [_profile.GameWindowTitle.Trim(), "Mobile2 Global", "Metin2"];
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "PARDUS";
        AppIcon.Use(this);
        DarkMenu.Use(_gameMenu);
        ClientSize = new Size(1180, 920);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        DoubleBuffered = true;
        KeyPreview = true;

        // ── Title strip: the mark, the modes, the server, the game, the window's buttons ──
        // Everything below is laid out on the old 1180×920 grid (then made 0.84 smaller); B: the body's top.
        const int B = 65;
        var header = new Panel { Bounds = new Rectangle(0, 0, 1180, 64), BackColor = Theme.Rail };
        Controls.Add(header);
        header.Controls.Add(new Panel { Height = 1, Dock = DockStyle.Bottom, BackColor = Theme.Border }); // stays at the bottom whatever the size
        var mark = new Mark { Bounds = new Rectangle(18, 16, 32, 32) };
        header.Controls.Add(mark);
        var title = Theme.Label(header, "PARDUS", new Rectangle(58, 8, 104, 26), 11.5f, Theme.Text, FontStyle.Bold);
        var modeDisplay = InputModeDisplay;
        _inputMode = Theme.Label(header, modeDisplay.Text, new Rectangle(58, 33, 108, 21), 8.5f, modeDisplay.Color, FontStyle.Bold);
        var modes = new Card { Bounds = new Rectangle(168, 12, 422, 40), BackColor = Theme.Inset };
        header.Controls.Add(modes);
        (string Name, string Icon)[] modeNames = [("Farm", "sword"), ("Pazar", "cart"), ("Balıkçılık", "fish"), ("Ayarlar", "cog")];
        _modeButtons = new NavButton[modeNames.Length];
        // Widths by the names (equal widths cut "Balıkçılık" off).
        int[] modeWidths = [90, 96, 122, 100];
        for (int i = 0, x = 4; i < modeNames.Length; x += modeWidths[i] + 2, i++)
        {
            int mode = i;
            _modeButtons[i] = new NavButton { Text = modeNames[i].Name, Icon = modeNames[i].Icon, Segment = true, Bounds = new Rectangle(x, 4, modeWidths[i], 32), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            _modeButtons[i].Click += (_, _) => SetMode(mode);
            modes.Controls.Add(_modeButtons[i]);
        }
        // The game's server and channel (market prices are kept per server); the dot: connected or not.
        _connection = new Chip { Text = "○  Oyun bekleniyor", Bounds = new Rectangle(598, 12, 166, 40), Font = new Font("Segoe UI", 9f), ForeColor = Theme.Muted };
        header.Controls.Add(_connection);
        _gameButton = new ProButton { Text = "Oyunu seç", Icon = "user", Kind = ButtonKind.Ghost, Bounds = new Rectangle(772, 12, 164, 40), Font = new Font("Segoe UI", 9f) };
        _gameButton.Click += (_, _) => ShowGameMenu();
        header.Controls.Add(_gameButton);
        // The window's buttons in one capsule like the mode switch: the side panel, full screen | minimise, close
        // (the user: make them look as one, of good quality).
        var windowButtons = new Card { Bounds = new Rectangle(944, 12, 224, 40), BackColor = Theme.Inset };
        header.Controls.Add(windowButtons);
        var tips = new ProTip();
        IconButton WindowButton(string icon, int x, string tip, Action click, bool danger = false)
        {
            var button = new IconButton { Icon = icon, Danger = danger, Bounds = new Rectangle(x, 4, 40, 32) };
            button.Click += (_, _) => click();
            tips.SetToolTip(button, tip);
            windowButtons.Controls.Add(button);
            return button;
        }
        WindowButton("search", 6, "Hızlı arama (Ctrl+K): ayar, sayfa, pencere, eşya", OpenQuickFind);
        WindowButton("layers", 48, "Yan panel (mini mod)", GoMini);
        // The window over the whole screen, everything in it bigger (again: back to its size).
        _bigButton = WindowButton("expand", 90, "Tam ekran", ToggleBig);
        windowButtons.Controls.Add(new Panel { Bounds = new Rectangle(133, 10, 1, 20), BackColor = Theme.Border });
        WindowButton("min", 136, "Simge durumuna küçült", () => WindowState = FormWindowState.Minimized);
        WindowButton("x", 178, "Kapat", Close, danger: true);
        // Moved only by the mark and the name (the user: the rest of the strip showed the move cursor but didn't move).
        foreach (Control c in new Control[] { title, mark, _inputMode })
        {
            c.DoubleClick += (_, _) => ToggleBig();
            c.MouseDown += DragWindow;
            c.Cursor = Cursors.SizeAll;
        }
        var bar = header;

        // ── Left menu: the panel and the settings pages; the version and the keys at the bottom ──
        var side = _side = new Panel { Bounds = new Rectangle(0, B, 192, 678), BackColor = Theme.Rail };
        Controls.Add(side);
        side.Controls.Add(new Panel { Bounds = new Rectangle(191, 0, 1, 678), BackColor = Theme.Border });
        // One menu for everything (2026-12-24, the user: "daha derli toplu"): the panel, the farm's settings, the general
        // ones, the windows. Placed by LayoutRail.
        NavButton RailButton(string text, string icon, Action click)
        {
            var button = new NavButton { Text = text, Icon = icon, Bounds = new Rectangle(10, 10, 172, RailRow), Font = new Font("Segoe UI", 9.5f) };
            button.Click += (_, _) => click();
            side.Controls.Add(button);
            return button;
        }
        _dashButton = RailButton("Panel", "grid", () => OpenTab(-1));
        string[] railCaptions = ["FARM  AYARLARI", "GENEL  AYARLAR", "PENCERELER"];
        for (int i = 0; i < railCaptions.Length; i++)
            _railCaptions[i] = Theme.Label(side, railCaptions[i], new Rectangle(22, 66, 150, 18), 7.5f, Theme.Faint, FontStyle.Bold);
        (string Name, string Icon)[] tabNames = [("Saldırı", "sword"), ("Hedef", "target"), ("Eşya", "bag"), ("İksir · Beceri", "flask"), ("Alan", "pin"),
                             ("Güvenlik · Mola", "shield"), ("Bildirim", "bell"), ("Tuşlar", "key"), ("Sistem", "cog"), ("Pazar", "cart"),
                             ("Pencere · Açılış", "layers"), ("Alan", "pin"), ("Çanta", "bag")];
        _tabButtons = new NavButton[tabNames.Length];
        _tabPages = new Panel[tabNames.Length];
        _events = new Label { Visible = false };
        var foot = new Card { Bounds = new Rectangle(10, 678 - 10 - 48, 172, 48) };
        side.Controls.Add(foot);
        _identity = Theme.Label(foot, "v" + BuildInfo.Version, new Rectangle(12, 4, 152, 20), 8.5f, Theme.Muted, FontStyle.Bold);
        Theme.Label(foot, $"{StartKey} başlat  ·  {StopKey} durdur", new Rectangle(12, 24, 156, 18), 8f, Theme.Faint);

        // ── The card at the top: who, what the bot is doing, how long, start / stop ──
        var hero = _hero = new Card { Bounds = new Rectangle(202, B + 12, 966, 84) };
        Controls.Add(hero);
        _avatar = new Avatar { Bounds = new Rectangle(18, 16, 60, 56), Font = new Font("Segoe UI", 11f) };
        hero.Controls.Add(_avatar);
        _heroName = Theme.Label(hero, "Oyun bağlı değil", new Rectangle(90, 12, 380, 30), 12.5f, Theme.Muted, FontStyle.Bold);
        _status = new Pill { Text = "Oyun bekleniyor", Bounds = new Rectangle(90, 44, 380, 30), Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = Theme.Muted,
                             Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
        hero.Controls.Add(_status);
        _stopBot = new ProButton { Text = "Durdur\n" + StopKey, Icon = "stop", Kind = ButtonKind.Danger,
                                   Bounds = new Rectangle(966 - 18 - 156, 20, 156, 46), Font = new Font("Segoe UI", 10f), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        // The button stops at once (the user: "butonla da durdura basınca anında durmalı").
        _stopBot.Click += (_, _) => { if (!CancelGoingOn("kullanıcı durdurdu")) StopBot("kullanıcı durdurdu", byUser: true); };
        hero.Controls.Add(_stopBot);
        _startBot = new ProButton { Text = "Başlat\n" + StartKey, Icon = "play", Kind = ButtonKind.Gold,
                                    Bounds = new Rectangle(_stopBot.Left - 12 - 150, 20, 150, 46), Font = new Font("Segoe UI", 10f), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _startBot.Click += (_, _) => ToggleBot();
        hero.Controls.Add(_startBot);
        _timer = Theme.Label(hero, "--:--", new Rectangle(_startBot.Left - 14 - 112, 14, 112, 36), 16f, Theme.Faint, FontStyle.Bold, ContentAlignment.MiddleRight);
        _timer.Font = new Font("Consolas", 16f, FontStyle.Bold);
        _timer.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _timerNote = Theme.Label(hero, "bu oturum", new Rectangle(_timer.Left, 50, 112, 20), 8f, Theme.Faint, FontStyle.Regular, ContentAlignment.MiddleRight);
        _timerNote.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        // BELLEK | GÖRÜNTÜ: how the bot plays (see MainForm.PlayMode).
        BuildPlayModes(hero, _timer.Left - 12);
        _status.Width = _playModes.Left - 12 - _status.Left;
        _heroName.Width = _status.Width;

        // ── The panel: the session's numbers, the live view, the character and what just happened ──
        _dashboard = new Panel { Bounds = new Rectangle(202, B + 108, 966, 316), BackColor = Theme.Background };
        Controls.Add(_dashboard);
        StatCard Stat(string caption, int x, int width)
        {
            var card = new StatCard { Caption = caption, Bounds = new Rectangle(x, 0, width, 104), Font = new Font("Segoe UI", 15f, FontStyle.Bold) };
            _dashboard.Controls.Add(card);
            return card;
        }
        // Two columns under the top card: the left 554 wide, the right 400 (the items list fits without a side scroll bar).
        const int LeftW = 554, RightX = 566, RightW = 400;
        int[] kx = [0, 142, 284, 426, RightX];
        _kExp = Stat("SAATTE EXP", kx[0], 130);
        _kKills = Stat("ÖLDÜRÜLEN", kx[1], 130);
        _kYang = Stat("YANG", kx[2], 130);
        _kPotion = Stat("İKSİR", kx[3], LeftW - kx[3]);
        _kLevel = Stat("SEVİYE", kx[4], RightW);
        // The old tiles' values are still worked out (the side panel and the reports read them); the cards show them.
        _statTime = new Label(); _statMobs = new Label(); _statRate = new Label(); _statExp = new Label(); _statExpRate = new Label();
        _statLevel = new Label(); _statYang = new Label(); _statPotions = new Label(); _statDeaths = new Label();

        // The game's picture and the live map open in windows of their own (the panel stays short; the picture is only
        // taken while its window is open).
        _preview = new PreviewControl { Dock = DockStyle.Fill, Profile = _profile };
        _preview.SelectionChanged += UpdateControls;
        _preview.MouseClick += (_, _) => { if (_engine != null && _gameMinimized) WindowService.Restore(_engine.Window); };

        var feedCard = new Card { Bounds = new Rectangle(0, 116, LeftW, 200), Caption = "DURUM" };
        _dashboard.Controls.Add(feedCard);
        var openLiveMap = _openLiveMap = new ProButton { Text = "Canlı harita", Icon = "map", Kind = ButtonKind.Ghost, Bounds = new Rectangle(LeftW - 14 - 300, 6, 138, 30), Font = new Font("Segoe UI", 8.5f) };
        openLiveMap.Click += (_, _) => OpenLiveMap();
        feedCard.Controls.Add(openLiveMap);
        var openView = new ProButton { Text = "Oyun görüntüsü", Icon = "eye", Kind = ButtonKind.Ghost, Bounds = new Rectangle(LeftW - 14 - 156, 6, 156, 30), Font = new Font("Segoe UI", 8.5f) };
        openView.Click += (_, _) => OpenGameView();
        feedCard.Controls.Add(openView);
        // What the bot does now and six tiles (bag, potions, break, place, around, this session) — the log already
        // lists what happened (the user: use the card for something more useful).
        _feed = new Feed();
        _summary = new StatusSummary { Bounds = new Rectangle(18, 44, LeftW - 36, 146), Font = new Font("Segoe UI", 8.5f) };
        feedCard.Controls.Add(_summary);

        var charCard = _previewCard = new Card { Bounds = new Rectangle(RightX, 116, RightW, 200), Caption = "KARAKTER" };
        _dashboard.Controls.Add(charCard);
        _attackButton = new ProButton { Bounds = new Rectangle(RightW - 14 - 150, 6, 150, 30), Font = new Font("Segoe UI", 8.5f), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _attackButton.Click += (_, _) =>
        {
            if (_mode == MarketMode)
                OpenMarketWindow();
            else
                ToggleAttack();
        };
        charCard.Controls.Add(_attackButton);
        ShowAttack();
        _reloads.Add(ShowAttack);
        Meter Bar(string caption, Color fill, int y) // side by side
        {
            var meter = new Meter { Bounds = new Rectangle(18 + y * 125, 44, 115, 28), Caption = caption, Fill = fill, Font = new Font("Segoe UI", 8.5f) };
            charCard.Controls.Add(meter);
            return meter;
        }
        _hpMeter = Bar("HP", Color.FromArgb(255, 79, 96), 0);
        _mpMeter = Bar("MP", Color.FromArgb(61, 139, 255), 1);
        _targetMeter = Bar("Hedef", Theme.Gold, 2);
        // What was earned over the last hours, under the bars.
        _liveChart = new LiveChart { Bounds = new Rectangle(18, 82, RightW - 36, 110), Font = new Font("Segoe UI", 8f) };
        charCard.Controls.Add(_liveChart);

        // ── Settings pages: one big card, title + what the page is for (under the card at the top) ──
        _settingsCard = new Panel { Bounds = new Rectangle(202, B + 108, 966, 558), Visible = false, BackColor = Theme.Background };
        Controls.Add(_settingsCard);
        _pageTitle = Theme.Label(_settingsCard, "", new Rectangle(2, 0, 700, 28), 13.5f, Theme.Text, FontStyle.Bold);
        _pageInfo = Theme.Label(_settingsCard, "", new Rectangle(2, 28, 900, 20), 9f, Theme.Muted);
        for (int i = 0; i < tabNames.Length; i++)
        {
            int index = i;
            _tabButtons[i] = RailButton(tabNames[i].Name, tabNames[i].Icon, () => OpenTab(index));
            _tabPages[i] = new Panel { Bounds = new Rectangle(0, 56, 966, 296), BackColor = Theme.Background, Visible = false, AutoScroll = true };
            Theme.DarkScrollBars(_tabPages[i]);
            _settingsCard.Controls.Add(_tabPages[i]);
        }
        (string Name, string Icon, Action Open)[] windows =
        [
            ("Pazar listesi", "cart", () => OpenMarketWindow()), ("Analiz", "trend", () => OpenInsight(InsightForm.Tab.Day)),
            ("Tüm günlükler", "list", () => AllLogsForm.Open()), ("Canlı harita", "map", OpenLiveMap), ("Merkez", "grid", OpenCenter),
        ];
        foreach (var (name, icon, open) in windows)
            _windowButtons.Add(RailButton(name, icon, open));

        // The settings pages, each built on its own (MainForm.Settings.cs).
        BuildAttackPage(_tabPages[0]);
        BuildTargetsPage(_tabPages[1]);
        BuildItemsPage(_tabPages[2]);
        BuildPotionsPage(_tabPages[3]);
        BuildAreaPage(_tabPages[4]);
        BuildSafetyPage(_tabPages[5]);
        BuildMarketPage(_tabPages[9]);
        BuildNotifyPage(_tabPages[6]);
        BuildKeysPage(_tabPages[7]);
        BuildAdvancedPage(_tabPages[8]);
        BuildWindowPage(_tabPages[10]);
        BuildVisionAreaPage(_tabPages[VisionAreaTab]);
        BuildVisionBagPage(_tabPages[VisionBagTab]);

        // The mobs the bot sees in memory, listed in the log.
        _scanMobs = Theme.Button(_tabPages[8], "🔍  Mobları göster", new Rectangle(450, 100, 180, 30), Theme.Secondary, Theme.SecondaryHover);
        _scanMobs.Visible = false; // a developer tool (the mobs show in "Moblar ve düşenler")
        _scanMobs.Click += (_, _) =>
        {
            if (_engine == null) { WriteLog("Önce oyun açık olmalı."); return; }
            WriteLog(_engine.DescribeMobs());
        };

        // ── Dashboard bottom: the log and this run's items (the settings pages show here instead) ──
        _dashBottom = new Panel { Bounds = new Rectangle(202, B + 436, 966, 230), BackColor = Theme.Background };
        Controls.Add(_dashBottom);
        var logCard = _logCard = new Card { Bounds = new Rectangle(0, 0, LeftW, 230), Caption = "GÜNLÜK" };
        _dashBottom.Controls.Add(logCard);
        // Which lines: all, the sales, the warnings, the deaths.
        string[] filters = ["Hepsi", "Önemli", "Eşya", "Satış", "Sorun"];
        _logFilters = new NavButton[filters.Length];
        for (int i = 0; i < filters.Length; i++)
        {
            string kind = filters[i];
            var button = _logFilters[i] = new NavButton { Text = kind, Segment = true, Selected = i == 0, Tag = kind,
                Bounds = new Rectangle(LeftW - 14 - (filters.Length - i) * 66, 7, 62, 26), Font = new Font("Segoe UI", 8.5f) };
            button.Click += (_, _) => FilterLog(kind);
            logCard.Controls.Add(button);
        }
        logCard.SizeChanged += (_, _) => PlaceLogFilters();
        var itemsCard = _itemsCard = new Card { Bounds = new Rectangle(RightX, 0, RightW, 230), Caption = "BU TUR EŞYALAR" };
        _dashBottom.Controls.Add(itemsCard);
        var openItems = new IconButton { Icon = "list", Bounds = new Rectangle(RightW - 14 - 30, 6, 30, 28) };
        itemsCard.Controls.Add(openItems);
        openItems.Click += (_, _) =>
        {
            if (!File.Exists(SessionItems.FilePath))
            {
                WriteLog("Bu turun eşya listesi henüz yok (bot başlayınca oluşur).");
                return;
            }
            try { Processes.Open(new ProcessStartInfo(SessionItems.FilePath) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                WriteLog("Eşya listesi açılamadı: " + ex.Message);
            }
        };
        _runItems = new ItemTable { Bounds = new Rectangle(14, 40, RightW - 28, 164), Font = new Font("Segoe UI", 8.5f) };
        _runItems.SetColumns("Eşya", "Alınan", "Atılan", "Satılan");
        itemsCard.Controls.Add(_runItems);
        _runItemsInfo = Theme.Label(itemsCard, "Bot başlayınca dolar; her turda yenilenir.", new Rectangle(16, 206, RightW - 32, 18), 8f, Theme.Faint);
        _log = new LogFeed { Bounds = new Rectangle(8, 40, LeftW - 14, 182), Font = new Font("Segoe UI", 8.75f), TabStop = false, EmptyText = "Bot çalışınca yaptıkları burada yazar." };
        logCard.Controls.Add(_log);

        // ── PAZAR mode: the market watch at a glance; the full search in the market window ──
        _marketDash = new Panel { Bounds = new Rectangle(12, B + 108, 1156, 400), BackColor = Theme.Background, Visible = false };
        Controls.Add(_marketDash);
        BuildVisionMarket(_marketDash.Bounds);
        var watchCard = _mCard = new Card { Bounds = new Rectangle(0, 0, 760, 480), Caption = "PAZAR TAKİBİ" };
        _marketDash.Controls.Add(watchCard);
        _mState = Theme.Label(watchCard, "", new Rectangle(18, 40, 724, 34), 10.5f, Theme.Text, FontStyle.Bold);
        static StatCard Number(Card card, string caption, int x, int y, int width)
        {
            var stat = new StatCard { Caption = caption, Bounds = new Rectangle(x, y, width, 80), Font = new Font("Segoe UI", 14f, FontStyle.Bold) };
            card.Controls.Add(stat);
            return stat;
        }
        // First what this watch did, under it what the list holds (each tile opens the market window).
        _mWatch = new MarketStrip { Units = 78, Bounds = new Rectangle(18, 82, 724, 80) };
        _mList = new MarketStrip { Units = 78, Bounds = new Rectangle(18, 172, 724, 80) };
        watchCard.Controls.AddRange([_mWatch, _mList]);
        _mWatch.Clicked += i => OpenMarketWindow(i == 2 ? MarketForm.Tab.Deals : i == 3 ? MarketForm.Tab.Wanted : null);
        _mList.Clicked += i => OpenMarketWindow(i == 1 ? MarketForm.Tab.Prices : i == 2 ? MarketForm.Tab.Deals : null);
        var mReport = Theme.Button(watchCard, "📊  Rapor", new Rectangle(18, 264, 172, 34), Theme.Secondary, Theme.SecondaryHover);
        mReport.Click += (_, _) => { if (BotEngine.LatestReport is { } r) OpenFile(r); else WriteLog("Henüz pazar listesi yok."); };
        var mExcel = Theme.Button(watchCard, "📄  Excel", new Rectangle(202, 264, 172, 34), Theme.Secondary, Theme.SecondaryHover);
        mExcel.Click += (_, _) => { if (BotEngine.LatestReport is { } r && File.Exists(Path.ChangeExtension(r, ".csv"))) OpenFile(Path.ChangeExtension(r, ".csv")); else WriteLog("Henüz pazar listesi yok."); };
        var mGuide = Theme.Button(watchCard, "📚  Efsun rehberi", new Rectangle(386, 264, 172, 34), Theme.Secondary, Theme.SecondaryHover);
        mGuide.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(BotEngine.MarketFolder);
                string page = Path.Combine(BotEngine.MarketFolder, "efsun-rehberi.html");
                File.WriteAllText(page, BonusBook.Shared.Html(), new System.Text.UTF8Encoding(false));
                OpenFile(page);
            }
            catch (IOException ex) { WriteLog("Efsun rehberi yazılamadı: " + ex.Message); }
        };
        var mFolder = Theme.Button(watchCard, "📂  Klasör", new Rectangle(570, 264, 172, 34), Theme.Secondary, Theme.SecondaryHover);
        mFolder.Click += (_, _) => { Directory.CreateDirectory(BotEngine.MarketFolder); OpenFile(BotEngine.MarketFolder); };
        watchCard.Controls.Add(new Panel { Bounds = new Rectangle(18, 310, 724, 1), BackColor = Theme.Border });
        Theme.Label(watchCard, "AYARLAR", new Rectangle(18, 318, 300, 20), 7.5f, Theme.Faint, FontStyle.Bold);
        NumberRow(watchCard, "Yeniden okuma (dk)", 18, 344, 5, 1440, () => _profile.MarketRefreshMinutes, 0, 5,
            v => _profile.MarketRefreshMinutes = (int)v);
        NumberRow(watchCard, "Kelepir eşiği (% ucuz)", 18, 380, 10, 90, () => _profile.MarketDealPercent, 0, 5,
            v => _profile.MarketDealPercent = (int)v);
        Check(watchCard, "Bulunanları Telegram'a yaz", 400, 344, 340, () => _profile.MarketNotify, v => _profile.MarketNotify = v);
        Check(watchCard, "Kelepirleri bildir", 400, 380, 340, () => _profile.MarketDeals, v => _profile.MarketDeals = v);
        Check(watchCard, "Kamerayı kuş bakışına al", 18, 416, 360, () => _profile.MarketBirdsEye, v => _profile.MarketBirdsEye = v);
        // A message shouted in the global chat while the market is scanned (this PARDUS only, not shared in the profile).
        Check(watchCard, "Global sohbete mesaj yaz", 400, 416, 340, () => _profile.MarketShout, v => _profile.MarketShout = v);
        // One message a line: shouted in turn, one each time.
        Theme.Label(watchCard, "Mesajlar\nher satır bir mesaj,\nsırayla yazılır", new Rectangle(18, 452, 132, 62), 8.5f, Theme.Muted);
        var shoutText = new TextBox
        {
            Text = (_profile.MarketShoutText ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"),
            Multiline = true, AcceptsReturn = true, WordWrap = false,
            BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f),
        };
        shoutText.TextChanged += (_, _) => { if (_reloading) return; _profile.MarketShoutText = shoutText.Text.Replace("\r\n", "\n"); SaveProfile(); };
        _reloads.Add(() => shoutText.Text = (_profile.MarketShoutText ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"));
        watchCard.Controls.Add(new Field(shoutText) { Bounds = new Rectangle(152, 451, 380, 92) });
        Theme.DarkScrollBars(shoutText);
        // The scroll bar only with more messages than fit (it stood there beside an empty box).
        void ShoutBar()
        {
            var bars = shoutText.Lines.Length * shoutText.Font.Height > shoutText.ClientSize.Height ? ScrollBars.Vertical : ScrollBars.None;
            if (shoutText.ScrollBars != bars)
                shoutText.ScrollBars = bars;
        }
        shoutText.TextChanged += (_, _) => ShoutBar();
        shoutText.SizeChanged += (_, _) => ShoutBar();
        Theme.Label(watchCard, "Kaç sn'de bir", new Rectangle(546, 452, 100, 26), 9f, Theme.Muted);
        var shoutEvery = Theme.Number(watchCard, new Rectangle(650, 452, 92, 26), BotEngine.ShoutSecondsLeast, 3600,
            Math.Clamp(_profile.MarketShoutSeconds, BotEngine.ShoutSecondsLeast, 3600), 0, 5);
        shoutEvery.ValueChanged += (_, _) => { if (_reloading) return; _profile.MarketShoutSeconds = (int)shoutEvery.Value; SaveProfile(); };
        _reloads.Add(() => shoutEvery.Value = Math.Clamp(_profile.MarketShoutSeconds, BotEngine.ShoutSecondsLeast, 3600));

        var findsCard = _mFindsCard = new Card { Bounds = new Rectangle(770, 0, 386, 480), Caption = "SON BULUNANLAR", CaptionRight = "aranan · kelepir", Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
        _marketDash.Controls.Add(findsCard);
        _mFinds = new ProTable
        {
            Bounds = new Rectangle(8, 36, 372, 436), Header = false, RowUnits = 48, FollowFont = true,
            EmptyIcon = "tag", EmptyTitle = "Henüz bir şey bulunmadı", EmptyText = "Takip sürerken aranan ürünler ve kelepirler burada görünür.",
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        _mFinds.SetColumns(new("", 170, Flex: true), new("", 122, Right: true));
        _mFinds.Cell = DrawMarketFind;
        _mFinds.Tip = (row, _) => row < _mFindRows.Count ? _mFindRows[row].Tip : null;
        _mFinds.ItemOf = row => row < _mFindRows.Count && _mFindRows[row].Vnum > 0 ? (_mFindRows[row].Name, "") : null;
        _mFinds.Opened += row => { if (row < _mFindRows.Count && _mFindRows[row].Name is { Length: > 0 } name) { OpenMarketWindow(); _marketWindow?.ShowItem(name); } };
        findsCard.Controls.Add(_mFinds);

        // ── BALIKÇILIK mode: cast, wait for the bite, pull; the picture question is the player's ──
        _fishingDash = new Panel { Bounds = new Rectangle(12, B + 108, 1156, 400), BackColor = Theme.Background, Visible = false };
        Controls.Add(_fishingDash);
        var fishCard = new Card { Bounds = new Rectangle(0, 0, 760, 500), Caption = "BALIK TUTMA" };
        _fishingDash.Controls.Add(fishCard);
        var pullsCard = new Card { Bounds = new Rectangle(770, 0, 386, 500), Caption = "SON ÇEKİŞLER", CaptionRight = "sonuç · balondan sonra", Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
        _fishingDash.Controls.Add(pullsCard);
        _fPulls = new ListBox
        {
            Bounds = new Rectangle(14, 42, 358, 444), BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 9f), IntegralHeight = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        Rows.Style(_fPulls);
        pullsCard.Controls.Add(_fPulls);
        Theme.DarkScrollBars(_fPulls);
        // Nothing pulled yet: the same quiet picture as the market's empty list.
        _fNoPulls = new ProTable
        {
            Bounds = _fPulls.Bounds, Anchor = _fPulls.Anchor, Header = false, FollowFont = true, Font = new Font("Segoe UI", 9f),
            EmptyIcon = "fish", EmptyTitle = "Henüz çekiş yok", EmptyText = "Balık tutulurken her çekişin sonucu burada görünür.",
        };
        pullsCard.Controls.Add(_fNoPulls);
        _fPulls.Visible = false;
        _fState = Theme.Label(fishCard, "", new Rectangle(18, 40, 724, 34), 10.5f, Theme.Text, FontStyle.Bold);
        const int fw = 135;
        _fTime = Number(fishCard, "SÜRE", 18, 82, fw);
        _fCasts = Number(fishCard, "YAKALANAN", 18 + (fw + 12), 82, fw);
        _fHooked = Number(fishCard, "BAŞARI", 18 + 2 * (fw + 12), 82, fw);
        _fMissed = Number(fishCard, "KAÇAN", 18 + 3 * (fw + 12), 82, fw);
        _fPulled = Number(fishCard, "SON ÇEKİŞ", 18 + 4 * (fw + 12), 82, fw + 1);
        fishCard.Controls.Add(new Panel { Bounds = new Rectangle(18, 186, 724, 1), BackColor = Theme.Border });
        Theme.Label(fishCard, "AYARLAR", new Rectangle(18, 194, 300, 20), 7.5f, Theme.Faint, FontStyle.Bold);
        Theme.Label(fishCard, "Yem tuşu", new Rectangle(18, 218, 110, 28), 9f, Theme.Muted);
        var baitKey = new KeyPicker { Bounds = new Rectangle(130, 218, 104, 28), Key = _profile.FishBaitKey };
        baitKey.KeyChanged += key => { _profile.FishBaitKey = key; SaveProfile(); WriteLog($"Yem tuşu: {KeyPicker.KeyName(key)}"); };
        fishCard.Controls.Add(baitKey);
        Theme.Label(fishCard, "Her atıştan önce bu tuşa basılıp yem takılır (yemi kısayola koy).",
            new Rectangle(250, 218, 492, 28), 8.5f, Theme.Faint);
        Check(fishCard, "Resimlerden düz olanı bot seçsin", 18, 254, 340, () => _profile.FishAutoPick, v => _profile.FishAutoPick = v);
        Check(fishCard, "Seçemezse Telegram'a yaz", 400, 254, 340, () => _profile.FishNotify, v => _profile.FishNotify = v);
        fishCard.Controls.Add(new Panel { Bounds = new Rectangle(18, 292, 724, 1), BackColor = Theme.Border });
        Theme.Label(fishCard, "ÇEKİŞ SÜRESİNE GÖRE BAŞARI", new Rectangle(18, 300, 330, 20), 7.5f, Theme.Faint, FontStyle.Bold);
        Theme.Label(fishCard, "balondan Space'e kadar geçen süre · tüm kayıtlar", new Rectangle(400, 300, 342, 20), 8f, Theme.Faint, FontStyle.Regular, ContentAlignment.MiddleRight);
        _fChart = new PullChart { Bounds = new Rectangle(18, 324, 724, 66), Font = new Font("Segoe UI", 8.5f), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
        fishCard.Controls.Add(_fChart);
        fishCard.Controls.Add(new HintBox(
            "Başlamadan: oltayı kuşan, yemi Yem tuşuna koy, suya dönük dur, sonra BALIK TUT'a bas.\n" +
            "Altın sütun: şimdiye kadar en çok balık getiren süre.")
            { Bounds = new Rectangle(18, 396, 724, 94), Anchor = AnchorStyles.Bottom | AnchorStyles.Left });

        // The pages as tall as their part of the window.
        foreach (var page in _tabPages)
        {
            page.Height = _settingsCard.Height - page.Top;
            SettingBoard.Arrange(page);
        }
        SelectTab(-1);

        // ── Timers & hotkeys ─────────────────────────────────────
        _scanTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        // Each step on its own: one failing is told and the others (and the next tick) still run, instead of PARDUS closing.
        _scanTimer.Tick += (_, _) =>
        {
            if (_engine == null) Background.Step("Oyun pencerelerini arama", RefreshWindows);
            else Background.Step("Oyuna yeniden giriş", LoginTick);
            Background.Step("İstenen yeniden başlatma", RestartTick);
            Background.Step("IP değişiminden sonra oyunu açma", IpBackTick);
            Background.Step("IP denetimi", PeersTick);
            Background.Step("İşe kaldığı yerden devam", ResumeTick);
            Background.Step("Görüntü modunda yeniden giriş", VisionLoginTick);
            Background.Step("USB kartın geri gelmesi", BoardBackTick);
            Background.Step("Oyun dışı mola", RestTick);
            Background.Step("Oturum hedefi", GoalTick);
        };
        _previewTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _previewTimer.Tick += (_, _) => Background.Step("Canlı görüntü", RenderPreview);
        VisibleChanged += (_, _) => _engine?.ShowingPreview(GameViewShown);
        _statsTimer = new System.Windows.Forms.Timer { Interval = 400 };
        _statsTimer.Tick += async (_, _) => await Background.StepAsync("Panel güncellemesi", async () =>
        {
            if (CenterOnly) Background.Step("Havuzdan gelen günlükler", () => MachineNotes.ForCenter(Config.ProfileStore.Directory, AllLogs.HostFolder, DateTime.Now));
            if (_engine?.FarmInputError is string error) InputFailed(error);
            if (_sidePanel is { Visible: true } && _engine is { } active)
            {
                var hwnd = active.Window.Handle;
                var layout = (hwnd, Screen.FromHandle(hwnd).WorkingArea, WindowLayout.GameDpi(hwnd));
                if (_sideLayout != layout && Win32.IsWindow(hwnd) && !Win32.IsIconic(hwnd))
                {
                    _sideLayout = layout;
                    ArrangeSingle();
                }
            }
            else _sideLayout = default;
            MaintainGameFocus();
            UpdateStats();
            if (_engine is { } working)
                Watchdog.NoteWork(new(working.CharacterName, working.Fishing || working.FishingPaused ? FishingMode
                    : working.ScanningMarket ? MarketMode : working.BotRunning ? FarmMode : _mode,
                    working.BotRunning || working.ScanningMarket || working.Fishing || working.FishingPaused));
            if (!_updating && !_updatingAll && !_checkingUpdate && ActiveWork == null && _pendingUpdate is { } ready)
                await ApplyUpdateAsync(ready);
        });
        _updateTimer = new System.Windows.Forms.Timer { Interval = (int)AutoUpdateEvery.TotalMilliseconds };
        _updateTimer.Tick += async (_, _) => await Background.StepAsync("Güncelleme denetimi", AutoUpdateTickAsync);

        if (!CenterOnly)
            TakeKeys();
        else
            Opacity = 0; // shown for a moment only, so that its handle and its Shown come as always

        Shown += async (_, _) =>
        {
            WriteLog($"PARDUS {BuildInfo.Version} başlatıldı{(CenterOnly ? " (Merkez)" : "")}.");
            // Files that could not be saved or read: told here instead of silently.
            Trouble.Listen(text =>
            {
                if (InvokeRequired)
                    BeginInvoke(() => WriteLog(text));
                else
                    WriteLog(text);
            });
            if (CenterOnly)
                Hide();
            else
                BeginPlaying();
            _statsTimer.Start();
            _updateTimer.Start();
            StartPool();
            ScreenAsk.Camera = side => ScreenAsk.Take(_engine, side);
            LiveLine.Obey = text => InvokeAsync(_ => new ValueTask<(string, byte[]?)>(ObeyAsync(text)));
            LiveLine.Said += PostLog;
            AllLogs.Start();
            if (CenterOnly || ReadCenterMark() == Beside)
                OpenCenter();
            else
                AllLogsForm.OpenAgain();
            await ReportTelegramRestartAsync();
            if (Instance.IsFirst)
            {
                Background.Forget(TelegramCommandsAsync(_telegramCts.Token), "Telegram komut dinleyicisi");
                await CheckForUpdatesAsync(startup: true);
            }
        };
        Shown += (_, _) =>
        {
            // The mode it was closed in, nothing asked: after an update, a crash or opened by hand (the user 2026-12-13:
            // "kapatılırken ne ise açılınca da o kalacak"; before, opened always in GÖRÜNTÜ, a BELLEK run going on after an
            // update in GÖRÜNTÜ). The card at the top switches it.
            if (!CenterOnly)
                BeginModes();
        };
        FormClosed += (_, _) => Watchdog.ClosedOnPurpose();
        FormClosed += (_, _) => UsbBoard.CloseShared();
        FormClosing += (_, _) =>
        {
            // Marked first: an error while closing doesn't make the watcher open PARDUS again.
            Watchdog.ClosedOnPurpose();
            Watchdog.CloseForSure();
            _closingAll = true;
            CenterGoesOn();
            _center?.Close();
            _link?.Dispose();
            _sidePanel?.Close();
            foreach (var t in new[] { _scanTimer, _previewTimer, _statsTimer, _updateTimer }) t.Stop();
            _telegramCts.Cancel();
            _engine?.Dispose();
            _engine = null;
            _hotkeys.Dispose();
            _preview.Image = null;
            _frameBitmap?.Dispose();
        };

        // The choice of BELLEK / GÖRÜNTÜ when PARDUS is opened by hand (see MainForm.PlayMode).
        BuildChooser(B);
        // Everything a size smaller (the window was bigger than needed).
        Compact(this, UiScale);
        // Under the header and the control bar: one body that scrolls when the screen is too small for the
        // whole window (seen: the bottom cut off on a small or high-DPI screen).
        _header = header;
        _body = new Panel { BackColor = Theme.Background, AutoScroll = true };
        int bodyTop = bar.Bottom + 1;
        _body.Bounds = new Rectangle(0, bodyTop, ClientSize.Width, ClientSize.Height - bodyTop);
        foreach (var c in Controls.Cast<Control>().Where(c => c != header && c != bar).ToList())
        {
            Controls.Remove(c);
            c.Top -= bodyTop;
            _body.Controls.Add(c);
        }
        Controls.Add(_body);
        Theme.DarkScrollBars(_body);
        _dashBottomFarm = _dashBottom.Bounds;
        _attackInPreview = _attackButton.Bounds;
        _logCardFarm = _logCard.Bounds;
        _logFarm = _log.Bounds;
        // The market settings page lives in the PAZAR tab now.
        _tabButtons[MarketTab].Visible = false;
        ResumeLayout(false);
        Fx.Polish(this);
        SetMode(Math.Clamp(_profile.UiMode, FarmMode, FishingMode), save: false);
        UpdateControls();
        UpdateStats();
    }

    /// <summary>Only two keys (the user: "sadece F10 ve F11 olacak"): F10 only starts, F11 stops at once (a wait to go on too).</summary>
    private void TakeKeys()
    {
        if (!_hotkeys.Register(Keys.F10, () => BeginInvoke(new Action(StartOnly))))
            WriteLog("F10 kısayolu başka bir uygulamada kullanılıyor; Başlat düğmesini kullan.");
        if (!_hotkeys.Register(Keys.F11, () => BeginInvoke(new Action(() => { if (!CancelGoingOn("F11 ile durduruldu")) StopBot("F11 ile durduruldu", byUser: true); }))))
            WriteLog("F11 kısayolu başka bir uygulamada kullanılıyor; Durdur düğmesini kullan.");
    }

    /// <summary>The part of the start that is about the game on this computer.</summary>
    private void BeginPlaying()
    {
        LoadResumeNote();
        ResumeAfterWindowsStart();
        ResumeAfterCrash();
        _link = new ConnectionWatch(() => _engine is { } connected && Win32.IsWindow(connected.Window.Handle) ? connected.Window.ProcessId : 0);
        _link.AddressChanged += (before, now) => PostUi(() => AddressChanged(before, now));
        StartPeers();
        RefreshWindows();
        _scanTimer.Start();
    }

    private void BeginModes()
    {
        ApplyPlayMode();
        if (_profile.MiniMode)
            BeginInvoke(new Action(GoMini));
    }

    /// <summary>Shows one mode: FARM (the hunting bot with its pages), PAZAR (the market watch), BALIKÇILIK.</summary>
    private void SetMode(int mode, bool save = true) => Quiet(() => ShowMode(mode, save));

    private void ShowMode(int mode, bool save)
    {
        _inSettings = mode == SettingsMode;
        if (!_inSettings)
            _mode = mode;
        bool farm = mode == FarmMode, market = mode == MarketMode, rail = farm || _inSettings;
        SuspendLayout();
        _side.Visible = rail;
        _dashboard.Visible = farm;
        LayoutRail();
        if (_inSettings)
            SelectTab(_settingsTab);
        else if (farm)
            SelectTab(-1);
        else
            _settingsCard.Visible = false;
        _marketDash.Visible = market && !Vision;
        _visionMarketDash.Visible = market && Vision;
        _fishingDash.Visible = mode == FishingMode;
        // Away from the market (no watch, no market window): its big list out of memory.
        if (!market && _marketWindow is not { Visible: true })
            _engine?.ReleaseMarket();
        // The log: under the farm view (beside this run's items), or across the whole width under the market.
        _dashBottom.Visible = !_inSettings;
        _itemsCard.Visible = farm;
        if (!rail)
        {
            // The page's card on the left; on the right its list above, the log under it.
            var dash = market ? MarketDash : _fishingDash;
            dash.Height = _dashBottomFarm.Bottom - dash.Top;
            // Both columns end on one line (the page's card as tall as its list and the log beside it).
            dash.Controls[0].Height = dash.Height;
            int gap = _dashBottomFarm.Left - _side.Right;
            var list = dash.Controls[1];
            int logHeight = Math.Min(_dashBottomFarm.Height, dash.Height / 2);
            list.Height = dash.Height - logHeight - gap;
            _dashBottom.Bounds = new Rectangle(dash.Left + list.Left, dash.Top + list.Height + gap, list.Width, logHeight);
            _logCard.Bounds = new Rectangle(0, 0, _dashBottom.Width, _dashBottom.Height);
            _log.Bounds = new Rectangle(_logFarm.Left, _logFarm.Top, _logCard.Width - 2 * _logFarm.Left, _logCard.Height - _logFarm.Top - _logFarm.Left);
            _dashBottom.BringToFront();
        }
        else
        {
            _dashBottom.Bounds = _dashBottomFarm;
            _logCard.Bounds = _logCardFarm;
            _log.Bounds = _logFarm;
        }
        PlaceLogFilters();
        // The card at the top as wide as the page under it (beside the menu on the farm page).
        var under = rail ? _dashBottomFarm : (market ? MarketDash : _fishingDash).Bounds;
        _hero.Bounds = new Rectangle(under.Left, _hero.Top, under.Width, _hero.Height);
        // The attack button in the live view (farm); "Pazar penceresi" in the top card (market); none for fishing.
        Control host = market ? _hero : _previewCard;
        if (_attackButton.Parent != host)
        {
            _attackButton.Parent?.Controls.Remove(_attackButton);
            host.Controls.Add(_attackButton);
        }
        _attackButton.Bounds = market
            ? new Rectangle(_startBot.Left - (_stopBot.Left - _startBot.Right) - _startBot.Width, _startBot.Top, _startBot.Width, _startBot.Height)
            : _attackInPreview;
        _attackButton.Visible = farm && !Vision || market && !Vision;
        _timer.Visible = _timerNote.Visible = !market;
        _playModes.Visible = rail;
        ShowPlayMode();
        FitVisionLayout(farm);
        _status.Width = (market ? _attackButton.Left : rail ? _playModes.Left : _timer.Left) - _status.Left - 12;
        _heroName.Width = _status.Width;
        _fishDashAt = DateTime.MinValue;
        for (int i = 0; i < _modeButtons.Length; i++)
            _modeButtons[i].Selected = i == mode;
        ResumeLayout(true);
        if (market)
            ShowAttack();
        else if (farm)
            ShowAttack();
        if (save && !_inSettings && _profile.UiMode != mode)
        {
            _profile.UiMode = mode;
            SaveProfile();
        }
        _marketDashAt = DateTime.MinValue;
        UpdateControls();
        UpdateStats();
    }

    private DateTime _fishDashAt = DateTime.MinValue;

    /// <summary>The BALIKÇILIK page's numbers (every second at most).</summary>
    private void UpdateFishingDash()
    {
        if (DateTime.Now - _fishDashAt < TimeSpan.FromSeconds(1))
            return;
        _fishDashAt = DateTime.Now;
        var engine = _engine;
        bool fishing = engine?.Fishing == true;
        _fState.Text = engine == null ? "Oyun bağlı değil."
            : fishing || engine.FishingStatus.Length > 0 ? engine.FishingStatus
            : $"Kapalı. Oltayı kuşan, suya dönük dur, sonra BALIK TUT'a bas ({StartKey}).";
        _fState.ForeColor = !fishing ? Theme.Muted : _fState.Text.Contains("takıldı") ? Theme.Yellow : Theme.Green;
        var (casts, _, _, missed, caught) = engine?.FishCounts ?? default;
        _fTime.Show(engine is { } fe && (fe.Fishing || fe.FishingPaused || fe.FishingTime > TimeSpan.Zero) ? fe.FishingTime.ToString(@"hh\:mm\:ss") : "—");
        double fishHours = engine?.FishingTime.TotalHours ?? 0;
        _fCasts.Show($"{caught:N0}/{casts:N0}", sub: fishHours >= 1 / 30.0 ? $"{caught / fishHours:N0} / saat" : "");
        _fHooked.Show(casts > 0 ? $"%{100.0 * caught / casts:0}" : "—", bar: casts > 0 ? (double)caught / casts : null);
        _fMissed.Show(missed.ToString("N0"));
        _fPulled.Show(engine?.LastPullMs is int ms and > 0 ? $"{ms / 1000.0:0.00} sn" : "—");
        var binsNow = engine?.PullBins() ?? FishPulls.Bins([]);
        var best = BestPull(binsNow);
        _fChart.Show([.. binsNow.Select(b => (b.Name, b.Rate, b.Caught, b.Pulls))], best == null ? -1 : binsNow.IndexOf(best));
        var pulls = engine?.FishLog() ?? [];
        _fPulls.Visible = pulls.Count > 0;
        _fNoPulls.Visible = pulls.Count == 0;
        if (pulls.Count == 0 && _fPulls.Items.Count > 0 || pulls.Count > 0 && (pulls.Count != _fPulls.Items.Count || !Equals(_fPulls.Items[0], pulls[0])))
        {
            _fPulls.BeginUpdate();
            _fPulls.Items.Clear();
            _fPulls.Items.AddRange([.. pulls]);
            _fPulls.EndUpdate();
        }
    }

    private void MaintainGameFocus()
    {
        if (!InputDriver.Enabled || !_profile.KeepInterceptionFocus || _engine is not { } engine
            || ActiveWork == null || (engine.BotRunning && engine.FarmDryRun))
            return;

        var window = engine.Window;
        if (!WindowService.IsAlive(window, out _)) return;
        if (WindowService.IsMinimized(window))
            WindowService.RestoreQuietly(window);
        if (Win32.GetForegroundWindow() != window.Handle)
            Win32.SetForegroundWindow(window.Handle);
    }

    /// <summary>A fish is hooked: the player answers the game's picture question — a sound and the game in front.</summary>
    private void FishQuestionShown(bool showing)
    {
        if (!showing || _engine is not { } engine)
            return;
        System.Media.SystemSounds.Exclamation.Play();
        WriteLog("🎣 Balık takıldı! Oyundaki resim sorusunu cevapla.");
        if (Win32.IsWindow(engine.Window.Handle))
        {
            if (Win32.IsIconic(engine.Window.Handle))
                Win32.ShowWindow(engine.Window.Handle, 9);
            Win32.SetForegroundWindow(engine.Window.Handle);
        }
    }

    /// <summary>A big button's text: the action, its key on the line under it (both centred).</summary>
    private static string Caption(string action, string key) => action + "\n" + key;

    private static string Ago(DateTime at)
    {
        int minutes = (int)(DateTime.Now - at).TotalMinutes;
        return minutes < 1 ? "şimdi" : minutes < 60 ? $"{minutes} dk önce" : minutes < 1440 ? $"{minutes / 60} sa önce" : $"{minutes / 1440} gün önce";
    }


    // ── Helpers ──────────────────────────────────────────────────

    /// <summary>The connection text in the header.</summary>
    private void SetStatus(string text, Color color, bool filled = true)
    {
        _connection.Text = (filled ? "●  " : "○  ") + text;
        _connection.ForeColor = color;
    }


    private void PostUi(Action action)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        // What the engine posts (its events: a stop, a lost capture, a log line) runs guarded: an error in it is told and
        // PARDUS goes on, instead of closing while nobody may be watching.
        try { BeginInvoke(() => Background.Step("Arayüz işlemi", action)); }
        catch (InvalidOperationException) { }
    }

    private void PostLog(string message) => PostUi(() => WriteLog(message));

    private void WriteLog(string message)
    {
        if (IsDisposed)
            return;
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        LogFile.Append(line);
        var entry = LogLine.Of(DateTime.Now, message);
        _logLines.Add(entry);
        // Something not done: kept for the side panel till the user clears it.
        if (_failures.Add(entry.At, message))
            _sidePanel?.Invalidate();
        if (_logLines.Count > 600)
        {
            _logLines.RemoveRange(0, 200);
        }
        _log.Add([LogStory.Of(entry.At, message)]);
        if (entry.Feed)
            _feed.Add(new Feed.Line(entry.At, entry.Tone, entry.Icon, entry.Short));
    }
}
