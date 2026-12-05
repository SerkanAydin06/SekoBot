namespace SekoBot.UI;

/// <summary>
/// The two ways of playing, switched in the card at the top (the user: "iki ayrı mod"): BELLEK — everything from the
/// game's memory (all the bot can do) — or GÖRÜNTÜ — only from what the screen shows (farm alanı, satış, pazar,
/// oyuncu uyarıları and reviving need memory: their pages greyed). Switched only with the bot stopped.
/// </summary>
internal sealed partial class MainForm
{
    private Card _playModes = null!;
    private NavButton _memoryMode = null!, _screenMode = null!;

    /// <summary>The settings pages that need memory (greyed in GÖRÜNTÜ): Hedef, Alan, Güvenlik · Mola, Pazar.</summary>
    private static readonly int[] MemoryOnlyTabs = [1, 4, 5, 9];

    private void BuildPlayModes(Control hero, int right)
    {
        _playModes = new Card { Bounds = new Rectangle(right - 168, 22, 168, 40), BackColor = Theme.Inset, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        hero.Controls.Add(_playModes);
        _memoryMode = new NavButton { Text = "Bellek", Icon = "cog", Segment = true, Bounds = new Rectangle(4, 4, 78, 32), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        _screenMode = new NavButton { Text = "Görüntü", Icon = "eye", Segment = true, Bounds = new Rectangle(84, 4, 80, 32), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        _memoryMode.Click += (_, _) => SetPlayMode(false);
        _screenMode.Click += (_, _) => SetPlayMode(true);
        _playModes.Controls.Add(_memoryMode);
        _playModes.Controls.Add(_screenMode);
        var tips = new ToolTip();
        tips.SetToolTip(_memoryMode, "Bellek modu: bot her şeyi oyunun belleğinden okur (tüm özellikler).");
        tips.SetToolTip(_screenMode, "Görüntü modu: bot sadece ekrana bakarak farm yapar. Ölünce burada yeniden başlar, can dolunca devam eder. Farm alanı, satış, pazar ve oyuncu uyarıları bu modda yok.");
        _reloads.Add(ShowPlayMode);
        ShowPlayMode();
    }

    private void SetPlayMode(bool screen)
    {
        if (_profile.ScreenPlay == screen)
            return;
        if (_engine?.BotRunning == true || WaitingToGoOn)
        {
            WriteLog("Mod değiştirmek için önce botu durdur.");
            return;
        }
        _profile.ScreenPlay = screen;
        SaveProfile();
        ShowPlayMode();
        WriteLog(screen
            ? "👁 GÖRÜNTÜ moduna geçildi: bot sadece ekrana bakarak farm yapar (moba yön tuşlarıyla yürüyüp yanında boşlukla vurur, eşyaların yanına gidip Z ile alır; fare kullanmaz). " +
              "Ölünce burada yeniden başlar, can dolunca devam eder. Farm alanı, satış, pazar ve oyuncu uyarıları bu modda yok; onların ayar sayfaları gri."
            : "🧠 BELLEK moduna geçildi: bot her şeyi oyunun belleğinden okur.");
    }

    /// <summary>The switch and the pages as the profile's mode is.</summary>
    private void ShowPlayMode()
    {
        bool screen = _profile.ScreenPlay;
        _memoryMode.Selected = !screen;
        _screenMode.Selected = screen;
        // (Built before the pages: they are set when the first page is shown.)
        if (_settingsCard == null)
            return;
        foreach (int i in MemoryOnlyTabs)
            if (i < _tabPages.Length && _tabPages[i] != null)
            {
                _tabPages[i].Enabled = !screen;
                _tabButtons[i].ForeColor = screen ? Theme.Faint : Theme.Text;
            }
        if (_settingsCard.Visible && Array.IndexOf(MemoryOnlyTabs, _settingsTab) >= 0)
            _pageInfo.Text = screen ? "Bu sayfa GÖRÜNTÜ modunda kullanılmıyor (bellek gerekir)." : PageInfo[_settingsTab];
    }
}
