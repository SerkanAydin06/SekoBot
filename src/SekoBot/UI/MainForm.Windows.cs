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

/// <summary>The small side panel (mini mode), bringing this window forward, the EXP of the last 10 minutes.</summary>
internal sealed partial class MainForm
{
    // ── Windows ──────────────────────────────────────────────────

    /// <summary>The small mode: a panel beside the game (the bar under it was taken out; the user: "alt panel olayını
    /// kaldıralım").</summary>
    private SidePanel? _sidePanel;
    private (nint Window, Rectangle Work, int Dpi) _sideLayout;

    /// <summary>The band left free under the games when they are arranged (where the bar was).</summary>
    private int BottomBand => (int)Math.Ceiling(34 * DeviceDpi / 96.0) + 2;

    /// <summary>The bot as the side panel beside its game (the full window hidden).</summary>
    private void GoMini()
    {
        if (IsDisposed)
            return;
        _sidePanel ??= new SidePanel(MiniInfoNow, SummaryNow,
            () => [.. _logLines.TakeLast(200).Select(l => new SidePanel.Line(l.At, l.Tag, l.Tone, l.Text))],
            SmallMap(),
            ToggleBot, () => { if (!CancelGoingOn("kullanıcı durdurdu")) StopBot("kullanıcı durdurdu", byUser: true); }, GoBig, ArrangeAll, CloseFromMini, OpenMarketWindow);
        // The quick controls under the panel's pages (the farm's).
        _sidePanel.PullBy ??= by =>
        {
            int before = _profile.PullMaxMobs;
            _profile.PullMaxMobs = Math.Clamp(_profile.PullMaxMobs + by, 3, 30);
            if (_profile.PullMaxMobs == before)
                return;
            SaveProfile();
            ReloadSettings();
            WriteLog($"👥 Toplanacak en fazla mob: {_profile.PullMaxMobs} (yan panelden).");
        };
        _sidePanel.CleanNow ??= () => WriteLog(_engine?.CleanNow() ?? "Önce oyunu bağla.");
        _sidePanel.SellNow ??= () => WriteLog(_engine?.SellTripNow() ?? "💰 Önce oyuna bağlan ve botu başlat.");
        _sidePanel.ToggleAttack ??= ToggleAttack;
        // GÖRÜNTÜ: an item's picture taught by hand (the user picks the slot and the name; the bot looks, the user confirms).
        _sidePanel.TeachItem ??= () =>
        {
            if (_engine?.BotRunning == true)
            {
                WriteLog("🔍 Eşya tanıtmak için önce botu durdur.");
                return;
            }
            using var form = new VisionTeachForm(() => _engine,
                _engine?.IconBook ?? new SekoBot.Bot.VisionIconBook(Path.Combine(SekoBot.Config.ProfileStore.Directory, SekoBot.Bot.BotEngine.IconBookFile)))
            {
                Taught = name => WriteLog($"🖼 \"{name}\" elle tanıtıldı; bot bu eşyayı artık resminden tanıyor."),
            };
            form.ShowDialog(this);
        };
        _sidePanel.FindItem = Vision ? null : OpenItemSearch;
        _sidePanel.OpenSettings ??= OpenSettingsTab;
        _sidePanel.ClearFailures ??= _failures.Clear;
        // GÜNLÜK's "Önemliler": deaths, sales, warnings, levels, channels, the bot starting / stopping, goals, saved areas.
        _sidePanel.ImportantLog ??= () => [.. _logLines.Where(l => l.Kind is "dead" or "sell" or "warn" or "level" or "channel"
                || l.Text.StartsWith("Bot durdu", StringComparison.Ordinal) || l.Text.StartsWith("Bot başladı", StringComparison.Ordinal)
                || l.Text.Contains("🎯", StringComparison.Ordinal) || l.Text.Contains("📌", StringComparison.Ordinal))
            .TakeLast(200).Select(l => new SidePanel.Line(l.At, l.Tag, l.Tone, l.Text))];
        _sidePanel.SaveSpot ??= () =>
        {
            WriteLog(_engine?.SaveMySpot() ?? "Önce oyunu bağla.");
            ReloadSettings();
            SaveProfile();
        };
        if (!_sidePanel.Visible)
            _sidePanel.Show();
        if (Visible)
            Hide();
        if (!_profile.MiniMode)
        {
            _profile.MiniMode = true;
            SaveProfile();
        }
    }

    /// <summary>The side panel's map: its own "Engel koy" button, each obstacle put / taken away told in the log.</summary>
    private LiveMap SmallMap()
    {
        var map = new LiveMap(() => _engine, () => _profile, () => Vision) { Font = new Font("Segoe UI", 8.5f), ShowCenterButton = true };
        map.ObstacleEdited += ObstacleLog;
        map.RouteNote += WriteLog;
        map.EventsToggled += SaveProfile;
        map.EditingChanged += EditingMaps;
        _smallMap = map;
        return map;
    }

    private LiveMap? _smallMap;

    /// <summary>The bot paused while either map edits the obstacles, going on when both are done.</summary>
    private void EditingMaps()
    {
        bool editing = _smallMap?.EditObstacles == true || _liveMap?.EditObstacles == true;
        if (_engine is { } engine)
            engine.Paused = editing && engine.BotRunning;
    }

