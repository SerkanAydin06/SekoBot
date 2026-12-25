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

/// <summary>Starting and stopping the work (farm, market, fishing, all SekoBots at once), the farm area, recording and replay.</summary>
internal sealed partial class MainForm
{
    // ── Bot ──────────────────────────────────────────────────────

    /// <summary>This tab's work going (farm, market watch or fishing).</summary>
    private bool WorkingNow() => GoingBack || _mode switch
    {
        MarketMode => _engine?.ScanningMarket == true || _engine?.ReadingStall == true,
        FishingMode => _engine?.Fishing == true,
        _ => _engine?.BotRunning == true || WaitingToGoOn,
    };

    /// <summary>The "all bots" message: this SekoBot starts, pauses or stops its own tab's work.</summary>
    private void AllBots(int what)
    {
        if (what == WindowLayout.AllUpdate)
        {
            Background.Forget(UpdateAndResumeAsync(), "Toplu güncelleme");
            return;
        }
        if (what == WindowLayout.ShowCenter)
        {
            OpenCenter();
            return;
        }
        if (what == WindowLayout.ShowYourself)
        {
            BecomeBot(); // the window alone, when it already is the bot
            return;
        }
        if (_engine == null)
            return;
        switch (what)
        {
            case WindowLayout.AllStart when !WorkingNow():
            case WindowLayout.AllPause when WorkingNow():
                WriteLog(what == WindowLayout.AllStart ? "Tüm botlar başlatıldı." : "Tüm botlar duraklatıldı.");
                ToggleBot();
                break;
            case WindowLayout.AllStop:
                if (WorkingNow() || _engine.FishingPaused)
                {
                    WriteLog("Tüm botlar durduruldu.");
                    if (!CancelGoingOn("tüm botlar durduruldu"))
                        StopBot("tüm botlar durduruldu", byUser: true, afterFight: true);
                }
                break;
        }
    }

    private void ToggleBot()
    {
        // Waiting to begin once the game is open and logged in: pressed again, given up.
        if (GoingBack && CancelGoingOn("durduruldu"))
            return;
        // The game closed: opened and logged in first (the user, 2026-12-25: "oyun kapalı iken kendi açıp giriş yapamıyor mu").
        if (_engine == null)
        {
            if (_resume is { Work: false } opening)
            {
                _resume = opening with { Work = true, Mode = _mode };
                WriteLog($"🟢 Oyun açılıyor; girilince {ModeName(_mode)} başlayacak.");
            }
            else if (OpenGameCommand(true, "Oyun açıldı") is { } opened && _resume == null)
                WriteLog(opened);
            UpdateControls();
            return;
        }
        // On its login screen or the character select: logged in first.
        if (!Vision && !WorkingNow() && EnterGameAndWork(_engine, "Oyuna girildi", _mode) is { } entering)
        {
            if (_resume == null)
                WriteLog(entering);
            UpdateControls();
            return;
        }
        // PAZAR: the start key / button starts and stops the continuous market watch.
        if (_mode == MarketMode && Vision)
        {
            ToggleStallRead();
            return;
        }
        if (_mode == MarketMode)
        {
            if (_engine.ScanningMarket)
                _engine.StopMarketScan();
            else
                StartMarket(true);
            UpdateControls();
            return;
        }
        if (_mode == FishingMode)
        {
            if (_engine.Fishing)
                _engine.StopFishing(pause: true);
            else if (!_engine.StartFishing(out string fishError))
                WriteLog("🎣 " + fishError);
            UpdateControls();
            UpdateStats();
            return;
        }
        if (CancelGoingOn("durduruldu"))
            return;
        if (_engine.BotRunning || _engine.ScanningMarket || _engine.ScanningArea)
        {
            StopBot("duraklatıldı", byUser: true);
            return;
        }
        // The game in front first (the user: "başlarken önce oyuna odaklanılsın"; seen: started from the panel,
        // the game wasn't in front and the first buffs were lost).
        FocusGame(_engine.Window);
        // Input always goes straight to the game window, so the game may stay in the background.
        if (!_engine.StartBot(_dryRun.Checked, background: true, out string error))
        {
            WriteLog(error);
            _stopReason = "başlatılamadı: " + error;
            UpdateStats();
            return;
        }
        _stopReason = null;
        UpdateControls();
        UpdateStats();
    }

