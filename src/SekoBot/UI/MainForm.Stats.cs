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

/// <summary>The numbers the panel shows (this run's items, the session, the character) and the controls' state.</summary>
internal sealed partial class MainForm
{
    private string _ownNoted = "";

    /// <summary>This run's picked / thrown items, redrawn when they change.</summary>
    private void UpdateRunItems()
    {
        var list = _engine?.SessionItems;
        if (list == null || list.Version == _runItemsVersion)
            return;
        _runItemsVersion = list.Version;
        var rows = list.Rows();
        _runItems.SetRows([.. rows.Select(r => new ItemTable.Row(
            [r.Name, r.Picked > 0 ? r.Picked.ToString("N0") : "", r.Thrown > 0 ? r.Thrown.ToString("N0") : "", r.Sold > 0 ? r.Sold.ToString("N0") : ""],
            r.Thrown + r.Sold > 0 && r.Picked <= r.Thrown + r.Sold))]);
        _runItemsInfo.Text = rows.Count == 0 ? "Bot başlayınca dolar; her turda yenilenir."
            : $"{rows.Count} çeşit · alınan {rows.Sum(r => r.Picked):N0} · atılan {rows.Sum(r => r.Thrown):N0} · satılan {rows.Sum(r => r.Sold):N0}";
    }

    /// <summary>
    /// The game shows a character this SekoBot hasn't played yet (or another one than before): its
    /// own settings come in (how it fights, hunts, loots, where it farms, what it learned) and show in
    /// the setting pages. A character seen for the first time starts from this SekoBot's settings.
    /// </summary>
    private void UseCharacter(string name)
    {
        if (name.Length == 0 || name == ProfileStore.Character)
            return;
        // A named profile: the same settings whoever plays (the user, 2026-12-18).
        if (_profile.ActiveProfile.Trim().Length > 0)
        {
            // What this character learned by itself stays its own (not the profile's).
            bool own = CharacterSettings.LoadLearned(name, _profile, wasPlayingHere: ProfileStore.Character.Length == 0 && _profile.LastCharacter == name);
            ProfileStore.Character = name;
            SaveProfile();
            ReloadSettings();
            WriteLog($"👤 {name}: \"{_profile.ActiveProfile}\" profiliyle oynuyor" + (own
                ? (_profile.PullLearned.Count > 0 ? "; kendi öğrendikleri: " + string.Join(", ", _profile.PullLearned.Select(l => $"{l.Key} haritasında en fazla {l.Value} mob")) : "") + "."
                : $"; kaç mob kaldırabildiğini ve farm yerini kendisi öğrenecek ({Brain.PullStartMobs} mobla başlar)." + (CharacterSettings.Problem.Length > 0 ? $" Karakter dosyası okunamadı: {CharacterSettings.Problem}" : "")));
            return;
        }
        bool known = CharacterSettings.Load(name, _profile);
        if (!known)
            CharacterSettings.Fresh(_profile);
        // The shared pool's general settings over the character's own (they are everyone's).
        if (Pool.SharedSettings.On)
            Pool.SharedSettings.Apply(_profile);
        ProfileStore.Character = name;
        SaveProfile();
        ReloadSettings();
        // The character's own page (its market / farm / fishing) — unless something runs on this one now.
        int mode = Math.Clamp(_profile.UiMode, FarmMode, FishingMode);
        if (mode != _mode && _engine is not { BotRunning: true } && _engine is not { ScanningMarket: true } && _engine is not { Fishing: true })
        {
            SetMode(mode, save: false);
            WriteLog($"👤 {name}: bu karakterin sayfası açıldı ({(mode == MarketMode ? "Pazar" : mode == FishingMode ? "Balık" : "Farm")}).");
        }
        if (known)
        {
            WriteLog($"👤 {name}: bu karakterin kendi ayarları yüklendi (toplanacak mob {_profile.PullMaxMobs}, HP iksiri %{_profile.PotionHpBelow * 100:0}" +
                     (_profile.PullLearned.Count > 0 ? ", öğrenilen: " + string.Join(", ", _profile.PullLearned.Select(l => $"{l.Key} haritasında en fazla {l.Value} mob")) : "") + ").");
        }
        else
            WriteLog($"👤 {name}: ilk kez görüldü; şu anki ayarlarla başlıyor (saldırı, iksir, hedef, tuşlar, eşya seçimleri aynı). " +
                     $"Farm alanı boş; her haritada kaç mob kaldırabildiğini kendisi öğrenir ({Brain.PullStartMobs} mobla başlar). " +
                     "Bundan sonra yapılan değişiklikler bu karaktere ait.");
    }