    private void ObstacleLog(bool put) => WriteLog(put ? "🧱 Haritaya engel kondu; bot oraya girmeyecek." : "🧱 Haritadaki engel kaldırıldı.");

    /// <summary>Another PARDUS was opened (only one runs): this one is shown instead.</summary>
    private void ShowThisOne()
    {
        if (IsDisposed)
            return;
        if (_sidePanel is { Visible: true } panel)
        {
            Win32.SetForegroundWindow(panel.Handle);
            return;
        }
        if (!Visible)
            Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Win32.SetForegroundWindow(Handle);
        Activate();
    }

    /// <summary>The small bar's ✕: closes SekoBot (asks first while the bot or a scan is running).</summary>
    private void CloseFromMini()
    {
        bool busy = _engine is { } e && (e.BotRunning || e.ScanningMarket || e.ScanningArea);
        if (busy && !AskOnTop())
            return;
        Close();
    }

    /// <summary>
    /// A yes / no question shown over everything, next to the side panel: the bar never takes the focus (it
    /// mustn't take it from the game), so a question it owned opened behind the games (seen).
    /// </summary>
    private bool AskOnTop()
    {
        var near = _sidePanel is { Visible: true } panel ? panel.Bounds : Bounds;
        using var owner = new Form
        {
            FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, TopMost = true, Opacity = 0,
            StartPosition = FormStartPosition.Manual, Size = new Size(1, 1),
            Location = new Point(near.Left + near.Width / 2, near.Top + near.Height / 2),
        };
        owner.Show();
        Win32.SetForegroundWindow(owner.Handle);
        owner.Activate();
        return AskBox.Ask(owner, "PARDUS'u kapat", "Bot çalışıyor. PARDUS kapatılsın mı?",
            "Bot hemen durur, oyun açık kalır.", "Kapat", "Çalışmaya devam", AskBox.Kind.Danger);
    }

    /// <summary>How long the work of this tab has run ("" when idle): farm, market watch or fishing.</summary>
    private string ElapsedNow()
    {
        if (_engine is not { } e)
            return "";
        TimeSpan? t = MiniMode() switch
        {
            FishingMode => e.Fishing || e.FishingPaused ? e.FishingTime : null,
            MarketMode => e.ScanningMarket && e.MarketSince is DateTime since ? DateTime.Now - since : null,
            _ => e.BotRunning || WaitingToGoOn ? e.Stats.BotUptime : null,
        };
        return t is TimeSpan v ? (v.TotalHours >= 1 ? $"{(int)v.TotalHours}:{v.Minutes:00}:{v.Seconds:00}" : v.ToString(@"mm\:ss")) : "";
    }

    // ── EXP of the last 10 minutes (the side panel) ──
    private readonly Queue<(DateTime At, long Exp)> _expSamples = new();

    /// <summary>The session's EXP now and then; what the last 10 minutes gave ("" until a minute is known).</summary>
    private string Exp10()
    {
        if (_engine?.Stats.Session is not { } session || _engine.BotRunning != true)
        {
            _expSamples.Clear();
            return "";
        }
        var now = DateTime.Now;
        if (_expSamples.Count > 0 && session.Exp < _expSamples.Last().Exp)
            _expSamples.Clear(); // a new session
        if (_expSamples.Count == 0 || now - _expSamples.Last().At >= TimeSpan.FromSeconds(10))
            _expSamples.Enqueue((now, session.Exp));
        while (_expSamples.Count > 1 && now - _expSamples.Peek().At > TimeSpan.FromMinutes(10))
            _expSamples.Dequeue();
        var first = _expSamples.Peek();
        if (now - first.At < TimeSpan.FromMinutes(1))
        {
            _exp10Average = "";
            return "";
        }
        // The average of the same stretch (the user: "son 10 dk ortalama exp de yazsın aynı yerde").
        double perMinute = (session.Exp - first.Exp) / (now - first.At).TotalMinutes;
        _exp10Average = $"ortalama {Short((long)perMinute)} EXP/dk"; // per hour is shown above
        return "+" + Short(session.Exp - first.Exp);
    }

    /// <summary>The drop events for the small mode's DURUM page; null when not read.</summary>
    private EventCard? EventCardNow()
    {
        if (_engine?.EventsNow() is not var (live, next))
            return null;
        int level = _engine.World?.Level ?? 0;
        var rows = live.Count > 0 ? _engine.SessionItems.Rows() : [];
        return new EventCard(
            [.. live.Select(e => new LiveEvent(ItemBook.NameOf(e.Item), e.MinLevel, level <= 0 || level >= e.MinLevel, e.Start, e.End,
                rows.Where(r => r.Vnum == e.Item).Sum(r => r.Picked)))],
            [.. next.Select(e => new NextEvent(ItemBook.NameOf(e.Item), e.MinLevel, e.Start))]);
    }

    /// <summary>What the last 10 minutes gave on average ("ortalama 5.567 EXP/dk"); set with <see cref="Exp10"/>.</summary>
    private string _exp10Average = "";

    /// <summary>The full window again.</summary>
    private void GoBig()
    {
        _sidePanel?.Hide();
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        FitToScreen();
        Activate();
        if (_profile.MiniMode)
        {
            _profile.MiniMode = false;
            SaveProfile();
        }
    }
}
