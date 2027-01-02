using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>The panel's top card, the session's numbers and the tagged log.</summary>
internal sealed partial class MainForm
{
    // ── The top card: the character, how long ──

    private void ShowTop()
    {
        var world = _engine?.World;
        // GÖRÜNTÜ: the name and level read off the character window (C), never from the game's memory.
        string name = (Vision ? _engine?.VisionCharacter?.Name : _engine?.CharacterName) ?? "";
        string initials = new(name.Where(char.IsLetterOrDigit).Take(2).ToArray());
        _avatar.Initials = initials.Length > 0 ? initials.ToUpperInvariant() : "?";
        _avatar.Level = (Vision ? _engine?.VisionCharacter?.Level : world?.Level) ?? 0;
        string title = _engine == null ? "Oyun bağlı değil" : name.Length > 0 ? name : "Karakter okunuyor…";
        if (_heroName.Text != title)
            _heroName.Text = title;
        _heroName.ForeColor = _engine == null ? Theme.Muted : Theme.Text;
        string elapsed = ElapsedNow();
        string time = elapsed.Length > 0 ? elapsed : "--:--";
        if (_timer.Text != time)
            _timer.Text = time;
        _timer.ForeColor = elapsed.Length > 0 ? Theme.Text : Theme.Faint;
        string game = _engine == null ? "Oyunu seç" : name.Length > 0 ? name : "Bağlı";
        if (_gameButton.Text != game)
            _gameButton.Text = game;
    }

    // ── The numbers ──

    private readonly List<double> _expCurve = [];
    private DateTime _expCurveAt = DateTime.MinValue;

    private SekoBot.Bot.RunCurve? _earned;
    private string _earnedFor = "";
    private DateTime _earnedShownAt, _earnedSavedAt;

    /// <summary>The live chart: the counters noted every 10 s, kept on the disk for each character.</summary>
    private void ShowEarned()
    {
        var now = DateTime.Now;
        if (now - _earnedShownAt < TimeSpan.FromSeconds(10))
            return;
        _earnedShownAt = now;
        var e = _engine;
        string name = (Vision ? e?.VisionCharacter?.Name : e?.CharacterName) ?? "";
        string key = name.Length == 0 ? "" : (Vision ? "g-" : "") + SekoBot.Config.CharacterSettings.Fold(name);
        if (key.Length > 0 && key != _earnedFor)
            (_earned, _earnedFor, _earnedSavedAt) = (SekoBot.Bot.RunCurve.Load(key), key, now);
        if (_earned is not { } curve)
            return;
        if (key.Length > 0 && e?.BotRunning == true)
        {
            SekoBot.Bot.RunCurve.Mark? mark = Vision
                ? e.VisionExp is { } exp ? new(now, exp.Gained, 0, e.VisionYang, e.VisionDeaths, 0) : null
                : e.Stats is { Session: { } s } stats ? new(now, s.Exp, s.Kills, s.Yang, stats.Deaths, s.LevelsGained, e.LastShopVisit) : null;
            if (mark != null)
                curve.Note(mark);
            if (now - _earnedSavedAt >= TimeSpan.FromMinutes(1))
            {
                _earnedSavedAt = now;
                curve.Save(key);
            }
        }
        _liveChart.Show(curve.Window(now, LiveChart.Points), now);
    }

    private void ShowNumbers()
    {
        ShowEarned();
        if (Vision)
        {
            ShowVisionNumbers();
            return;
        }
        _kExp.Caption = "SAATTE EXP";
        _kKills.Caption = "ÖLDÜRÜLEN";
        _kYang.Caption = "YANG";
        _kPotion.Caption = "İKSİR";
        var engine = _engine;
        var stats = engine?.Stats;
        var session = stats?.Session;
        var world = engine?.World;
        bool timed = stats != null && stats.BotUptime.TotalMinutes >= 1;
        double hours = Math.Max(1e-6, stats?.BotUptime.TotalHours ?? 0);
        if (engine == null || session == null)
        {
            _expCurve.Clear();
            _kExp.Curve = [];
        }

        // Experience per hour, with a curve of the last hour (one point a minute).
        if (session != null && timed && stats!.BotRunning && DateTime.Now - _expCurveAt >= TimeSpan.FromMinutes(1))
        {
            _expCurveAt = DateTime.Now;
            _expCurve.Add(session.Exp / hours);
            if (_expCurve.Count > 60)
                _expCurve.RemoveAt(0);
            _kExp.Curve = _expCurve.Count >= 2 ? [.. _expCurve] : [];
        }
        string trend = "";
        Color trendColor = Theme.Green;
        if (_expCurve.Count >= 3 && _expCurve[0] > 0)
        {
            double change = (_expCurve[^1] - _expCurve[0]) / _expCurve[0] * 100;
            if (Math.Abs(change) >= 1)
            {
                trend = (change > 0 ? "▲ %" : "▼ %") + Math.Abs(change).ToString("0");
                trendColor = change > 0 ? Theme.Green : Theme.Red;
            }
        }
        _kExp.Show(session != null && timed ? Short((long)(session.Exp / hours)) : "—",
            sub: session != null ? "toplam " + Short(session.Exp) : "", corner: trend, cornerColor: trendColor);

        _kKills.Show(session != null ? session.Kills.ToString("N0") : "—",
            sub: session != null && timed ? (session.Kills / hours).ToString("N0") + " / saat" : "");

        _kYang.Show(session != null ? Short(session.Yang) : "—",
            sub: session != null && timed && session.Yang > 0 ? "+" + Short((long)(session.Yang / hours)) + " / saat" : "",
            subColor: Theme.Green);

        // Potions: the HP ones left against what the bot fills up to; amber when it is time to buy.
        var (hpLeft, mpLeft) = engine?.PotionsLeft() ?? (null, null);
        int upTo = Math.Max(1, _profile.BuyPotionsUpTo), below = _profile.BuyPotionsBelow;
        bool low = _profile.BuyPotions && hpLeft is int h && h < below;
        int used = (session?.HpPotionsUsed ?? 0) + (session?.MpPotionsUsed ?? 0);
        // Which is which, written out (the user: "HP" and "MP" weren't told apart).
        // HP and MP the same size, one a line (the user: HP big, MP small under it; the note didn't fit).
        bool mpLow = _profile.BuyPotions && mpLeft is int m0 && m0 < below;
        _kPotion.ShowLines(
            [("HP", hpLeft is int hp ? hp.ToString("N0") : "—", low ? Theme.Yellow : Theme.Text),
             ("MP", mpLeft is int mp ? mp.ToString("N0") : "—", mpLow ? Theme.Yellow : Theme.Text)],
            bar: hpLeft is int left && _profile.BuyPotions ? Math.Clamp((double)left / upTo, 0, 1) : null,
            corner: low || mpLow ? "azaldı" : used > 0 ? $"{Short(used)} içildi" : "", cornerColor: low || mpLow ? Theme.Yellow : Theme.Faint);
        _kPotion.BarColor = Theme.Yellow;

        // The level: how far, how long to the next one; the deaths in the corner.
        int deaths = stats?.Deaths ?? 0;
        if (world is { Progress: { } progress })
        {
            double percent = 100.0 * progress.Exp / Math.Max(1, progress.Exp + progress.NeedExp);
            string eta = session?.ToLevel is TimeSpan t ? "~" + Duration(t) + " kaldı" : "";
            _kLevel.Caption = $"SEVİYE {world.Level} → {world.Level + 1}";
            _kLevel.Show("%" + percent.ToString("0.0"), sub: eta, bar: percent / 100,
                corner: $"ölüm {deaths}", cornerColor: deaths > 0 ? Theme.Red : Theme.Faint);
        }
        else
        {
            _kLevel.Caption = "SEVİYE";
            _kLevel.Show("—", bar: null, corner: engine != null ? $"ölüm {deaths}" : "", cornerColor: deaths > 0 ? Theme.Red : Theme.Faint);
        }
        _kLevel.BarColor = Theme.Gold;

        // HP / MP as numbers when known (the bars show the share).
        _hpMeter.Detail = engine?.State?.Hp is double hpShare ? $"%{hpShare * 100:0}" : "";
        _targetMeter.Caption = world?.Target is { } target && engine?.State?.TargetHp > 0 ? "Hedef · " + target.Name : "Hedef";
    }