    private (string Text, Color Color) InputModeDisplay =>
        _engine is { BotRunning: true, FarmDryRun: true } ? ("Kuru çalışma", Theme.Yellow)
        : InputDriver.Enabled && _engine?.DriverUnavailable == true ? (InputDriver.Way == InputWay.Board ? "Kart hatası" : "Sürücü hatası", Theme.Red)
        : InputDriver.Enabled ? (InputDriver.Name, Theme.GoldLight) : ("Normal girdi", Theme.Muted);

    /// <summary>While the window isn't seen, its labels are renewed at every this many ticks (2 s).</summary>
    private const int UnseenEvery = 5;
    private int _unseenTicks;

    private void UpdateStats()
    {
        // Not seen (only the side panel open): its labels are kept up now and then, not all the time.
        bool shown = Visible && WindowState != FormWindowState.Minimized || ++_unseenTicks % UnseenEvery == 0;
        if (shown)
        {
            var modeDisplay = InputModeDisplay;
            _inputMode.Text = modeDisplay.Text;
            _inputMode.ForeColor = modeDisplay.Color;
            ShowTop();
            ShowNumbers();
            ShowSummary();
            UpdateRunItems();
        }
        // The game server in the header (market prices are kept per server).
        if (_engine?.World is { Server.Length: > 0 } here && _connection.ForeColor == Theme.Green)
        {
            string where = here.Channel > 0 ? $"●  {here.Server} · Kanal {here.Channel}" : $"●  {here.Server}";
            if (_connection.Text != where)
                _connection.Text = where;
        }
        // GÖRÜNTÜ: the name read off the character window (C), never from memory.
        string name = (Vision ? _engine?.VisionCharacter?.Name : _engine?.CharacterName) ?? "";
        // The user's own characters (their shops are told apart on the market); only names read from memory are exact.
        if (!Vision && name.Length > 0 && name != _ownNoted)
        {
            _ownNoted = name;
            if (OwnCharacters.Add(name))
                WriteLog($"👤 {name} kendi karakterlerin arasına eklendi; pazardaki dükkânı başka satıcı sayılmayacak.");
        }
        UseCharacter(name);
        TakeProfile(now: false);
        ShareStatus(name);
        MorningReport();
        WatchBots();
        PlansTick();
        WatchGoals();
        WatchDisk();
        CheckWhisperInbox();
        SwitchTick();
        if (!shown)
            return;
        string identity = "v" + BuildInfo.Version + (Instance.IsFirst ? "" : $"  ·  {Instance.Number}. PARDUS") + (name.Length > 0 ? $"  ·  {name}" : "");
        if (_identity.Text != identity)
        {
            _identity.Text = identity;
            Text = "PARDUS" + (Instance.IsFirst ? "" : $" {Instance.Number}") + (name.Length > 0 ? $" — {name}" : "");
        }
        _calibrationState.Text = _profile.ScreenPlay ? "GÖRÜNTÜ modu: her şey ekrandan okunuyor"
            : _engine?.World != null ? "Her şey bellekten ✓" : "Bellek bekleniyor";
        _calibrationState.ForeColor = _engine?.World != null ? Theme.Green : Theme.Muted;
        string events = _engine?.EventsSummary() ?? "Bot çalışınca görünür.";
        // Nothing on now: the last run in its place (how it went and why it stopped), so the box isn't empty.
        if (!events.StartsWith('▶') && _engine?.LastSummary is { } last && _engine.BotRunning != true)
            events = (events == "Bot çalışınca görünür." ? "" : events + "\n\n") + "Son tur:\n" + last.Replace(" · ", "\n")
                     + (_stopReason is { Length: > 0 } why ? "\nDurma: " + why : "");
        if (_events.Text != events)
            _events.Text = events;
        _events.ForeColor = _events.Text.StartsWith('▶') ? Theme.Green : Theme.Muted;
        if (_bagState.Visible)
        {
            _bagState.Text = _engine?.BagSummary() ?? "Çanta: oyun bağlı değil.";
            _bagState.ForeColor = _bagState.Text.Contains("SIĞMIYOR") ? Theme.Yellow : Theme.Text;
        }

        if (_mode == MarketMode)
        {
            if (Vision) ShowVisionMarket(); else UpdateMarketDash();
        }
        if (_mode == FishingMode)
            UpdateFishingDash();
        if (_engine == null)
        {
            foreach (var l in new[] { _statTime, _statMobs, _statRate, _statDeaths, _statPotions, _statExp, _statExpRate, _statLevel, _statYang })
                l.Text = "—";
            _hpMeter.Value = _mpMeter.Value = _targetMeter.Value = null;
            _technical.Text = "";
            _positionState.Text = "";
            SetLine(_updating ? "Güncelleniyor…" : "Oyun bekleniyor", Theme.Muted);
            return;
        }
        var s = _engine.Stats;
        var state = _engine.State;
        _technical.Text = $"{_engine.StatsSource} · {s.CaptureFps:0} FPS";
        var world = _engine.World;
        _skillList.Text = state?.Skills is { Count: > 0 } skills
            ? string.Join("   ", skills.Select(sk => $"{KeyPicker.KeyName(sk.Key)} {sk.Name} ({sk.Kind switch
              {
                  SkillKind.Buff => "güçlendirme",
                  SkillKind.Heal => "can",
                  SkillKind.Area => "alan",
                  _ => sk.Traits.HasFlag(SkillTraits.Front) ? "önden" : "tek hedef",
              }})"))
            : _profile.ScreenPlay ? "GÖRÜNTÜ modu: bellek hiç okunmaz; beceriler hızlı slotların resminden tanınır (buff / saldırı)."
            : "Hızlı slotlardaki beceriler oyuna bağlanınca bellekten okunur.";
        _positionState.Text = world != null
            ? $"📍 Konum bellekten ✓  X={world.Player.X:0}, Y={world.Player.Y:0}  (harita {world.MapName}, {world.Mobs.Count} mob, {world.OtherPlayers} oyuncu" +
              (_engine.FreeInventorySlots is int free ? $", envanterde {free} boş yer)" : ")")
            : "📍 " + _engine.MemoryStatus;
        if (world?.Drops is { Count: > 0 } ground)
        {
            var near = ground.Where(d => d.Vnum > 0 && d.Position.DistanceXY(world.Player) <= 1000)
                .GroupBy(d => d.Vnum).Select(g => g.Key == 1 ? $"{g.Sum(d => d.Count)} yang" : ItemBook.NameOf(g.Key) + (g.Count() > 1 ? $" ×{g.Count()}" : ""))
                .Take(4).ToList();
            if (near.Count > 0)
                _positionState.Text += "  ·  Yerde: " + string.Join(", ", near);
        }
        _positionState.ForeColor = world != null ? Theme.Green : Theme.Muted;
        string respawn = _engine.RespawnSummary();
        _respawnState.Text = "Doğma süreleri: " + (respawn.Length > 0 ? respawn : "ölçülüyor (bot çalışırken)") +
                             " · 0 = kapalı";
        _farmState.Text = _profile.MySpot is { } mine
            ? $"📌 Kaydettiğin alan ({mine.MapName}, {mine.FoundAt:dd.MM HH:mm})" +
              (world != null && world.MapName == mine.MapName ? $" · {mine.Position.DistanceXY(world.Player) / 100:0} m uzakta" : "") +
              (_profile.UseFarmSpot ? "; bot buradan başlar." : "; 'Kayıtlı alanda başla' kapalı.")
            : _profile.FarmSpot is { } farm
            ?$"Kayıtlı alan ({farm.MapName}, {farm.FoundAt:dd.MM HH:mm}): {farm.Mobs} mob — {farm.Names}" +
              (world != null && world.MapName == farm.MapName ? $" · {farm.Position.DistanceXY(world.Player) / 100:0} m uzakta" : "")
            : "Kayıtlı alan yok. \"En iyi alanı bul\": karakter ~1 dk çevrede dolaşıp en verimli yeri bulur.";
        string scanText = _engine.ScanningArea ? "■  Taramayı durdur" : _profile.FarmSpot != null ? "🔄  Alanı güncelle" : "📍  En iyi alanı bul";
        if (_findArea.Text != scanText)
            _findArea.Text = scanText;
        string marketText = _engine.ScanningMarket ? "■  Durdur" : "🛒  Pazarı tara";
        if (_scanMarket.Text != marketText)
            _scanMarket.Text = marketText;
        if (_engine.MarketStatus is { Length: > 0 } market && _marketState.Text != market)
            _marketState.Text = market;
        _hpMeter.Value = state?.Hp;
        _mpMeter.Value = state?.Mp;
        _targetMeter.Value = state?.TargetHp;

        // Level and potions are shown also while the bot doesn't run.
        if (world is { Progress: { } progress })
        {
            double percent = 100.0 * progress.Exp / Math.Max(1, progress.Exp + progress.NeedExp);
            string eta = s.Session?.ToLevel is TimeSpan t ? "\n~" + Duration(t) : "";
            _statLevel.Text = $"Sv {world.Level} · %{percent:0.0}{eta}";
        }
        var (hpLeft, mpLeft) = _engine.PotionsLeft();
        int hpUsed = s.Session?.HpPotionsUsed ?? 0, mpUsed = s.Session?.MpPotionsUsed ?? 0;
        _statPotions.Text = $"HP {Count(hpLeft)} · {hpUsed}\nMP {Count(mpLeft)} · {mpUsed}";
        _statPotions.ForeColor = hpLeft is < 20 || mpLeft is < 10 ? Theme.Red : Theme.Text;

        if (s.Session is { } session)
        {
            double hours = s.BotUptime.TotalHours;
            _statMobs.Text = session.Kills.ToString("N0");
            _statRate.Text = s.BotUptime.TotalMinutes >= 1 ? (session.Kills / hours).ToString("N0") : "—";
            _statExp.Text = Short(session.Exp) + (session.LevelsGained > 0 ? $" (+{session.LevelsGained} sv)" : "");
            _statExpRate.Text = s.BotUptime.TotalMinutes >= 1 ? Short((long)(session.Exp / hours)) : "—";
            _statYang.Text = Short(session.Yang);
        }

        if (_mode == MarketMode && Vision)
        {
            ShowVisionMarket();
            SetLine(_engine.ReadingStall ? _engine.StallStatus
                    : s.BotRunning ? "Farm botu çalışıyor (FARM sekmesinde)."
                    : $"Sinematik modda pazarda dur, sonra \"Pazarı oku\" ya da {StartKey}.",
                _engine.ReadingStall ? Theme.Green : Theme.Text);
            return;
        }
        if (_mode == MarketMode)
        {
            UpdateMarketDash();
            bool watching = _engine.ScanningMarket && _engine.MarketWatching;
            SetLine(_engine.ScanningMarket ? (watching ? "🔁 " : "🛒 ") + _engine.MarketStatus
                    : s.BotRunning ? "Farm botu çalışıyor (FARM sekmesinde)."
                    : $"Pazar takibi kapalı. Başlatmak için SÜREKLİ TAKİP ya da {StartKey}.",
                _engine.ScanningMarket ? Theme.Green : Theme.Text);
            return;
        }
        if (_mode == FishingMode)
        {
            UpdateFishingDash();
            SetLine(_engine.Fishing ? _engine.FishingStatus
                    : s.BotRunning ? "Farm botu çalışıyor (FARM sekmesinde)."
                    : $"Balık tutma kapalı. Başlatmak için BALIK TUT ya da {StartKey}.",
                _engine.Fishing ? Theme.Green : Theme.Text);
            return;
        }
        if (s.BotRunning)
        {
            _statTime.Text = $"{(int)s.BotUptime.TotalHours:00}:{s.BotUptime:mm\\:ss}"; // past 24 h too
            _statDeaths.Text = s.Deaths.ToString("N0");
            _statDeaths.ForeColor = s.Deaths > 0 ? Theme.Red : Theme.Text;
            string line = (s.DryRun ? "KURU ÇALIŞMA · " : "") + _engine.ActivityText + "  ·  " + s.Area;
            if (!_engine.StatsOk)
                // Without HP/MP the bot can't drink potions: make that impossible to miss.
                SetLine("⚠ HP/MP okunamıyor, iksir içilmiyor  ·  " + _engine.ActivityText, Theme.Red);
            else
                SetLine(line, s.DryRun ? Theme.Yellow : s.Phase == BotPhase.Dead ? Theme.Red : Theme.Green);
        }
        else
        {
            if (WaitingToGoOn)
                SetLine(WaitingText() + $"  ·  İptal için DURDUR ya da {StopKey}.", Theme.Yellow);
            else
            SetLine(_stopReason is string reason
                        ? $"Durdu ({reason}). Devam etmek için BAŞLAT ya da {StartKey}."
                        : $"Hazır. Başlatmak için BAŞLAT ya da {StartKey}.",
                    _stopReason != null ? Theme.Yellow : Theme.Text);
        }
    }