    /// <param name="byUser">F10/F11/button: a pending update may install now. Automatic stops
    /// (minimized game) keep the window as is so the user can see why it stopped.</param>
    /// <param name="hold">Only for a while (an out-of-game break): the run goes on when the bot starts again.</param>
    /// <summary>F10: only starts (F11 stops). Already working: nothing but a note.</summary>
    /// <summary>A user's stop is waiting for the fight: when the bot stops, a pending update may install.</summary>
    private bool _updateAfterStop;

    private void StartOnly()
    {
        if (GoingBack)
        {
            WriteLog("Oyuna giriliyor; girilince iş kendiliğinden başlayacak. Vazgeçmek için F11.");
            return;
        }
        if (_engine != null && WorkingNow())
        {
            WriteLog("Bot zaten çalışıyor; durdurmak için F11.");
            return;
        }
        ToggleBot();
    }

    /// <summary>The game window restored and put in front.</summary>
    private static void FocusGame(WindowInfo window)
    {
        if (!WindowService.IsAlive(window, out _))
            return;
        WindowService.Restore(window);
    }

    /// <param name="afterFight">A stop from Telegram or "all bots": in a fight it waits for the fight to end (asked
    /// again: at once). F11 and the buttons stop at once.</param>
    private void StopBot(string reason, bool byUser = false, bool hold = false, bool afterFight = false)
    {
        if (byUser)
        {
            _switchTo = null;
            _visionOut = false; // the user's stop also ends waiting to log in again (else it logged in and farmed)
            ResetGoal();
        } // the user's own stop: the next run's goal counts afresh
        if (_engine is { Fishing: true } || (_engine is { FishingPaused: true } && ActiveWork == null))
        {
            var fisher = _engine;
            bool wasFishing = fisher.Fishing;
            fisher.StopFishing();
            if (!wasFishing)
            {
                WriteLog("🎣 Balık tutma sayaçları sıfırlanacak (duraklatma bitti).");
                UpdateControls();
                return;
            }
            WriteLog("🎣 Balık tutma durduruluyor…");
            return;
        }
        // The stop key and button also stop a market or area scan.
        if (_engine is { } scanning && (scanning.ScanningMarket || scanning.ScanningArea))
        {
            if (scanning.ScanningMarket)
                scanning.StopMarketScan();
            if (scanning.ScanningArea)
                scanning.StopAreaScan();
            WriteLog("Tarama durduruluyor…");
            return;
        }
        if (_engine?.BotRunning != true)
            return;
        if (afterFight && !hold && !_engine.StoppingAfterFight)
        {
            if (_engine.StopAfterFight(reason))
            {
                _updateAfterStop = byUser;
                WriteLog("⏳ Dövüş bitince durulacak (en fazla 1 dk). Hemen durdurmak için F11 ya da Durdur.");
                return;
            }
        }
        else
            _engine.StopBot(reason, hold);
        _stopReason = reason;
        UpdateControls();
        UpdateStats();
        if (byUser && _pendingUpdate is PreparedUpdate pending)
            Background.Forget(ApplyUpdateAsync(pending), "Güncellemenin kurulması");
    }

    // ── Farm area ──

