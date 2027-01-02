using System.Diagnostics;
using System.Text.Json;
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
/// Updating every SekoBot (by itself when a new version is out, or the Telegram command): each one, a few seconds after the one before,
/// looks for the new version; with one, it notes what it was doing (by character: the page, whether it ran), stops,
/// installs and starts again — and once its character is back in the game, it goes on with that work. Kept in
/// guncelleme-devam.json (shared, by character: a SekoBot may come up on another game after the restart).
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>What a character was doing when its SekoBot updated.</summary>
    internal sealed class WorkBeforeUpdate
    {
        public int Mode { get; set; }
        public bool Running { get; set; }
        public DateTime At { get; set; }
        public string? Claim { get; set; }
        public DateTime ClaimUntil { get; set; }
    }

    internal static string AfterUpdateFile => Path.Combine(ProfileStore.Directory, "guncelleme-devam.json");

    /// <summary>A note older than this is forgotten (the update didn't come back in time, or the user went on by hand).</summary>
    internal static readonly TimeSpan AfterUpdateFor = TimeSpan.FromMinutes(20);

    private bool _updatingAll;
    private bool _checkingUpdate;

    private bool TelegramUpdateAllowed(string token, string chat) =>
        _profile.TelegramEnabled && _profile.TelegramCommands && token.Length > 0 && chat.Length > 0
        && _profile.TelegramToken == token && _profile.TelegramChatId.Trim() == chat;

    private async Task UpdateNoticeAsync(string? chat, string message)
    {
        WriteLog(message);
        string token = _profile.TelegramToken;
        if (chat != null && TelegramUpdateAllowed(token, chat)
            && await TelegramNotifier.SendAsync(token, chat, message) is string error)
            WriteLog(error);
    }

    private async Task ReportTelegramRestartAsync()
    {
        string? chat = Environment.GetEnvironmentVariable("SEKOBOT_UPDATED_CHAT");
        string? version = Environment.GetEnvironmentVariable("SEKOBOT_UPDATED_VERSION");
        Environment.SetEnvironmentVariable("SEKOBOT_UPDATED_CHAT", null);
        Environment.SetEnvironmentVariable("SEKOBOT_UPDATED_VERSION", null);
        if (chat != null && version == BuildInfo.Version && TelegramUpdateAllowed(_profile.TelegramToken, chat))
            await UpdateNoticeAsync(chat, $"PARDUS v{BuildInfo.Version} ile yeniden açıldı.");
    }

    /// <summary>
    /// A new version looked for this often; found, every PARDUS updates by itself, one after another, each going on
    /// where it was (what the "update all" button did; the user: "güncelleme gelince kendi güncellese"). A bot that
    /// runs isn't waited for: it ends its fight and its trip to the shop, updates and farms on.
    /// </summary>
    internal static readonly TimeSpan AutoUpdateEvery = TimeSpan.FromMinutes(15);
    private string? _autoUpdateTold;

    private async Task AutoUpdateTickAsync()
    {
        if (_updating || _updatingAll || _checkingUpdate || IsDisposed)
            return;
        var (version, error) = await UpdateService.NewerVersionAsync();
        if (IsDisposed || version == null)
        {
            // Told once per reason (a network hiccup every 15 minutes would fill the log).
            if (error != null && error != _autoUpdateTold)
                WriteLog("⬆ " + error);
            _autoUpdateTold = error;
            return;
        }
        _autoUpdateTold = null;
        WriteLog($"⬆ Yeni sürüm {version} yayında: tüm PARDUS'lar sırayla güncelleniyor (çalışan bot kaldığı yerden devam edecek).");
        // Every PARDUS (this one too): each checks, downloads and updates in its turn (UpdateAndResumeAsync).
        WindowLayout.TellAll(WindowLayout.AllUpdate);
    }

    /// <summary>Waited at most this long for a quiet spot before an update.</summary>
    internal static readonly TimeSpan QuietBeforeUpdate = TimeSpan.FromMinutes(3);
    /// <summary>Waited at most this long for a trip to the shop to end before an update.</summary>
    internal static readonly TimeSpan SellBeforeUpdate = TimeSpan.FromMinutes(8);

    /// <summary>The "update all" message reached this SekoBot.</summary>
    private async Task UpdateAndResumeAsync(string? telegramChat = null)
    {
        if (_updatingAll || _updating || _checkingUpdate)
            return;
        _updatingAll = true;
        try
        {
            // One after another (the same files are swapped).
            await Task.Delay(TimeSpan.FromSeconds(6 * Math.Max(0, Instance.Number - 1)));
            WriteLog("⬆ Güncelleme kontrol ediliyor (tüm PARDUS'lar)…");
            var result = await UpdateService.CheckAndDownloadAsync();
            if (IsDisposed)
                return;
            if (!string.IsNullOrEmpty(result.Error))
            {
                await UpdateNoticeAsync(telegramChat, "⬆ " + result.Error);
                return;
            }
            if (result.Update is not PreparedUpdate update)
            {
                await UpdateNoticeAsync(telegramChat, $"⬆ PARDUS güncel (v{BuildInfo.Version}); bot olduğu gibi devam ediyor.");
                return;
            }
            update = update with { TelegramChat = telegramChat };
            // A break out of the game just beginning: the login screen waited for, so the break's end is on disk and goes on after
            // the update (2026-12-25 07:49: updated in the four seconds between, logged in again at once). None begins meanwhile.
            if (LeavingForBreak)
            {
                WriteLog("⬆ Çıkış molası başlıyor; oyundan çıkılınca güncellenecek.");
                for (var until = DateTime.Now + SellBeforeUpdate; DateTime.Now < until && LeavingForBreak && !IsDisposed;)
                    await Task.Delay(500);
                if (IsDisposed)
                    return;
            }
            // What this one does, noted with its character, then stopped for the update.
            string character = _engine is { } current ? WorkKey(current) : "";
            if (_engine is { ScanningArea: true })
            {
                try { File.Delete(update.FilePath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                await UpdateNoticeAsync(telegramChat, "Alan taraması sürüyor. Bittiğinde güncellemeyi yeniden iste.");
                return;
            }
            int runningMode = _engine is { Fishing: true } ? FishingMode :
                _engine is { ScanningMarket: true } ? MarketMode : FarmMode;
            // Out of the game and trying to get back in (GÖRÜNTÜ): noted as farming, so the logging in goes on after it
            // (2026-12-11 11:24: updated at the login screen, noted as stopped, never logged in again).
            bool running = _engine is { BotRunning: true } || _engine is { ScanningMarket: true } || _engine is { Fishing: true } || _visionOut;
            if (running && character.Length == 0)
            {
                await UpdateNoticeAsync(telegramChat, "Güncelleme ertelendi. Çalışan karakterin adı henüz okunamadı.");
                try { File.Delete(update.FilePath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return;
            }
            if (character.Length > 0)
            {
                var note = new WorkBeforeUpdate { Mode = running ? runningMode : _mode, Running = running, At = DateTime.Now };
                if (SharedFile.Update<Dictionary<string, WorkBeforeUpdate>>(AfterUpdateFile, all => NoteWork(all, character, note)) == null)
                {
                    await UpdateNoticeAsync(telegramChat, "Güncelleme ertelendi; devam kaydı yazılamadı.");
                    try { File.Delete(update.FilePath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    return;
                }
                WriteLog($"⬆ Yeni sürüm {update.Version}: {character} {(running ? "çalışıyordu" : "duruyordu")}; güncellemeden sonra kaldığı yerden devam edecek.");
            }
            if (_engine is { ScanningMarket: true } market)
                market.StopMarketScan();
            if (_engine is { Fishing: true } fishing)
                fishing.StopFishing();
            // Farming: what attacks us fought and a quiet spot reached first (the game stays on while PARDUS restarts; seen:
            // stopped among the mobs, found dead after the update three times). At most a few minutes.
            if (_engine is { BotRunning: true } farming && runningMode == FarmMode)
            {
                // A trip begun while the quiet spot is sought (potions run low then) waited for too: seen 2026-12-11 05:33,
                // stopped at the seller halfway through the sale, the potions never bought, back to the farm with 3.
                for (int round = 0; round < 2; round++)
                {
                    // On a trip to the shop: its end waited for (seen: stopped on the way back, found dead after the update).
                    if (farming.SellingNow)
                    {
                        WriteLog("⬆ Satış yolculuğu sürüyor; bitince güncellenecek.");
                        var tripEnd = DateTime.Now + SellBeforeUpdate;
                        while (DateTime.Now < tripEnd && farming.BotRunning && farming.SellingNow)
                            await Task.Delay(1000);
                        if (IsDisposed)
                            return;
                    }
                    WriteLog("⬆ Güncellemeden önce etraftaki moblar bitirilip sakin bir yere çekiliniyor.");
                    var until = DateTime.Now + QuietBeforeUpdate;
                    while (DateTime.Now < until && farming.BotRunning && !farming.SellingNow && !farming.QuietFor("⬆ Güncelleme"))
                        await Task.Delay(500);
                    farming.QuietFor(null);
                    if (IsDisposed)
                        return;
                    if (!farming.BotRunning || !farming.SellingNow)
                        break;
                }
            }
            if (_engine is { BotRunning: true })
                StopBot("güncelleme için durduruldu");
            await UpdateNoticeAsync(telegramChat, $"PARDUS v{update.Version} kuruluyor.");
            await Task.Delay(1500);
            _pendingUpdate = update;
            await ApplyUpdateAsync(update);
        }
        finally { _updatingAll = false; }
    }

    /// <summary>
    /// A character's work noted for after the update. The work of an update before that hasn't started again yet stays noted
    /// as running: the bot stands still only because it waits to go on, not because the user stopped it.
    /// </summary>
    internal static void NoteWork(Dictionary<string, WorkBeforeUpdate> all, string character, WorkBeforeUpdate note)
    {
        if (!note.Running && all.TryGetValue(character, out var waiting) && waiting.Running && note.At - waiting.At <= AfterUpdateFor)
            (note.Running, note.Mode) = (true, waiting.Mode);
        all[character] = note;
    }

    private DateTime _afterUpdateInGame = DateTime.MinValue;
    /// <summary>Back in the game after an update, this character's work about to go on.</summary>
    private bool _afterUpdateWaits;

    /// <summary>Whether <paramref name="character"/>'s work is noted to go on after the update (the file holds the others' too).</summary>
    internal static bool WaitsToGoOn(string path, string character, DateTime now)
    {
        try
        {
            return File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, WorkBeforeUpdate>>(File.ReadAllText(path)) is { } all
                && all.TryGetValue(character, out var note) && note.Running && now - note.At <= AfterUpdateFor;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Whose work is noted over an update: the character's name; in GÖRÜNTÜ mode (memory not read, the name not
    /// known) this PARDUS's own.
    /// </summary>
    private string WorkKey(BotEngine e) => e.CharacterName.Length > 0 ? e.CharacterName : Vision ? $"GÖRÜNTÜ-{Instance.Number}" : "";

    /// <summary>After an update: this character's noted work started again once it is back in the game (a moment settled).</summary>
    private void ResumeAfterUpdateTick(BotEngine e)
    {
        string character = WorkKey(e);
        var world = e.World;
        bool inGame = Vision || world != null && !BotEngine.IsLoginScreen(world.MapName) && world.MapName.Length > 0;
        if (_updatingAll || _updating || _pendingUpdate != null || character.Length == 0 || !inGame
            || e.BotRunning || e.ScanningMarket || e.Fishing || !File.Exists(AfterUpdateFile))
        {
            _afterUpdateInGame = DateTime.MinValue;
            _afterUpdateWaits = false;
            return;
        }
        if (_afterUpdateInGame == DateTime.MinValue)
        {
            _afterUpdateInGame = DateTime.Now;
            _afterUpdateWaits = WaitsToGoOn(AfterUpdateFile, character, DateTime.Now);
        }
        // A mob on us already: no settling down, fought at once.
        bool attacked = world != null && world.Mobs.Any(m => m.AttacksMe && m.Position.DistanceXY(world.Player) <= BotEngine.AttackerRange);
        if (DateTime.Now - _afterUpdateInGame < TimeSpan.FromSeconds(attacked ? 1 : 6))
            return;
        _afterUpdateInGame = DateTime.Now;
        TryResume(AfterUpdateFile, character, DateTime.Now,
            work => Vision && e.VisionLoginButton() != null
                ? VisionStillOut(e)
                : StartWork(e, Math.Clamp(work.Mode, FarmMode, FishingMode), $"PARDUS {BuildInfo.Version} sürümüne güncellendi", updated: true));
        _afterUpdateWaits = _afterUpdateWaits && WaitsToGoOn(AfterUpdateFile, character, DateTime.Now);
    }

    internal static void TryResume(string path, string character, DateTime now, Func<WorkBeforeUpdate, bool> start)
    {
        string claim = Guid.NewGuid().ToString("N");
        var notes = SharedFile.Update<Dictionary<string, WorkBeforeUpdate>>(path, all =>
        {
            foreach (var key in all.Where(pair => now - pair.Value.At > AfterUpdateFor).Select(pair => pair.Key).ToList())
                all.Remove(key);
            if (!all.TryGetValue(character, out var note)) return;
            if (!note.Running) { all.Remove(character); return; }
            if (note.Claim != claim && note.ClaimUntil > now) return;
            note.Claim = claim;
            note.ClaimUntil = now.AddMinutes(1);
        });
        if (notes == null || !notes.TryGetValue(character, out var work) || work.Claim != claim)
            return;

        bool started = false;
        try { started = start(work); }
        finally
        {
            SharedFile.Update<Dictionary<string, WorkBeforeUpdate>>(path, all =>
            {
                if (!all.TryGetValue(character, out var note) || note.Claim != claim) return;
                if (started) all.Remove(character);
                else { note.Claim = null; note.ClaimUntil = default; }
            });
        }
    }

    // ── Update ───────────────────────────────────────────────────

    private async Task CheckForUpdatesAsync(bool startup)
    {
        if (_updating || _updatingAll || _checkingUpdate || ActiveWork != null)
            return;
        _checkingUpdate = true;
        try
        {
            if (_pendingUpdate is PreparedUpdate ready && File.Exists(ready.FilePath))
            {
                await ApplyUpdateAsync(ready);
                return;
            }
            if (startup)
                WriteLog("Güncelleme kontrol ediliyor…");
            var result = await UpdateService.CheckAndDownloadAsync();
            if (IsDisposed)
                return;
            if (!string.IsNullOrEmpty(result.Error))
            {
                WriteLog(result.Error);
                return;
            }
            if (result.Update is not PreparedUpdate update)
            {
                if (startup) WriteLog($"PARDUS güncel (v{BuildInfo.Version}).");
                return;
            }
            await ApplyUpdateAsync(update);
        }
        finally { _checkingUpdate = false; }
    }

    private async Task ApplyUpdateAsync(PreparedUpdate update)
    {
        if (_updating || IsDisposed)
            return;
        // Never interrupt a running farm session; install when the user stops the bot.
        if (ActiveWork != null)
        {
            if (_pendingUpdate == null)
                WriteLog($"Yeni sürüm {update.Version} hazır; botu durdurduğunda (F10/F11) yüklenecek.");
            _pendingUpdate = update;
            return;
        }
        _updating = true;
        SetStatus("Güncelleniyor", Theme.Yellow);
        WriteLog($"Yeni sürüm {update.Version} doğrulandı. PARDUS yeniden başlatılıyor…");
        await Task.Delay(1200);
        if (IsDisposed)
            return;
        if (ActiveWork != null)
        {
            // The user restarted the bot during the countdown.
            _updating = false;
            _pendingUpdate = update;
            WriteLog("Bot yeniden başladı; güncelleme bot durunca yüklenecek.");
            return;
        }
        try
        {
            // The installer first (it waits for this PARDUS to end), then the closing, ended by force if it gets stuck:
            // the other way round a closing that got stuck left the old version standing there (2026-12-20).
            UpdateService.InstallAfterExit(update);
            _pendingUpdate = null;
            Watchdog.CloseForSure();
            Close();
        }
        catch (Exception ex)
        {
            _engine?.Dispose();
            _engine = null;
            _updating = false;
            _pendingUpdate = null;
            SetStatus("Bağlı değil", Theme.Muted, filled: false);
            _autoAttached = false;
            await UpdateNoticeAsync(update.TelegramChat, "Güncelleme uygulanamadı: " + ex.Message);
        }
    }
}