    /// <summary>Big numbers short: 1.234 · 12,3 B · 1,23 Mn.</summary>
    private static string Short(long value) => Math.Abs(value) switch
    {
        < 100_000 => value.ToString("N0"),
        < 1_000_000 => (value / 1000.0).ToString("0") + " B",
        _ => (value / 1_000_000.0).ToString("0.##") + " Mn",
    };

    private static string Count(int? value) => value?.ToString("N0") ?? "?";

    private static string Duration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} sa {t.Minutes} dk" : $"{Math.Max(1, t.Minutes)} dk";

    private void SetLine(string text, Color color)
    {
        if (_status.Text != text) _status.Text = text;
        _status.ForeColor = color;
    }

    private void UpdateControls()
    {
        bool connected = _engine != null;
        bool running = _engine?.BotRunning == true || _mode == FarmMode && WaitingToGoOn;
        _gameButton.Text = connected ? (_engine!.CharacterName is { Length: > 0 } who ? who : "Bağlı") : "Oyunu seç";
        // The game closed but known: opened by the button.
        bool canStart = connected || _profile.AutoLogin && (_gameFolder ?? _profile.LastGameFolder).Length > 0;
        _startBot.Enabled = canStart;
        _findArea.Enabled = connected && !running && _engine?.ScanningMarket != true;
        _scanMarket.Enabled = connected && !running && _engine?.ScanningArea != true;
        _scanMobs.Enabled = connected;
        var (startText, startIcon) = _mode == MarketMode && Vision
            ? (_engine?.ReadingStall == true ? ("Okumayı durdur", "stop") : ("Pazarı oku", "play"))
            : _mode == MarketMode
            ? (_engine?.ScanningMarket == true || GoingBack ? ("Takibi durdur", "stop") : ("Sürekli takip", "refresh"))
            : _mode == FishingMode ? (_engine?.Fishing == true || GoingBack ? ("Balığı durdur", "stop") : ("Balık tut", "fish"))
            : running || GoingBack ? ("Duraklat", "pause")
            : _engine?.ScanningMarket == true || _engine?.ScanningArea == true ? ("Taramayı durdur", "stop")
            : ("Başlat", "play");
        // F10 only starts: its key is shown under "Başlat" (and the other starts), not under "Duraklat".
        _startBot.Text = startIcon is "play" or "refresh" or "fish" ? Caption(startText, StartKey) : startText;
        _startBot.Icon = startIcon;
        _startBot.Kind = startIcon == "play" || startIcon == "refresh" || startIcon == "fish" ? ButtonKind.Gold : ButtonKind.Ghost;
        if (_mode == MarketMode)
            _startBot.Enabled = canStart && !running;
        if (_mode == FishingMode)
            _startBot.Enabled = canStart && !running && _engine?.ScanningMarket != true;
        _stopBot.Enabled = running || GoingBack || _engine?.ScanningMarket == true || _engine?.ReadingStall == true || _engine?.ScanningArea == true || _engine?.Fishing == true;
        bool recording = _engine?.IsRecording == true;
        _record.Enabled = connected;
        _record.Text = recording ? "■  Kaydı bitir" : "⏺  Kaydet";
        _record.BackColor = recording ? Theme.Danger : Theme.Secondary;
        _record.FlatAppearance.MouseOverBackColor = recording ? Theme.DangerHover : Theme.SecondaryHover;
        _replay.Enabled = !_replaying;
        _dryRun.Enabled = !running;
        _calibrationHint.Text = _profile.ScreenPlay
            ? "GÖRÜNTÜ modunda oyunun belleği okunmaz: can, mana, moblar, eşyalar ve haritalar ekran resminden okunur."
            : !connected
            ? "HP/MP, konum, moblar ve hedef oyunun belleğinden okunur (PARDUS'u yönetici olarak aç)."
            : _engine!.MemoryStatus;
    }
}
