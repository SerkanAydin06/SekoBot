using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>The quick search's entries (every setting, page, window and action), the keys inside the window, page changes without flicker.</summary>
internal sealed partial class MainForm
{
    private QuickFindForm? _quick;

    private void OpenQuickFind()
    {
        if (_quick is { IsDisposed: false })
            return;
        var fixedOnes = QuickEntries();
        _quick = new QuickFindForm(typed => fixedOnes.Concat(QuickItems(typed)));
        _quick.FormClosed += (_, _) => _quick = null;
        _quick.ShowOver(this);
    }

    /// <summary>A page opened wherever it belongs (the farm's or the general settings).</summary>
    private void OpenTab(int index)
    {
        Quiet(() =>
        {
            bool general = GeneralTabs.Contains(index);
            if (general != _inSettings || !general && _mode != FarmMode)
                SetMode(general ? SettingsMode : FarmMode, save: false);
            SelectTab(index);
        });
    }

    private void OpenSetting(int page, SettingCard card, SettingCard.Row row)
    {
        OpenTab(page);
        var panel = _tabPages[page];
        if (panel.AutoScroll)
            panel.AutoScrollPosition = new Point(0, Math.Max(0, card.Top - panel.AutoScrollPosition.Y + row.Bounds.Top - panel.Height / 3));
        card.Light(row);
    }

    private List<QuickFind.Entry> QuickEntries()
    {
        var all = new List<QuickFind.Entry>();
        void Do(string title, string sub, string icon, Action run, string words = "", bool first = false) => all.Add(new(title, sub, icon, "İşlem", run, words, first));
        void Window(string title, string sub, string icon, Action run, string words = "", bool first = true) => all.Add(new(title, sub, icon, "Pencere", run, words, first));
        if (ActiveWork == null)
            Do("Başlat", "Seçili işi başlatır (F10)", "play", StartOnly, "farm calistir ac", first: true);
        else
            Do("Durdur", "Çalışan işi hemen durdurur (F11)", "stop", () => { if (!CancelGoingOn("kullanıcı durdurdu")) StopBot("kullanıcı durdurdu", byUser: true); }, "kapat bitir", first: true);
        Do("Yan panel", "Küçük panele geçer", "layers", GoMini, "mini mod kucuk", first: true);
        Do("Tam ekran", _big ? "Eski boyutuna döner" : "Her şeyi büyütür", "expand", ToggleBig, "buyut kucult");
        Do("Oyunu seç", "Bağlanılacak oyun penceresi", "user", ShowGameMenu, "bagla karakter");
        Do("Pencereleri yerleştir", "Oyun ve PARDUS yan yana", "layers", ArrangeAll, "diz duzen");
        Do("Güncelleme ara", "Yeni sürüm var mı bakar", "refresh", () => Background.Forget(CheckForUpdatesAsync(startup: false), "Güncelleme denetimi"), "surum yenile");

        if (!Vision)
            Window("Pazar penceresi", "İlanlar, kelepirler, fiyatlar", "cart", OpenMarketWindow, "dukkan liste");
        if (!Vision)
            Window("Dükkânım", "Satıştaki eşyaların, rakip fiyatlar, satılanlar", "store", () => OpenMarketWindow(MarketForm.Tab.Own), "pazar satilan rakip", first: false);
        if (!Vision)
            Window("Al-sat fırsatları", "Ucuza alınıp satılacak eşyalar", "coin", () => OpenMarketWindow(MarketForm.Tab.Flips), "pazar kar firsat ticaret", first: false);
        Window("Analiz", "Kazanç geçmişi, servet, moblar, satışlar", "trend", () => OpenInsight(InsightForm.Tab.Growth), "rapor grafik gelisim");
        Window("Gün özeti", "Bütün botların bugünkü kazancı, en değerli eşyalar, düne göre fark", "clock", () => OpenInsight(InsightForm.Tab.Day), "bugun rapor ozet", first: false);
        Window("Tüm günlükler", "Bütün botlar yan yana, canlı", "list", () => AllLogsForm.Open(), "botlar makineler ekran");
        Window("PARDUS Merkez", "Bütün botlar tek pencerede: ekran, düğmeler, günlük, pazar", "grid", OpenCenter, "panel kontrol botlar yonet");
        Window("Canlı harita", "Moblar, yollar, engeller", "map", OpenLiveMap, "rota engel isi");
        Window("Oyun görüntüsü", "Oyunun canlı resmi", "eye", OpenGameView, "ekran", first: false);
        if (!Vision)
        {
            Window("Eşya listesi", "Topla / Alma / At", "bag", OpenItemList, "loot canta");
            Window("Efsun listesi", "Aranan efsunlar", "spark", OpenBonusList, "bonus", first: false);
            Window("Kayıtlı eşya ayarları", "Hazır toplama listeleri", "save", OpenLootPresets, "", first: false);
        }
        Window("Farm yerleri", "Hangi yer saatte ne kazandırıyor", "trend", () => InsightForm.OpenPlaces(key => _engine?.MarketJunk(key) == true), "nerede kasayım", first: false);
        Window("Moblar ve düşenler", "Hangi mob ne kazandırıyor", "skull", () => OpenInsight(InsightForm.Tab.Mobs), "drop", first: false);
        Window("Servet", "Karakterlerin yangı ve çantası", "coin", () => OpenInsight(InsightForm.Tab.Wealth), "para yang", first: false);
        Window("Oyuncular", "Öldüren, saldıran, yazan oyuncular", "user", () => OpenInsight(InsightForm.Tab.Players), "kara liste", first: false);
        Window("Ne satayım?", "Çantalardaki eşyalar, koyulacak fiyat, satış hızı", "tag", () => OpenInsight(InsightForm.Tab.Sales), "fiyat satış hızı", first: false);
        Window("Hedefler", "Kaçıncı seviyeye, kaç yanga ne zaman varılır", "target", () => OpenInsight(InsightForm.Tab.Goals), "hedef seviye yang ne zaman", first: false);
        Window("Ping geçmişi", "Botların bağlantısı ne kadar hızlı ve kararlı", "globe", () => OpenInsight(InsightForm.Tab.Ping), "bağlantı gecikme vpn kopma internet dalgalanma", first: false);
        Window("Etkinlik eşyaları", "Kaç tane alındı, kaçı kaçtı, ne ediyor", "spark", () => OpenInsight(InsightForm.Tab.Events), "etkinlik hamur çorap sandık defter", first: false);
        Window("Ölümler", "Karakterler neden öldü", "skull", () => OpenInsight(InsightForm.Tab.Deaths), "ölüm sebep", first: false);
        Window("Bilgisayar bilgileri", "Oyunun gördüğü bilgisayar", "screen", OpenMachineWindow, "donanim ip", first: false);
        Window("Ayar klasörü", "PARDUS'un dosyaları", "folder", OpenProfileFolder, "dosya veri", first: false);

        void Page(string title, string sub, string icon, Action run) => all.Add(new(title, sub, icon, "Sayfa", run));
        Page("Panel", "Farm · genel durum", "grid", () => OpenTab(-1));
        for (int i = 0; i < _modeButtons.Length; i++)
        {
            int mode = i;
            if (mode is MarketMode || mode is FishingMode && !Vision)
                Page(_modeButtons[i].Text, "Sayfa", _modeButtons[i].Icon, () => SetMode(mode));
        }
        foreach (int page in FarmTabs.Concat(GeneralTabs).Where(TabUsed))
        {
            Page(_tabButtons[page].Text, PageInfo[page], _tabButtons[page].Icon, () => OpenTab(page));
            foreach (var card in _tabPages[page].Controls.OfType<SettingCard>())
                foreach (var row in card.Rows.Where(r => r.Title.Length > 0))
                {
                    string state = row.Controls is [CheckBox box] ? box.Checked ? "  ·  açık" : "  ·  kapalı"
                        : row.Controls is [Slider number] ? "  ·  " + number.Value.ToString("0.##") : row.Controls is [ComboBox list] ? "  ·  " + list.Text : "";
                    all.Add(new(row.Title, $"{_tabButtons[page].Text} › {card.Title}{state}", card.Icon, "Ayar", () => OpenSetting(page, card, row), row.Note + " " + row.Help));
                }
        }
        return all;
    }