    // ── This computer ──

    private InfoList _machine = null!;
    private string _publicIp = "";

    /// <summary>What the game sees about this computer (from its memory), then what Windows shows.</summary>
    private void ShowMachine()
    {
        if (_machine == null)
            return;
        var rows = new List<InfoList.Row>();
        var seen = _engine?.MachineSeen();
        string gameMac = seen != null ? MachineInfo.Mac(seen.Mac) : "";
        rows.Add(new("OYUNUN GÖRDÜĞÜ", seen == null ? "oyun bağlı değil" : "oyunun belleğinden", Caption: true));
        if (seen != null)
        {
            var nets = MachineInfo.Networks();
            var card = nets.FirstOrDefault(n => gameMac.Length > 0 && n.Mac == gameMac);
            rows.Add(new("MAC adresi", gameMac.Length > 0 ? gameMac + (card.Name != null ? "  ·  " + card.Name : "") : "—", Theme.GoldLight));
            rows.Add(new("Konum / IP", seen.LocationIp.Length > 0 ? seen.LocationIp : "— (oyun bu alanı doldurmamış)"));
            rows.Add(new("Sunucu", seen.Server.Length > 0 ? seen.Server + (seen.ServerIp.Length > 0 ? "  ·  " + seen.ServerIp : "") : "—"));
            rows.Add(new("Oyun sürümü · dil", string.Join("  ·  ", new[] { seen.Version, seen.Language }.Where(x => x.Length > 0))));
        }
        rows.Add(new("WINDOWS'UN GÖSTERDİĞİ", "", Caption: true));
        rows.Add(new("Bilgisayar adı", Environment.MachineName));
        rows.Add(new("Windows", MachineInfo.Windows()));
        rows.Add(new("İşlemci", MachineInfo.Processor()));
        rows.Add(new("Bellek (RAM)", MachineInfo.Memory()));
        rows.Add(new("Ekran kartı", MachineInfo.Graphics()));
        rows.Add(new("Ekran", MachineInfo.Screens()));
        foreach (var (name, mac, ips) in MachineInfo.Networks())
            rows.Add(new("Ağ kartı", $"{mac}  ·  {ips}  ·  {name}" + (mac == gameMac && gameMac.Length > 0 ? "  ★ oyunun gördüğü" : ""),
                mac == gameMac && gameMac.Length > 0 ? Theme.GoldLight : null));
        rows.Add(new("Dış IP (internetin gördüğü)", _publicIp.Length > 0 ? _publicIp : "\"Dış IP'yi göster\"e bas"));
        _machine.Show(rows);
    }

    // ── Windows of their own: the live map, the game's picture, the computer ──

    private SideWindow? _mapWindow, _viewWindow, _machineWindow;
    private LiveMap? _liveMap;
    private readonly System.Windows.Forms.Timer _mapTimer = new() { Interval = 250 };

    private bool GameViewShown => _viewWindow is { Visible: true, WindowState: not FormWindowState.Minimized };

    private static void Bring(Form window)
    {
        if (!window.Visible)
            window.Show();
        if (window.WindowState == FormWindowState.Minimized)
            window.WindowState = FormWindowState.Normal;
        window.Activate();
    }