    private void OpenFile(string path)
    {
        try
        {
            Processes.Open(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            WriteLog("Açılamadı: " + path);
        }
    }

    private MarketForm? _marketWindow;

    /// <summary>The market window (one at a time): search the market, the continuous watch, wanted items.</summary>
    private void OpenMarketWindow() => OpenMarketWindow(null);

    private void OpenMarketWindow(MarketForm.Tab? tab)
    {
        if (ShowInCenter(CenterForm.Page.Market) is MarketForm page)
        {
            if (tab is { } chosen)
                page.Show(chosen);
            return;
        }
        if (_marketWindow is { IsDisposed: false })
        {
            if (_marketWindow.WindowState == FormWindowState.Minimized)
                _marketWindow.WindowState = FormWindowState.Normal;
            _marketWindow.Activate();
            if (tab is { } there)
                _marketWindow.Show(there);
            return;
        }
        _marketWindow = new MarketForm(() => _engine, _profile, SaveProfile, text => PostUi(() => WriteLog(text)), StartMarket, () => _engine?.StopMarketScan());
        if (tab is { } first)
            _marketWindow.Show(first);
        _marketWindow.FormClosed += (_, _) => ReloadSettings();
        if (Visible)
            _marketWindow.Show(this);
        else
            _marketWindow.Show();
    }

    /// <summary>Starts a market scan, or the continuous watch.</summary>
    private void StartMarket(bool continuous)
    {
        if (_engine == null)
        {
            WriteLog("Önce oyun açık olmalı.");
            return;
        }
        if (_engine.ScanningMarket)
            return;
        if (!_engine.StartMarketScan(out string error, continuous))
            WriteLog(error);
        UpdateControls();
        UpdateStats();
    }

    private void ToggleMarketScan()
    {
        if (_engine == null)
        {
            WriteLog("Önce oyun açık olmalı.");
            return;
        }
        if (_engine.ScanningMarket)
        {
            _engine.StopMarketScan();
            return;
        }
        if (!_engine.StartMarketScan(out string error))
            WriteLog(error);
        UpdateControls();
        UpdateStats();
    }

    private void ToggleAreaScan()
    {
        if (_engine == null)
        {
            WriteLog("Önce oyun açık olmalı.");
            return;
        }
        if (_engine.ScanningArea)
        {
            _engine.StopAreaScan();
            return;
        }
        if (!_engine.StartAreaScan(out string error))
            WriteLog(error);
        UpdateControls();
        UpdateStats();
    }

    // ── Recording / replay ───────────────────────────────────────

    private void ToggleRecording()
    {
        if (_engine == null)
            return;
        try
        {
            if (_engine.IsRecording)
                _engine.StopRecording();
            else
                _engine.StartRecording();
        }
        catch (Exception ex)
        {
            WriteLog("Kayıt başlatılamadı: " + ex.Message);
        }
        UpdateControls();
    }

    /// <summary>Runs a recording through the current calibration and bot logic, then shows the report.</summary>
    private async Task ReplayAsync()
    {
        if (_replaying)
            return;
        using var dialog = new FolderBrowserDialog
        {
            Description = "Oynatılacak kayıt klasörünü seç (içinde ticks.jsonl olan)",
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(RecordingFormat.Root) ? RecordingFormat.Root : ProfileStore.Directory
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        string folder = dialog.SelectedPath;
        // The replay runs on a worker; give it a snapshot so UI edits can't race with it.
        var profile = System.Text.Json.JsonSerializer.Deserialize<BotProfile>(
            System.Text.Json.JsonSerializer.Serialize(_profile, RecordingFormat.Json), RecordingFormat.Json)!;
        _replaying = true;
        UpdateControls();
        WriteLog("Kayıt oynatılıyor: " + folder);
        try
        {
            string report = await Task.Run(() => Replayer.Report(SessionRecording.Load(folder), profile));
            string reportPath = Path.Combine(folder, "replay-report.txt");
            await File.WriteAllTextAsync(reportPath, report);
            foreach (var line in report.Split(Environment.NewLine).Skip(3).Take(5))
                if (line.Length > 0) WriteLog(line);
            WriteLog("Rapor: " + reportPath);
            Processes.Open(new ProcessStartInfo(reportPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            WriteLog("Kayıt oynatılamadı: " + ex.Message);
        }
        finally
        {
            _replaying = false;
            if (!IsDisposed) UpdateControls();
        }
    }

    private void SaveProfile()
    {
        try { ProfileStore.Save(_profile); }
        catch (Exception ex) { WriteLog("Profil kaydedilemedi: " + ex.Message); }
    }

    private void OpenProfileFolder()
    {
        try
        {
            SaveProfile();
            Processes.Open(new ProcessStartInfo("explorer.exe", ProfileStore.Directory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            WriteLog("Klasör açılamadı: " + ex.Message);
        }
    }
}