    /// <summary>The game's items with the typed name: looked up in the market window.</summary>
    private IEnumerable<QuickFind.Entry> QuickItems(string typed)
    {
        string plain = QuickFind.Plain(typed);
        if (plain.Length < 3 || Vision)
            return [];
        return ItemBook.All().Select(i => i.Name).Where(n => n.Length > 0 && QuickFind.Plain(n).Contains(plain, StringComparison.Ordinal))
            .Distinct().OrderBy(n => n.Length).Take(8)
            .Select(n => new QuickFind.Entry(n, "Pazardaki fiyatı ve satıcıları", "tag", "Eşya", () => { OpenMarketWindow(); _marketWindow?.ShowItem(n); }));
    }

    /// <summary>Ctrl+K: search; Ctrl+1…4: the pages at the top. (Only in this window; F10 / F11 work everywhere.)</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.K) || keyData == (Keys.Control | Keys.F))
        {
            OpenQuickFind();
            return true;
        }
        int mode = keyData switch
        {
            Keys.Control | Keys.D1 => FarmMode, Keys.Control | Keys.D2 => MarketMode, Keys.Control | Keys.D3 => FishingMode, Keys.Control | Keys.D4 => SettingsMode, _ => -1,
        };
        if (mode >= 0 && _modeButtons[mode].Visible)
        {
            _modeButtons[mode].PerformClick();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private int _quiet;

    /// <summary>A page change drawn once, when all of it is in place (each part appeared on its own before: a flicker).</summary>
    private void Quiet(Action change)
    {
        const uint setRedraw = 0x000B;
        bool hold = _quiet++ == 0 && _body is { IsHandleCreated: true, Visible: true };
        if (hold)
            Native.Win32.SendMessage(_body.Handle, setRedraw, 0, 0);
        try { change(); }
        finally
        {
            _quiet--;
            if (hold)
            {
                Native.Win32.SendMessage(_body.Handle, setRedraw, 1, 0);
                _body.Refresh();
            }
        }
    }
}
