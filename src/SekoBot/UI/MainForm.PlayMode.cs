namespace SekoBot.UI;

/// <summary>
/// The two ways of playing (the user: "iki ayrı mod"): BELLEK — everything from the game's memory (all the bot can
/// do) — or GÖRÜNTÜ — only from what the screen shows. Asked when PARDUS is opened by hand; switched in the card at
/// the top with the bot stopped. In GÖRÜNTÜ what it doesn't do isn't shown at all, in the window nor in the side panel
/// (the user: "yapmadığımız şeyler gösterilmesin"): PAZAR and BALIKÇILIK, the settings pages that need memory, the
/// EXP / yang / level numbers, the bag, the live map, this run's items.
/// </summary>
internal sealed partial class MainForm
{
    private Card _playModes = null!;
    private NavButton _memoryMode = null!, _screenMode = null!;
    private ProButton _openLiveMap = null!;
    private Panel _chooser = null!;
    private ProButton _chooseMemory = null!, _chooseScreen = null!;
    private Label _chooserLast = null!;
    /// <summary>What the choice hid while it shows (shown again after).</summary>
    private readonly List<Control> _underChooser = [];

    /// <summary>Playing from the picture alone (the GÖRÜNTÜ mode).</summary>
    private bool Vision => _profile.ScreenPlay;

    /// <summary>The settings pages that need memory (not shown in GÖRÜNTÜ): Saldırı, Hedef, Eşya, Alan, Güvenlik · Mola, Pazar.</summary>
    private static readonly int[] MemoryOnlyTabs = [0, 1, 2, 4, 5, 9];

    /// <summary>GÖRÜNTÜ mode's own pages (its Alan and Çanta): not shown in BELLEK.</summary>
    private static readonly int[] VisionOnlyTabs = [VisionAreaTab, VisionBagTab];

    private bool TabUsed(int tab) => Vision ? Array.IndexOf(MemoryOnlyTabs, tab) < 0 : Array.IndexOf(VisionOnlyTabs, tab) < 0;

    // ── The switch in the card at the top ──

