using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>"PARDUS Merkez" (<see cref="CenterForm"/>) and PARDUS opened only for it: this window stays hidden and looks for no
/// game, while what every PARDUS does beside the game goes on (Telegram, the bots watched, the reports, the pool, the updates).</summary>
internal sealed partial class MainForm
{
    private CenterForm? _center;
    private bool _closingAll;

    /// <summary>Opened for the center alone: nothing of a game here, no F10/F11.</summary>
    internal bool CenterOnly { get; private set; }

    private const string Alone = "yalniz", Beside = "pencere";
    private static string CenterMark => Path.Combine(ProfileStore.Directory, "merkez-acik.txt");
    private static string CenterPlace => Path.Combine(ProfileStore.Directory, "merkez-yeri.txt");

    /// <summary>PARDUS ended as the center alone and nobody closed it (an update, a crash): it comes back as that.</summary>
    /// <param name="restarted">Known to be opened again after a crash or an update. An update asked for on this computer tells
    /// nothing, so its mark is fresh (<see cref="CenterGoesOn"/>); an old one (the power went) isn't taken: the bot may be wanted.</param>
    internal static bool CenterWasAlone(bool restarted)
    {
        if (ReadCenterMark() != Alone)
            return false;
        return restarted || DateTime.UtcNow - File.GetLastWriteTimeUtc(CenterMark) < TimeSpan.FromMinutes(5);
    }

    /// <summary>This PARDUS closes now: for an update it comes back as what it was, otherwise not.</summary>
    private void CenterGoesOn()
    {
        if (CenterOnly)
            MarkCenter(_updating ? Alone : null);
    }

    private static string ReadCenterMark()
    {
        try { return File.Exists(CenterMark) ? File.ReadAllText(CenterMark).Trim() : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    private void MarkCenter(string? how)
    {
        try
        {
            if (how == null)
                File.Delete(CenterMark);
            else
                File.WriteAllText(CenterMark, how);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Background.Quiet("Merkez kaydı", ex); }
    }

    /// <summary>The logs taken from now on (Windows may ask for the firewall's leave the first time; a trial leaves it out).</summary>
    internal static Action TakeLogs = () => { AllLogsNet.Allow(); AllLogs.Listen(); };

    private void OpenCenter()
    {
        if (_center is { IsDisposed: false } there)
        {
            there.Front();
            return;
        }
        // The logs are taken from now on, as when "Tüm günlükler" is opened.
        Background.Forget(Task.Run(TakeLogs), "Günlükleri alma");
        var center = _center = new CenterForm(new((name, what) => HubOrderAsync(name, what, _engine?.CharacterName ?? ""), CenterMarket,
            key => _engine?.MarketJunk(key) == true || _engine == null && ThrownAway(key), BecomeBot, text => PostUi(() => WriteLog(text)))
        {
            Settings = LentSettings,
            Ask = AskAsync,
            Machines = Native.Machines.Here ? Care : null,
            OwnSettings = () => { if (_sidePanel is { Visible: true }) GoBig(); else ShowThisOne(); OpenTab(SystemTab); },
        }, CenterOnly);
        AllLogsForm.InCenter = () => ShowInCenter(CenterForm.Page.Logs) != null;
        InsightForm.InCenter = () => ShowInCenter(CenterForm.Page.Insight) as InsightForm;
        if (AllLogsForm.ReadPlace(CenterPlace) is { } place)
        {
            center.StartPosition = FormStartPosition.Manual;
            center.Bounds = place.Bounds;
            if (place.Full)
                center.WindowState = FormWindowState.Maximized;
        }
        void Keep() => AllLogsForm.WritePlace(CenterPlace, center.WindowState == FormWindowState.Normal ? center.Bounds : center.RestoreBounds, center.WindowState == FormWindowState.Maximized);
        center.ResizeEnd += (_, _) => Keep();
        center.SizeChanged += (_, _) => { if (center.Visible && center.WindowState != FormWindowState.Minimized) Keep(); };
        MarkCenter(CenterOnly ? Alone : Beside);
        center.FormClosed += (_, e) =>
        {
            AllLogsForm.InCenter = null;
            InsightForm.InCenter = null;
            if (_closingAll)
                return;
            // Closed by the user: not opened by itself again; opened alone, PARDUS ends with it.
            if (e.CloseReason == CloseReason.UserClosing)
                MarkCenter(null);
            if (CenterOnly)
                Close();
        };
        center.Show();
        center.Activate();
    }

    private MachineCare? _care;
    private MachineCare Care => _care ??= new(OnUi, HubBots, text => PostUi(() => WriteLog(text)));

    /// <summary>An order given from wherever, on this window's thread.</summary>
    private Task<(string Text, byte[]? Picture)> OnUi(string name, string what) =>
        InvokeRequired ? (Task<(string, byte[]?)>)Invoke(() => HubOrderAsync(name, what, _engine?.CharacterName ?? "")) : HubOrderAsync(name, what, _engine?.CharacterName ?? "");

    /// <summary>The settings pages for the center, while this window isn't open itself.</summary>
    private CenterSettings.Source? LentSettings()
    {
        if (!CenterOnly)
            return null;
        // In the profile: everything the farm and the keys are; this computer's: Telegram, the window, the system page.
        int[] ours = [.. FarmTabs, 5, 7], here = [NotifyTab, 10, SystemTab];
        var items = ours.Where(TabUsed).Select(i => (i, true)).Concat(here.Where(TabUsed).Select(i => (i, false)))
            .Select(x => new CenterSettings.Item(_tabButtons[x.i].Text, _tabButtons[x.i].Icon, PageInfo[x.i], x.Item2, _tabPages[x.i])).ToList();
        ShowMachine();
        return new(_profile.ActiveProfile, items, page =>
        {
            page.Visible = false;
            _settingsCard.Controls.Add(page);
            page.Bounds = new Rectangle(0, _pageInfo.Bottom + 8, _settingsCard.Width, Math.Max(40, _settingsCard.Height - _pageInfo.Bottom - 8));
            SettingBoard.Arrange(page);
        });
    }

    private Form? ShowInCenter(CenterForm.Page page)
    {
        if (_center is not { IsDisposed: false } center)
            return null;
        var form = center.Go(page);
        center.Front();
        return form;
    }

    private bool ThrownAway(string name) => _profile.LootThrow.Any(v => string.Equals(Memory.ItemBook.NameOf(v), name, StringComparison.CurrentCultureIgnoreCase));

    private MarketForm CenterMarket()
    {
        if (_marketWindow is { IsDisposed: false } old)
            old.Close();
        _marketWindow = new MarketForm(() => _engine, _profile, SaveProfile, text => PostUi(() => WriteLog(text)), StartMarket, () => _engine?.StopMarketScan()) { NoGame = CenterOnly };
        _marketWindow.FormClosed += (_, _) => ReloadSettings();
        return _marketWindow;
    }

    /// <summary>Opened for the center, now the bot too (its button, or PARDUS opened beside it).</summary>
    private void BecomeBot()
    {
        if (!CenterOnly)
        {
            ShowThisOne();
            return;
        }
        CenterOnly = false;
        _center?.GiveSettingsBack();
        MarkCenter(_center is { IsDisposed: false } ? Beside : null);
        WriteLog("Merkez açıkken botun penceresi de açıldı.");
        Opacity = 1;
        Show();
        BeginPlaying();
        BeginModes();
        Activate();
    }
}