    private void OpenLiveMap()
    {
        if (_mapWindow == null)
        {
            var window = _mapWindow = new SideWindow("Canlı harita", new Size(760, 760));
            _liveMap = new LiveMap(() => _engine, () => _profile, () => Vision) { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9f) };
            var bar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Theme.Rail };
            ProButton Tool(string text, string icon, int x, int width, Action click)
            {
                var button = new ProButton { Text = text, Icon = icon, Kind = ButtonKind.Ghost, Bounds = new Rectangle(x, 8, width, 32), Font = new Font("Segoe UI", 8.5f) };
                button.Click += (_, _) => click();
                bar.Controls.Add(button);
                return button;
            }
            ProButton? whole = null;
            whole = Tool("Tüm harita", "map", 10, 150, () =>
            {
                _liveMap.ToggleWhole();
                whole!.Text = _liveMap.Whole ? "Çevrem" : "Tüm harita";
            });
            Tool("Ortala", "target", 168, 110, () => { _liveMap.CenterOnMe(); whole.Text = "Tüm harita"; });
            Tool("Yakınlaştır", "plus", 286, 130, () => _liveMap.ZoomBy(0.75));
            Tool("Uzaklaştır", "min", 424, 130, () => _liveMap.ZoomBy(1.33));
            // Obstacles put / taken away with the mouse (the bot marks none itself).
            var obstacles = Tool("Engel düzenle", "alert", 562, 150, () =>
_liveMap.EditObstacles = !_liveMap.EditObstacles); // the button follows EditingChanged
            _liveMap.ObstacleEdited += ObstacleLog;
            _liveMap.RouteNote += WriteLog;
            _liveMap.EventsToggled += SaveProfile;
            _liveMap.EditingChanged += () =>
            {
                obstacles.Text = _liveMap.EditObstacles ? "Düzenlemeyi bitir" : "Engel düzenle";
                obstacles.Kind = _liveMap.EditObstacles ? ButtonKind.Amber : ButtonKind.Ghost;
                obstacles.Invalidate();
                EditingMaps();
            };
            var counts = new Label
            {
                Text = "", ForeColor = Theme.Muted, BackColor = Theme.Rail, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), AutoSize = false,
                Bounds = new Rectangle(720, 8, 240, 32), TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Left,
            };
            bar.Controls.Add(counts);
            bar.Resize += (_, _) => counts.Width = Math.Max(60, bar.ClientSize.Width - counts.Left - 12);
            bar.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Theme.Border });
            window.Controls.Add(_liveMap);
            window.Controls.Add(bar);
            _mapTimer.Tick += (_, _) => Background.Step("Canlı harita", () =>
            {
                if (!window.Visible || window.WindowState == FormWindowState.Minimized)
                    return;
                _liveMap.Invalidate();
                if (counts.Text != _liveMap.Counts)
                    counts.Text = _liveMap.Counts;
            });
            window.VisibleChanged += (_, _) => { if (window.Visible) _mapTimer.Start(); else _mapTimer.Stop(); };
        }
        Bring(_mapWindow);
    }

    private void OpenGameView()
    {
        if (_viewWindow == null)
        {
            var window = _viewWindow = new SideWindow("Oyun görüntüsü", new Size(960, 560));
            window.Controls.Add(_preview);
            // The picture is taken from the game only while this window shows (lighter for the computer otherwise).
            window.VisibleChanged += (_, _) => _engine?.ShowingPreview(GameViewShown);
            window.Resize += (_, _) => _engine?.ShowingPreview(GameViewShown);
        }
        Bring(_viewWindow);
    }

    /// <summary>The network card's MAC address under the connection's IP (the user 2027-01-01: "oraya mac bilgileri de yazsın").</summary>
    private static void AddCard(List<StatusSummary.Tile> tiles, SekoBot.Native.ConnectionWatch link)
    {
        if (link.Card is var (name, mac))
            tiles.Add(new(SidePanel.CardCaption, mac, name, Icon: "screen"));
    }

    private void OpenMachineWindow()
    {
        if (_machineWindow == null)
        {
            var window = _machineWindow = new SideWindow("Bilgisayar bilgileri", new Size(820, 620));
            var bar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Theme.Rail };
            var refresh = new ProButton { Text = "Yenile", Icon = "refresh", Kind = ButtonKind.Ghost, Bounds = new Rectangle(12, 9, 110, 30), Font = new Font("Segoe UI", 8.5f) };
            var publicIp = new ProButton { Text = "Dış IP'yi göster", Icon = "globe", Kind = ButtonKind.Ghost, Bounds = new Rectangle(130, 9, 170, 30), Font = new Font("Segoe UI", 8.5f) };
            bar.Controls.Add(refresh);
            bar.Controls.Add(publicIp);
            var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Background, Padding = new Padding(16) };
            Theme.DarkScrollBars(page);
            _machine = new InfoList { Location = new Point(16, 12), Width = 770, Font = new Font("Segoe UI", 9f), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            page.Controls.Add(_machine);
            window.Controls.Add(page);
            window.Controls.Add(bar);
            refresh.Click += (_, _) => ShowMachine();
            publicIp.Click += async (_, _) =>
            {
                publicIp.Enabled = false;
                _publicIp = "soruluyor…";
                ShowMachine();
                _publicIp = await MachineInfo.PublicIpAsync();
                publicIp.Enabled = true;
                ShowMachine();
            };
        }
        ShowMachine();
        Bring(_machineWindow);
    }

    // ── The log ──

    /// <summary>A line of the log with its tag (what kind of thing happened).</summary>
    internal sealed record LogLine(DateTime At, string Tag, Tone Tone, string Icon, string Kind, string Text, bool Feed)
    {
        /// <summary>The line without its leading emoji, short (for "ŞİMDİ").</summary>
        public string Short
        {
            get
            {
                string t = Text.TrimStart();
                int i = 0;
                while (i < t.Length && !char.IsLetterOrDigit(t[i]) && t[i] != '"' && t[i] != '(')
                    i++;
                t = t[i..].Trim();
                return t.Length > 90 ? t[..90] + "…" : t;
            }
        }

        public static LogLine Of(DateTime at, string text)
        {
            // Not a death (the "Ölümcül Plaka Zırh"), not stuck (the mobs "peşe takılıyor").
            string l = text.ToLower(new System.Globalization.CultureInfo("tr-TR")).Replace("ölümcül", "").Replace("peşe takıl", "");
            // A run's sum tells its deaths too: red only with one ("… · 0 ölüm" of a good run stood red).
            l = System.Text.RegularExpressions.Regex.Replace(l, @"(?<!\d)0 ölüm", "");
            bool Has(params string[] words) => words.Any(l.Contains);
            if (Has("💀", "ölüm") || (l.Contains("öldü") && !l.Contains("öldür"))) // not "… öldürdü!" of the game's chat
                return new(at, "ÖLÜM", Tone.Red, "skull", "dead", text, true);
            if (Has("💰", "satış", "satıldı", "iksir alındı", "satıcı"))
                return new(at, "SATIŞ", Tone.Green, "coin", "sell", text, true);
            if (Has("⚠", "uyarı", "takıl", "okunamı", "bulunamadı", "yazılamadı", "vazgeç", "hata", "exp gelmiyor"))
                return new(at, "UYARI", Tone.Amber, "alert", "warn", text, true);
            if (Has("seviye atla", "⬆", "yeni seviye"))
                return new(at, "SEVİYE", Tone.Gold, "spark", "level", text, true);
            if (Has("kanal"))
                return new(at, "KANAL", Tone.Blue, "swap", "channel", text, true);
            if (Has("🌐", "sunucu"))
                return new(at, "SUNUCU", Tone.Blue, "globe", "info", text, false);
            if (Has("yürü", "alana dön", "yol üzerinden", "yola"))
                return new(at, "YOL", Tone.Violet, "walk", "path", text, false);
            if (Has("grup", "toplandı", "mob"))
                return new(at, "FARM", Tone.Gold, "bolt", "farm", text, Has("toplandı"));
            return new(at, "BİLGİ", Tone.Neutral, "check", "info", text, false);
        }
    }

    private readonly List<LogLine> _logLines = [];
    /// <summary>What failed lately (the side panel's red card), kept in a file over restarts.</summary>
    private readonly FailureList _failures = new(Path.Combine(SekoBot.Config.ProfileStore.Directory, "hatalar.json"));

    /// <summary>
    /// The log's filters at the right end of its caption line, each as wide as its word needs: on the narrow card of the
    /// PAZAR and BALIKÇILIK pages they ran over "GÜNLÜK" (the user saw it). A card too narrow for both gives them a line
    /// of their own under the caption, the lines under that.
    /// </summary>
    private void PlaceLogFilters()
    {
        if (_logFilters is not { Length: > 0 } filters || filters.Any(f => f is null) || _log is null || _logCard.Width < 60 || _logFarm.Width == 0)
            return;
        var row = _logCard.CaptionRow;
        int line = _logCard.Font.Height;
        int captionEnd;
        using (var caption = new Font("Segoe UI", Math.Max(6f, _logCard.Font.Size * 0.82f), FontStyle.Bold))
            captionEnd = row.X + caption.Height + TextRenderer.MeasureText(_logCard.Caption, caption).Width;
        int[] words;
        using (var bold = new Font(filters[0].Font, FontStyle.Bold))
            words = [.. filters.Select(f => TextRenderer.MeasureText(f.Text, bold, Size.Empty, TextFormatFlags.NoPrefix).Width)];
        int gap = Math.Max(2, line / 6), end = _logCard.Width - Math.Max(6, line * 2 / 3);
        int height = (int)(filters[0].Font.Height * 1.75f);
        int Wide(int pad) => words.Sum() + words.Length * pad + (words.Length - 1) * gap;
        int roomy = (int)(line * 1.35f), least = line / 3, beside = end - captionEnd - line / 2;
        bool under = Wide(least) > beside;
        int top = under ? row.Bottom - line / 4 : Math.Max(2, (row.Height - height) / 2);
        int space = under ? 2 * end - _logCard.Width : beside;
        // A line of their own: shared out evenly over the card's width.
        int pad = under ? (space - words.Sum() - (words.Length - 1) * gap) / words.Length : Math.Min(roomy, (space - words.Sum() - (words.Length - 1) * gap) / words.Length);
        int left = under ? _logCard.Width - end : end - Wide(pad);
        for (int i = 0; i < filters.Length; i++)
        {
            filters[i].Bounds = new Rectangle(left, top, words[i] + pad, height);
            left += words[i] + pad + gap;
        }
        int bottom = _logCard.Height - (_logCardFarm.Height - _logFarm.Bottom);
        int from = under ? top + height + gap : _logFarm.Top;
        _log.Bounds = new Rectangle(_log.Left, from, _log.Width, Math.Max(20, bottom - from));
    }

    private void FilterLog(string name)
    {
        foreach (var button in _logFilters)
            button.Selected = (string?)button.Tag == name;
        _log.Show(LogFilter.All.First(f => f.Name == name), details: false, "");
    }

    // ── "DURUM": what the bot does now and six tiles ──

    private void ShowSummary()
    {
        var summary = SummaryNow();
        _summary.Show(summary.Now, summary.NowTone, summary.Tiles);
    }

    /// <summary>What the bot does now and the six tiles (the panel's card and the side panel beside a single game).</summary>
    private SidePanel.Summary SummaryNow()
    {
        var e = _engine;
        var world = e?.World;
        var stats = e?.Stats;
        var session = stats?.Session;
        double hours = stats?.BotUptime.TotalHours ?? 0;
        bool onLogin = world != null && BotEngine.IsLoginScreen(world.MapName);
        bool inGame = world != null && world.MapName.Length > 0 && !onLogin && !world.MapName.StartsWith('_');
        // GÖRÜNTÜ: the game's memory not read, so whether it is in the game not known from there (it said "Oyun yükleniyor").
        bool visionFarm = Vision && MiniMode() is not FishingMode;

        // What it does now.
        (string now, Tone tone) = e == null ? GoingBack ? ("⏳ Oyun açılıyor; girilince devam edilecek", Tone.Amber) : ("Oyun bağlı değil", Tone.Neutral)
            : _rest == RestStage.Resting ? ($"☕ Çıkış molası: {Math.Max(1, (int)Math.Ceiling((_restUntil - DateTime.Now).TotalMinutes))} dk sonra yeniden girilecek", Tone.Amber)
            : _rest is RestStage.Quieting or RestStage.LoggingOut ? ("☕ Çıkış molasına hazırlanıyor", Tone.Amber)
            : WaitingToGoOn || GoingBack ? (WaitingText(), Tone.Amber)
            : _afterUpdateWaits && !e.BotRunning && !e.Fishing && !e.ScanningMarket ? ("⏳ Güncellendi; birazdan kaldığı yerden devam edilecek", Tone.Amber)
            : !visionFarm && onLogin ? ("Oyun giriş ekranında", Tone.Amber)
            : !visionFarm && !inGame ? ("Oyun yükleniyor", Tone.Amber)
            : e.BotRunning ? (e.ActivityText, Tone.Green)
            : e.Fishing ? ("🎣 Balık tutuluyor", Tone.Blue)
            : e.ReadingStall ? (e.StallStatus, Tone.Blue)
            : Vision && MiniMode() == MarketMode ? (e.StallStatus.Length > 0 ? e.StallStatus : "Pazar: dükkân okunmuyor", Tone.Neutral)
            : e.ScanningMarket ? (e.MarketRound switch
                {
                    { NextAt: DateTime next } => $"🔁 {e.MarketCounts.Round}. tur bitti · yeni tur {MarketBoard.Span(next - DateTime.Now)} sonra",
                    { LastShop.Length: > 0 } r => $"🛒 {(e.MarketWatching ? $"{r.Round}. tur · " : "")}son okunan: {r.LastShop}",
                    _ => "🛒 Pazar taranıyor",
                }, Tone.Blue)
            : MiniMode() == MarketMode ? (e.MarketStatus.Length > 0 ? e.MarketStatus : "Pazar takibi duruyor", Tone.Neutral)
            : MiniMode() == FishingMode ? (e.FishingStatus.Length > 0 ? e.FishingStatus : "Balık tutma kapalı", Tone.Neutral)
            : _stopReason is { Length: > 0 } reason ? (reason, Tone.Amber) : ("Bot duruyor", Tone.Neutral);
        // The market watch and fishing: their own numbers, not the farm's (the user: "pazarda hâlâ farm bilgileri çıkıyor").
        if (e != null && MiniMode() is MarketMode or FishingMode && !Vision)
            return WorkSummary(e, now, tone, world, inGame);
        if (Vision)
            return VisionSummary(e, now, tone);

        var tiles = new List<StatusSummary.Tile>();
        // The bag: free places, what was sold this run.
        int? free = inGame ? world!.Progress?.FreeSlots() : null;
        int sold = e?.SessionItems?.Rows().Sum(r => r.Sold) ?? 0;
        int slots = inGame && world!.Progress is { } bag ? bag.InventoryEnd - SekoBot.Memory.CharacterProgress.FirstBagSlot + 1 : 0;
        tiles.Add(new("ÇANTA", free is int f ? $"{f} boş yer" : "—", sold > 0 ? $"{sold:N0} eşya satıldı" : slots > 0 ? $"{slots} yerden" : "",
            free is <= 4 ? Tone.Amber : Tone.Neutral, free is int f2 && slots > 0 ? Math.Clamp(1 - (double)f2 / slots, 0, 1) : null, "bag"));
        // The potions: how long the HP ones last at this run's pace.
        var (hp, mp) = inGame ? e!.PotionsLeft() : (null, null);
        int used = session?.HpPotionsUsed ?? 0;
        string lasts = "—";
        var lastsTone = Tone.Neutral;
        if (hp is int h && hours >= 1 / 6.0 && used > 0)
        {
            var left = TimeSpan.FromHours(h / (used / hours));
            lasts = left.TotalHours >= 48 ? "2 günden fazla" : "~" + Duration(left);
            if (left.TotalHours < 1)
                lastsTone = Tone.Amber;
        }
        else if (hp is int)
            lasts = "ölçülüyor";
        tiles.Add(new("İKSİR YETER", lasts, hp is int || mp is int ? $"HP {hp?.ToString("N0") ?? "—"} · MP {mp?.ToString("N0") ?? "—"}" : "", lastsTone, Icon: "flask"));
        if (TurnTile() is { } turn)
            tiles.Add(turn);
        // The break out of the game.
        if (!_profile.LogoutBreaks)
            tiles.Add(new("ÇIKIŞ MOLASI", "Kapalı", "ayarlardan açılır", Icon: "pause"));
        else if (_rest == RestStage.Resting)
            tiles.Add(new("ÇIKIŞ MOLASI", "Molada", $"{Math.Max(1, (int)Math.Ceiling((_restUntil - DateTime.Now).TotalMinutes))} dk kaldı · {_restUntil:HH:mm}'de devam", Tone.Amber,
                Math.Clamp(1 - (_restUntil - DateTime.Now).TotalMinutes / Math.Max(1, _profile.LogoutRestMin), 0, 1), "pause"));
        else
        {
            int toGo = Math.Max(0, (int)Math.Ceiling(_profile.LogoutPlayMin - _played.TotalMinutes));
            tiles.Add(new("ÇIKIŞ MOLASI", _rest == RestStage.None ? $"{toGo} dk sonra" : "Hazırlanıyor", $"{_profile.LogoutRestMin} dk oyundan çıkış", Tone.Neutral,
                Math.Clamp(_played.TotalMinutes / Math.Max(1, _profile.LogoutPlayMin), 0, 1), "pause"));
        }
        // Where (while farming: in the area or not, how far from its middle), who is around.
        var area = inGame ? e!.AreaDistance : null;
        bool outside = area is { Leash: > 0 } a0 && a0.Metres > a0.Leash;
        string where = area is { } a
            ? (a.Leash > 0 ? (outside ? "alan dışı" : "alanda") + " · " : "") + $"merkeze {a.Metres:0} m"
            : inGame ? string.Join(" · ", new[] { MapNames.Kingdom(world!.MapName), world.Server, world.Channel > 0 ? $"Kanal {world.Channel}" : "" }.Where(x => x.Length > 0)) : "";
        tiles.Add(new("KONUM", inGame ? MapNames.Name(world!.MapName) : "—", where, outside ? Tone.Amber : Tone.Neutral, Icon: "pin"));
        int players = inGame ? world!.OtherPlayers : 0;
        int mobs = inGame ? world!.Mobs.Count(m => m.Hp > 0) : 0;
        tiles.Add(new("YAKINDA", inGame ? $"{players} oyuncu" : "—", inGame ? $"{mobs} mob" : "", players > 0 ? Tone.Amber : Tone.Neutral, Icon: "eye"));
        // The connection: the delay to the game's server, this computer's internet address, the server's.
        if (_link is { } link)
        {
            int? ms = inGame ? link.PingMs : null;
            var (words, bars, level) = SekoBot.Native.ConnectionWatch.Quality(ms);
            // Only this computer's address (the user: "en azından kendi ip mizi görelim"); the server's left out.
            string address = link.PublicIp.Length > 0 ? "IP " + link.PublicIp : "";
            tiles.Add(new("BAĞLANTI", ms is int m ? $"{m} ms · {words}" : inGame ? "ölçülüyor" : "—", address,
                level switch { 3 => Tone.Red, 2 => Tone.Amber, _ => Tone.Neutral }, ms != null ? bars : null, "globe"));
            AddCard(tiles, link);
        }
        // The run's goal (set on Güvenlik · Mola).
        if (GoalTile() is { } goal)
            tiles.Add(goal);
        // This session.
        int deaths = stats?.Deaths ?? 0;
        tiles.Add(new("BU OTURUM", e != null && session != null ? $"{deaths} ölüm" : "—",
            session != null ? $"{session.Kills:N0} mob · {Short(session.Yang)} yang" : "", deaths > 0 ? Tone.Red : Tone.Neutral, Icon: "skull"));
        // The run in big numbers (the side panel's top card).
        var run = session == null ? null : new List<(string, string, Tone)>
        {
            ("MOB", session.Kills.ToString("N0"), Tone.Neutral),
            ("EXP", Short(session.Exp), Tone.Neutral),
            ("YANG", Short(session.Yang), Tone.Neutral),
            ("ÖLÜM", deaths.ToString("N0"), deaths > 0 ? Tone.Red : Tone.Neutral),
        };
        string runTime = stats is { } st && (e!.BotRunning || WaitingToGoOn || st.BotUptime > TimeSpan.Zero) && session != null ? Duration(st.BotUptime) : "";
        string pace = session != null && hours >= 1 / 30.0
            && session.LevelsGained > 0 ? $"+{session.LevelsGained} seviye" : "";
        // Each number per hour, under it.
        List<string> rates = session != null && hours >= 1 / 30.0
            ? [$"{session.Kills / hours:N0}/sa", $"{Short((long)(session.Exp / hours))}/sa", $"{Short((long)(session.Yang / hours))}/sa", ""] : [];
        // The chips under EXP: what the cards below don't show (the yang, what is to go, the last market visit).
        var bagView = inGame ? e!.BagView() : null;
        string lastShop = e?.LastShopVisit is DateTime visit ? $"son market {Ago(DateTime.Now - visit)}" : "markete gidilmedi";
        var chips = new List<(string, string)>
        {
            ("YANG", inGame && world!.Progress is { } money ? Short(money.Yang) : "—"),
            ("SAT · AT", bagView is { } bv ? $"{bv.Sell} · {bv.Throw}" : "—"),
            ("SON MARKET", e?.LastShopVisit is DateTime at ? Ago(DateTime.Now - at) : "—"),
        };
        // What needs the user's eye (two at most; nothing when all is well).
        // Each with the settings page it opens when clicked (-1: none).
        var alerts = new List<(string, Tone, int)>();
        if (inGame && free is int bagFree)
        {
            if (bagFree <= 0 && e!.BagStuck)
                alerts.Add(("Çanta dolu, atılacak / satılacak eşya yok", Tone.Red, 2));
            else if (e!.BagStuck)
                alerts.Add(($"Çantada {bagFree} yer kaldı, atılacak / satılacak eşya yok", Tone.Amber, 2));
        }
        if (inGame && e!.PotionYangShort)
            alerts.Add(("İksir azaldı ama yang yetmiyor (en az 3.000)", Tone.Amber, 3));
        else if (lastsTone == Tone.Amber)
            alerts.Add(("İksir 1 saatten az yetecek", Tone.Amber, 3));
        if (inGame && _link is { PingMs: int pingNow } && SekoBot.Native.ConnectionWatch.Quality(pingNow).Item3 >= 3)
            alerts.Add(($"Bağlantı kötü ({pingNow} ms)", Tone.Red, -1));
        return new SidePanel.Summary(now, tone, tiles, runTime, run, pace)
        {
            InputMode = InputModeDisplay,
            Chips = chips,
            Rates = rates,
            BagView = bagView is { } view && free is int ff ? new SidePanel.Bag(view.Slots, ff, view.Sell, view.Throw, lastShop) { Items = view.Items } : null,
            Alerts = alerts,
            ExpHistory = ExpHistory(session?.Exp),
            Bonus = e?.Bonus is { } bonus && (bonus.Exp > 0 || bonus.Item.Length > 0)
                ? new("BONUS", bonus.Value, bonus.Note, bonus.Item.Length > 0 && bonus.Count <= BonusWatch.Few ? Tone.Amber : Tone.Neutral, Icon: "spark") : null,
            PullMax = _profile.PullMaxMobs,
            Attack = _profile.Attack,
        };
    }

    // ── The GÖRÜNTÜ mode: only what it does (what the screen shows, what it counted) ──

    private void ShowVisionNumbers()
    {
        var e = _engine;
        var stats = e?.Stats;
        double hours = stats?.BotUptime.TotalHours ?? 0;
        int deaths = e?.VisionDeaths ?? 0;
        // The EXP by the character window (C) read once a minute (the kills by the picture were not right).
        var exp = e?.VisionExp;
        _kExp.Caption = "KAZANILAN EXP";
        _kExp.Curve = [];
        _kExp.Show(exp != null ? exp.Gained.ToString("N0") : "—",
            sub: exp?.PerHour is double perHour ? $"{perHour:N0} / saat" + (exp.ToLevel is { } left ? $" · seviyeye ~{SekoBot.Bot.VisionExpMeter.Span(left)}" : "")
                : exp?.Last is { } sheet ? $"seviyeye {sheet.Needed:N0} EXP" : "bot çalışınca ölçülür");
        _kKills.Caption = "ÖLÜM";
        _kKills.Show(e != null ? deaths.ToString("N0") : "—", sub: deaths > 0 ? "yeniden başlandı" : "", valueColor: deaths > 0 ? Theme.Red : null);
        _kYang.Caption = "ÇANTA";
        var (bag, bagSub, bagFull) = BagWords(e);
        _kYang.Show(bag, sub: bagSub, subColor: Theme.Muted, valueColor: bagFull ? Theme.Yellow : null);
        var state = e?.State;
        _kPotion.Caption = "CAN · MANA";
        // The potions left (counted on the inventory's pages) in the corner; amber when it is time to buy.
        var (hpLeft, mpLeft) = e?.VisionPotionsLeft ?? (null, null);
        bool potLow = _profile.BuyPotions && (hpLeft < _profile.BuyPotionsBelow || mpLeft < _profile.BuyPotionsBelow);
        _kPotion.ShowLines(
            [("HP", state?.Hp is double hp ? $"%{hp * 100:0}" : "—", Theme.Text),
             ("MP", state?.Mp is double mp ? $"%{mp * 100:0}" : "—", Theme.Text)],
            bar: state?.Hp,
            corner: hpLeft is int hl ? $"iksir {hl:N0}" + (mpLeft is int ml ? $" / {ml:N0}" : "") : "",
            cornerColor: potLow ? Theme.Yellow : Theme.Faint);
        _kPotion.BarColor = Color.FromArgb(255, 79, 96);
        long yang = e?.VisionYang ?? 0;
        int items = e?.VisionItems ?? 0;
        _kLevel.Caption = "YANG";
        _kLevel.Show(e != null ? yang.ToString("N0") : "—", sub: e != null ? $"{items:N0} eşya toplandı" : "", bar: null);
        _hpMeter.Detail = state?.Hp is double hpShare ? $"%{hpShare * 100:0}" : "";
        _targetMeter.Caption = "Hedef";
    }

    private SidePanel.Summary VisionSummary(BotEngine? e, string now, Tone tone)
    {
        var stats = e?.Stats;
        double hours = stats?.BotUptime.TotalHours ?? 0;
        int deaths = e?.VisionDeaths ?? 0;
        bool full = e?.VisionBagFull == true;
        var (bag, bagSub, bagFull) = BagWords(e);
        var rows = e?.VisionItemRows() ?? [];
        var tiles = new List<StatusSummary.Tile>
        {
            new("ÇANTA", bag, bagSub, bagFull ? Tone.Amber : Tone.Neutral, Icon: "bag"),
            new("BU OTURUM", e != null ? $"{e.VisionExp.Gained:N0} EXP" : "—",
                e == null ? "" : (e.VisionExp.PerHour is double rate ? $"saatte {rate:N0} · " : "") + $"{deaths} ölüm", deaths > 0 ? Tone.Red : Tone.Neutral, Icon: "skull"),
            // The potions and the yang are in the chips on top (the same numbers twice made the panel crowded).
        };
        if (_link is { } link)
        {
            var (words, bars, level) = SekoBot.Native.ConnectionWatch.Quality(link.PingMs);
            tiles.Add(new("BAĞLANTI", link.PingMs is int m ? $"{m} ms · {words}" : "—", link.PublicIp.Length > 0 ? "IP " + link.PublicIp : "",
                level switch { 3 => Tone.Red, 2 => Tone.Amber, _ => Tone.Neutral }, link.PingMs != null ? bars : null, "globe"));
            AddCard(tiles, link);
        }
        string runTime = stats is { } st && (e!.BotRunning || st.BotUptime > TimeSpan.Zero) ? Duration(st.BotUptime) : "";
        var run = e == null ? null : new List<(string, string, Tone)>
        {
            ("EXP", e.VisionExp.Gained.ToString("N0"), Tone.Neutral),
            ("SAATTE", e.VisionExp.PerHour is double expRate ? expRate.ToString("N0") : "—", Tone.Neutral),
            ("ÖLÜM", deaths.ToString("N0"), deaths > 0 ? Tone.Red : Tone.Neutral),
            ("EŞYA", e.VisionItems.ToString("N0"), Tone.Neutral),
        };
        var alerts = new List<(string, Tone, int)>();
        if (full)
            alerts.Add(("Çanta dolu: sakin bir anda botun topladığı eşyalar satılacak / atılacak", Tone.Amber, -1));
        if (e?.VisionPotionsLeft.Hp is int hpLow && _profile.BuyPotions && hpLow < _profile.BuyPotionsBelow)
            alerts.Add(($"Can iksiri azaldı ({hpLow:N0}): satıcıdan alınacak", Tone.Amber, 3));
        return new SidePanel.Summary(now, tone, tiles, runTime, run, "")
        {
            InputMode = InputModeDisplay,
            // The three chips: what the cards below don't show (the run card has the EXP, the bag card the slots).
            Chips = [("ÇANTA", e == null || e.VisionBagFree < 0 ? "—" : e.VisionBagFull ? "Dolu" : $"{e.VisionBagFree} boş"),
                     ("İKSİR HP · MP", e?.VisionPotionsLeft is (int chipHp, var chipMp) ? $"{chipHp:N0} · " + (chipMp is int m2 ? m2.ToString("N0") : "—") : "—"),
                     // Not the yang the character has: what this run picked up (the chat's "… Yang Kazandın").
                     ("YANG KAZANCI", e != null ? e.VisionYang.ToString("N0") : "—")],
            Alerts = alerts,
            Failures = _failures.Items(),
            Vision = true,
            // The bag slot by slot as the inventory showed it, with the items picked up since put where the game puts them.
            BagView = e?.VisionBagSlots is { } slots && e.VisionBagFree >= 0
                ? new SidePanel.Bag(slots, e.VisionBagFree, 0, 0, "") { Pictures = e.VisionBagPictures, Items = e.VisionBagItems() }
                : null,
        };
    }

    /// <summary>
    /// The bag as the inventory showed it ("12 boş yer", when looked at); "Dolu" when the chat said so after that.
    /// </summary>
    private static (string Value, string Sub, bool Full) BagWords(BotEngine? e)
    {
        if (e == null)
            return ("—", "", false);
        int free = e.VisionBagFree;
        string when = e.VisionBagSeenAt is DateTime at ? "envanterden · " + Ago(DateTime.Now - at) : "";
        if (e.VisionBagFull)
            return ("Dolu", "eşyalara gidilmiyor", true);
        if (free < 0)
            return ("—", "envantere henüz bakılmadı", false);
        return (free == 0 ? "Dolu" : $"{free} boş yer", when, free <= 4);
    }

    /// <summary>"12 dk önce", "1 sa 5 dk önce", "az önce".</summary>
    private static string Ago(TimeSpan span) =>
        span.TotalMinutes < 1 ? "az önce" : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} dk önce" : $"{(int)span.TotalHours} sa {span.Minutes} dk önce";

    /// <summary>The run's EXP read every 30 s over the last hour (the side panel's chart).</summary>
    private readonly Queue<(DateTime At, long Exp)> _expHour = new();

    /// <summary>EXP gained in each 5 minutes of the last hour, oldest first (12 bars; a new run starts them anew).</summary>
    private IReadOnlyList<long> ExpHistory(long? exp)
    {
        var now = DateTime.Now;
        if (exp is not long total || _engine?.BotRunning != true)
        {
            if (exp == null) _expHour.Clear();
            return [];
        }
        if (_expHour.Count > 0 && total < _expHour.Last().Exp)
            _expHour.Clear(); // a new run
        if (_expHour.Count == 0 || now - _expHour.Last().At >= TimeSpan.FromSeconds(30))
            _expHour.Enqueue((now, total));
        while (_expHour.Count > 1 && now - _expHour.Peek().At > TimeSpan.FromMinutes(61))
            _expHour.Dequeue();
        var samples = _expHour.ToList();
        var bars = new long[12];
        for (int i = 0; i < 12; i++)
        {
            var from = now - TimeSpan.FromMinutes(5 * (12 - i));
            var to = from + TimeSpan.FromMinutes(5);
            var inside = samples.Where(x => x.At >= from && x.At <= to).ToList();
            // From the last read before the bar to the last one in it (the gain inside these 5 minutes).
            var before = samples.LastOrDefault(x => x.At < from);
            long start = before.At != default ? before.Exp : inside.FirstOrDefault().Exp;
            bars[i] = inside.Count > 0 ? Math.Max(0, inside.Last().Exp - start) : 0;
        }
        return bars;
    }

    /// <summary>The side panel's DURUM for the market watch or fishing: their numbers on top, where and the connection under.</summary>
    private (DateTime At, string Map, List<MarketBoard.Want> Wants, List<MarketBoard.Mover> Down, List<MarketBoard.Mover> Up,
        int OnMap, int Never, DateTime? Oldest, int Shops, int Items, List<MarketBoard.Hot> Hot,
        List<MarketBoard.SoldNow> Sold, List<MarketSale> Changes, List<MarketBoard.Seller> Sellers, List<MarketBoard.BagLine> Bag) _boardCache;

    /// <summary>The market watch at a glance (see <see cref="MarketBoard"/>); the list's parts looked at every 30 s (2026-12-25: a fifth of PARDUS's work in the market).</summary>
    private MarketBoard? MarketBoardNow()
    {
        if (_engine is not { } e)
            return null;
        var now = DateTime.Now;
        var book = e.CurrentMarket();
        if (book != null && (now - _boardCache.At > TimeSpan.FromSeconds(30) || _boardCache.Map != book.Map))
        {
            var wants = MarketBoard.Wants(_profile.MarketWanted, book.Cheapest);
            var kept = e.MarketStatsKept();
            var stats = kept.Values;
            var (down, up) = e.CurrentHistory() is { } history ? MarketBoard.Movers(stats, history.Trend) : ([], []);
            var past = e.CurrentHistory();
            double[] Week(string key) => past?.Curve(key, 8) ?? [];
            var (onMap, never) = book.Coverage();
            var sales = book.Sales;
            var changes = (sales?.All() ?? []).Where(x => !e.MarketJunk(x.Key)).ToList();
            var sold = MarketBoard.SoldOf((sales?.SoldSince(now) ?? []).Where(x => !e.MarketJunk(x.Key)), kept);
            var sellers = MarketBoard.SellersOf(book.AllShops(), kept, sales?.BySeller(now) ?? new Dictionary<string, (int, int, int)>());
            var bagItems = (e.World?.Progress?.Inventory ?? []).Where(i => i.Slot >= SekoBot.Memory.CharacterProgress.FirstBagSlot && i.Vnum > 0)
                .Select(i => (Name: SekoBot.Memory.ItemBook.NameOf(i.Vnum), Bonuses: i.Bonuses is { Length: > 0 } b ? SekoBot.Memory.ItemBonuses.Describe(b) : "", Count: Math.Max(1, i.Count)))
                .Where(i => i.Name.Length > 0 && !e.MarketJunk(i.Name));
            var bag = MarketBoard.BagOf(bagItems, kept, (name, bonuses) =>
                book.Listings(name).FirstOrDefault(l => string.Equals(l.Bonuses, bonuses, StringComparison.Ordinal)) is { } low ? (low.UnitPrice, low.Owner) : null);
            _boardCache = (now, book.Map, wants, [.. down.Select(m => m with { Curve = Week(m.Name) })], [.. up.Select(m => m with { Curve = Week(m.Name) })], onMap, never, book.OldestRead(), book.Shops, book.Items, [.. MarketBoard.Hottest(stats).Select(h => h with { Curve = Week(h.Name) })],
                sold, [.. changes.Where(c => c.At > now.AddDays(-1)).OrderByDescending(c => c.At).Take(60)], sellers, bag);
        }
        else if (book == null)
            _boardCache = default;
        var c = e.MarketCounts;
        bool running = e.ScanningMarket;
        var r = running ? e.MarketRound : null;
        var roundTime = r != null ? now - r.Started : TimeSpan.Zero;
        double pace = r != null ? MarketBoard.Pace(r.Read, roundTime) : 0;
        if (pace <= 0 && running && e.MarketSince is DateTime since)
            pace = MarketBoard.Pace(c.Read, now - since);
        var finds = e.MarketFindsNow().SelectMany(f => MarketBoard.EachFind(f.Text).Select(t => new MarketBoard.Find(f.At, t, f.Deal))).Take(40).ToList();
        var cache = _boardCache;
        return new MarketBoard(running, running && e.MarketWatching, c.Round, r?.Read ?? 0, r is { NextAt: null } ? r.Left : 0, r?.Gone ?? 0, r?.NewWaiting ?? 0,
            roundTime, pace, r is { NextAt: null } ? MarketBoard.Eta(r.Left, pace) : null, r?.NextAt is DateTime at ? at - now : null, r?.LastShop ?? "",
            c.Read, c.Deals, c.Wanted, cache.Shops, cache.Items, cache.OnMap, cache.Never, cache.Oldest is DateTime old ? now - old : null,
            cache.Wants ?? [], finds, cache.Down ?? [], cache.Up ?? [],
            [.. e.MarketShopsNow().Select(x => new MarketBoard.Shop(x.At, x.Owner, x.Level, x.Items, x.Dearest, x.DearestPrice, x.Deals))],
            cache.Hot ?? [], _profile.MarketDeals, _profile.MarketDealPercent, cache.Sold ?? [], cache.Changes ?? [], cache.Sellers ?? [], cache.Bag ?? []);
    }

    private SidePanel.Summary WorkSummary(BotEngine e, string now, Tone tone, SekoBot.Memory.WorldSnapshot? world, bool inGame)
    {
        var tiles = new List<StatusSummary.Tile>();
        List<(string, string, Tone)> run;
        string runTime, pace;
        if (MiniMode() == MarketMode)
        {
            var c = e.MarketCounts;
            var book = e.CurrentMarket();
            var board = MarketBoardNow();
            run = [("TUR", e.ScanningMarket && e.MarketWatching ? c.Round.ToString("N0") : "—", Tone.Neutral), ("DÜKKAN", c.Read.ToString("N0"), Tone.Neutral),
                   ("KELEPİR", c.Deals.ToString("N0"), c.Deals > 0 ? Tone.Green : Tone.Neutral), ("ARANAN", c.Wanted.ToString("N0"), c.Wanted > 0 ? Tone.Green : Tone.Neutral)];
            runTime = e.ScanningMarket && e.MarketSince is DateTime since ? Duration(DateTime.Now - since) : "";
            pace = e.ScanningMarket ? "Yalnız \"otomatik al\" yazılanlar alınır" : "";
            if (board != null)
            {
                // Where the round is, the wanted items against the market, how fresh the list is.
                tiles.Add(new("İLERLEME", board.Running && board.Progress is double share ? $"{board.RoundRead:N0} / {board.RoundRead + board.RoundLeft:N0} · %{share * 100:0}"
                        : board.NextRoundIn is TimeSpan next ? $"yeni tur {MarketBoard.Span(next)} sonra" : "—",
                    board.Running ? string.Join(" · ", new[] {
                        board.PerMinute > 0 ? $"dk'da {board.PerMinute:0.#}" : "", board.RoundEta is TimeSpan eta ? $"~{MarketBoard.Span(eta)} kaldı" : "" }.Where(x => x.Length > 0)) : "takip duruyor",
                    Bar: board.Running ? board.Progress : null, Icon: "refresh"));
                int hits = board.Wanted.Count(w => w.Hit);
                var best = board.Wanted.FirstOrDefault(w => w.Cheapest != null);
                tiles.Add(new("ARANANLAR", board.Wanted.Count == 0 ? "liste boş" : $"{hits} / {board.Wanted.Count} hedefte",
                    best is { Cheapest: double bc } ? $"{best.Name}: {MarketBoard.Short(bc)}" + (best.Over is double o && o > 0 ? $" (+%{o * 100:0})" : " ✓") : "",
                    hits > 0 ? Tone.Green : Tone.Neutral, Icon: "target"));
                tiles.Add(new("TAZELİK", board.Oldest is TimeSpan old ? $"en eski {MarketBoard.Span(old)}" : "—",
                    board.OnMap > 0 ? $"{board.OnMap:N0} dükkan" + (board.NeverRead > 0 ? $" · {board.NeverRead} açılmadı" : "") : "",
                    board.Oldest is TimeSpan o2 && o2 > TimeSpan.FromHours(2) ? Tone.Amber : Tone.Neutral, Icon: "eye"));
            }
            tiles.Add(new("PAZAR LİSTESİ", book != null ? $"{book.Shops:N0} dükkan" : "—", book != null ? $"{book.Items:N0} ürün" : "", Icon: "list"));
        }
        else
        {
            var (casts, _, _, missed, caught) = e.FishCounts;
            run = [("ATILAN", casts.ToString("N0"), Tone.Neutral), ("YAKALANAN", caught.ToString("N0"), caught > 0 ? Tone.Green : Tone.Neutral),
                   ("KAÇAN", missed.ToString("N0"), Tone.Neutral), ("BAŞARI", $"%{(casts > 0 ? 100.0 * caught / casts : 0):0}", Tone.Neutral)];
            runTime = e.Fishing || e.FishingPaused ? Duration(e.FishingTime) : "";
            // The numbers per hour and the last pull are in the chips on top.
            pace = "";
            double worth = e.FishCatch.Worth, fishedFor = e.FishingTime.TotalHours;
            var dearest = e.FishCatch.Best(1);
            tiles.Add(new("PAZAR DEĞERİ", worth >= 1 ? "≈ " + MarketBoard.Short(worth) : "—", worth >= 1 && fishedFor >= 0.25 ? $"saatte ≈ {MarketBoard.Short(worth / fishedFor)}" : dearest.Count > 0 ? dearest[0].Name : "", worth >= 1 ? Tone.Gold : Tone.Neutral, Icon: "coin"));
            int? free = inGame ? world!.Progress?.FreeSlots() : null;
            tiles.Add(new("ÇANTA", free is int f ? $"{f} boş yer" : "—", "", free is <= 4 ? Tone.Amber : Tone.Neutral, Icon: "bag"));
        }
        tiles.Add(new("KONUM", inGame ? MapNames.Name(world!.MapName) : "—",
            inGame ? string.Join(" · ", new[] { MapNames.Kingdom(world!.MapName), world.Server, world.Channel > 0 ? $"Kanal {world.Channel}" : "" }.Where(x => x.Length > 0)) : "", Icon: "pin"));
        int players = inGame ? world!.OtherPlayers : 0;
        if (MiniMode() != MarketMode)
            tiles.Add(new("YAKINDA", inGame ? $"{players} oyuncu" : "—", "", Icon: "eye"));
        if (_link is { } link)
        {
            int? ms = inGame ? link.PingMs : null;
            var (words, bars, level) = SekoBot.Native.ConnectionWatch.Quality(ms);
            tiles.Add(new("BAĞLANTI", ms is int m ? $"{m} ms · {words}" : inGame ? "ölçülüyor" : "—", link.PublicIp.Length > 0 ? "IP " + link.PublicIp : "",
                level switch { 3 => Tone.Red, 2 => Tone.Amber, _ => Tone.Neutral }, ms != null ? bars : null, "globe"));
            AddCard(tiles, link);
        }
        return new SidePanel.Summary(now, tone, tiles, runTime, run, pace) { InputMode = InputModeDisplay };
    }
}