    private void BuildPlayModes(Control hero, int right)
    {
        _playModes = new Card { Bounds = new Rectangle(right - 188, 22, 188, 40), BackColor = Theme.Inset, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        hero.Controls.Add(_playModes);
        _memoryMode = new NavButton { Text = "Bellek", Icon = "cog", Segment = true, Bounds = new Rectangle(4, 4, 86, 32), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        _screenMode = new NavButton { Text = "Görüntü", Icon = "eye", Segment = true, Bounds = new Rectangle(92, 4, 92, 32), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        _memoryMode.Click += (_, _) => SetPlayMode(false);
        _screenMode.Click += (_, _) => SetPlayMode(true);
        _playModes.Controls.Add(_memoryMode);
        _playModes.Controls.Add(_screenMode);
        var tips = new ProTip();
        tips.SetToolTip(_memoryMode, "Bellek modu: bot her şeyi oyunun belleğinden okur (tüm özellikler).");
        tips.SetToolTip(_screenMode, "Görüntü modu: bot sadece ekrana bakarak farm yapar.");
        _reloads.Add(() => { if (_settingsCard != null) ApplyPlayMode(); });
    }

    private void SetPlayMode(bool screen)
    {
        if (_profile.ScreenPlay == screen)
            return;
        if (_engine?.BotRunning == true || WaitingToGoOn || _engine?.ScanningMarket == true || _engine?.Fishing == true)
        {
            WriteLog("Mod değiştirmek için önce botu durdur.");
            return;
        }
        _profile.ScreenPlay = screen;
        SaveProfile();
        ApplyPlayMode();
        WriteLog(screen
            ? "👁 GÖRÜNTÜ moduna geçildi: bot sadece ekrana bakarak farm yapar (moba yön tuşlarıyla yürüyüp yanında boşlukla vurur, " +
              "eşyaların yanına gidip Z ile alır, küçük haritadan farm alanında kalır, skilleri çubuktan kullanır, ölünce burada yeniden " +
              "başlar). Bu modda yapılmayanlar gizlendi."
            : "🧠 BELLEK moduna geçildi: bot her şeyi oyunun belleğinden okur.");
    }

    /// <summary>The whole window (and the side panel, by its summary) as the mode is.</summary>
    private void ApplyPlayMode()
    {
        if (_settingsCard == null)
            return;
        bool screen = Vision;
        // The points are read and given through the game's memory only.
        if (_pointsCard.Off != screen)
        {
            _pointsCard.Off = screen;
            if (_pointsCard.Parent is Panel page)
                SettingBoard.Arrange(page);
        }
        // BALIKÇILIK needs memory: its tab hidden (and left if open). PAZAR has its own page in GÖRÜNTÜ (shops read from the screen).
        _modeButtons[FishingMode].Visible = !screen;
        _modeButtons[SettingsMode].Left = screen ? _modeButtons[MarketMode].Right + 2 : _modeButtons[FishingMode].Right + 2;
        _modeButtons[FarmMode].Parent!.Width = _modeButtons[SettingsMode].Right + 4;
        if (screen && _mode is FishingMode && !_inSettings)
            SetMode(FarmMode);
        else
            SetMode(_inSettings ? SettingsMode : _mode, save: false);
    }

    private void ShowPlayMode()
    {
        _memoryMode.Selected = !Vision;
        _screenMode.Selected = Vision;
    }

    /// <summary>The farm page in GÖRÜNTÜ: no item list (the log as wide as the page); the live map drawn from the screen.</summary>
    private void FitVisionLayout(bool farm)
    {
        bool screen = Vision;
        if (!farm)
            return;
        _itemsCard.Visible = !screen;
        if (screen)
        {
            _logCard.Width = _dashBottom.Width;
            _log.Width = _logCard.Width - 2 * _logFarm.Left;
        }
        else
        {
            _logCard.Bounds = _logCardFarm;
            _log.Bounds = _logFarm;
            PlaceLogFilters();
        }
        LayoutRail();
    }

    // ── Asked when PARDUS is opened by hand ──

    private void BuildChooser(int top)
    {
        _chooser = new Panel { Bounds = new Rectangle(0, top, 1180, 760), BackColor = Theme.Background, Visible = false };
        Controls.Add(_chooser);
        Theme.Label(_chooser, "Bot nasıl oynasın?", new Rectangle(0, 70, 1180, 44), 20f, Theme.Text, FontStyle.Bold, ContentAlignment.MiddleCenter);
        Theme.Label(_chooser, "Seçtiğin moda göre PARDUS'un geri kalanı açılır. Sonra en üstteki kartta Bellek | Görüntü ile değiştirebilirsin.",
            new Rectangle(0, 118, 1180, 26), 10f, Theme.Muted, FontStyle.Regular, ContentAlignment.MiddleCenter);
        (ProButton, Card) Choice(int x, string title, string icon, string[] lines, bool screen)
        {
            var card = new Card { Bounds = new Rectangle(x, 180, 440, 380) };
            _chooser.Controls.Add(card);
            Theme.Label(card, title, new Rectangle(28, 26, 384, 36), 16f, Theme.GoldLight, FontStyle.Bold);
            for (int i = 0; i < lines.Length; i++)
                Theme.Label(card, "•  " + lines[i], new Rectangle(28, 78 + i * 40, 384, 38), 10f, Theme.Text);
            var button = new ProButton { Text = title + " ile başla", Icon = icon, Kind = ButtonKind.Gold, Bounds = new Rectangle(28, 304, 384, 50), Font = new Font("Segoe UI", 11f) };
            button.Click += (_, _) => Choose(screen);
            card.Controls.Add(button);
            return (button, card);
        }
        _chooseMemory = Choice(140, "BELLEK", "cog",
        [
            "Oyunun belleğinden okur: en hızlı ve en ayrıntılı.",
            "Farm alanı, grupla toplama, satış ve eşya atma.",
            "Pazar takibi ve balıkçılık.",
            "Oyuncu / GM uyarıları, molalar, yeniden doğma.",
            "EXP, yang ve seviye takibi.",
        ], false).Item1;
        _chooseScreen = Choice(600, "GÖRÜNTÜ", "eye",
        [
            "Sadece ekrana bakar, belleğe dokunmaz.",
            "Mobları toplayıp vurur, skilleri alttaki çubuktan kullanır.",
            "Eşyaları Z ile alır; ölünce burada kalkıp devam eder.",
            "Küçük haritadan yerini bulur, farm alanında kalır.",
            "Satış ve pazar bu modda yok.",
        ], true).Item1;
        _chooserLast = Theme.Label(_chooser, "", new Rectangle(0, 584, 1180, 24), 9f, Theme.Faint, FontStyle.Regular, ContentAlignment.MiddleCenter);
    }

    private void ShowChooser()
    {
        _chooserLast.Text = "Son seçilen: " + (Vision ? "GÖRÜNTÜ" : "BELLEK");
        _chooseMemory.Kind = Vision ? ButtonKind.Ghost : ButtonKind.Gold;
        _chooseScreen.Kind = Vision ? ButtonKind.Gold : ButtonKind.Ghost;
        _body.AutoScrollPosition = Point.Empty;
        _underChooser.Clear();
        foreach (Control c in _body.Controls)
            if (c != _chooser && c.Visible)
            {
                _underChooser.Add(c);
                c.Visible = false;
            }
        _chooser.Bounds = new Rectangle(0, 0, _body.ClientSize.Width, Math.Max(_body.ClientSize.Height, _chooser.Height));
        _chooser.Visible = true;
        _chooser.BringToFront();
        _body.AutoScrollPosition = Point.Empty;
    }

    private void Choose(bool screen)
    {
        _chooser.Visible = false;
        foreach (var c in _underChooser)
            c.Visible = true;
        _underChooser.Clear();
        if (_profile.ScreenPlay != screen)
        {
            _profile.ScreenPlay = screen;
            SaveProfile();
        }
        ApplyPlayMode();
        WriteLog(screen ? "👁 GÖRÜNTÜ modu seçildi: bot sadece ekrana bakarak oynar." : "🧠 BELLEK modu seçildi.");
        if (_profile.MiniMode)
            BeginInvoke(new Action(GoMini));
    }
}
