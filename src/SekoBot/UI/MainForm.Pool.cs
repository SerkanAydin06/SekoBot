using SekoBot.Config;
using SekoBot.Pool;

namespace SekoBot.UI;

/// <summary>
/// The shared pool (the user 2026-12-14): market, maps, item knowledge and the general settings kept in a private GitHub
/// repository, every PARDUS on every computer reaching the same. Set on the Sistem page.
/// </summary>
internal sealed partial class MainForm
{
    private readonly System.Windows.Forms.Timer _poolTimer = new() { Interval = 60_000 };
    private Label? _poolState;

    private void StartPool()
    {
        PoolService.Said += PostLog;
        PoolService.Lost += text => PostUi(() =>
        {
            WriteLog(text);
            TellTelegram(text + " Bilgisayar: " + Environment.MachineName);
        });
        PoolService.Came += _ => PostUi(() => { TakeSharedSettings(); TakeProfile(); });
        PoolService.Start();
        TakeSharedSettings();
        _poolTimer.Tick += (_, _) =>
        {
            Background.Step("Ortak ayarlar", TakeSharedSettings);
            Background.Forget(PoolRoundAsync(byUser: false), "Ortak havuz");
        };
        _poolTimer.Start();
        Background.Forget(PoolRoundAsync(byUser: false), "Ortak havuz");
        FormClosing += (_, _) => _poolTimer.Stop();
    }

    private async Task PoolRoundAsync(bool byUser)
    {
        await PoolService.RoundAsync(byUser);
        PostUi(() =>
        {
            if (_poolState != null)
                _poolState.Text = PoolService.Status;
        });
    }

    /// <summary>The shared settings that came (from the pool or another PARDUS on this computer) put into this one's.</summary>
    private void TakeSharedSettings()
    {
        if (_profile.ActiveProfile.Trim().Length > 0 || !SharedSettings.Waiting())
            return;
        if (SharedSettings.Apply(_profile))
        {
            ReloadSettings();
            WriteLog("🔄 Ortak ayarlar değişti (başka bir PARDUS'ta değiştirildi); bu PARDUS da artık onlarla oynuyor.");
        }
        SaveProfile();
    }

    private DateTime _profileLookedAt;

    /// <summary>The profile in use changed elsewhere (another PARDUS here, another computer through the pool): put in.</summary>
    private void TakeProfile(bool now = true)
    {
        if (!now && DateTime.UtcNow - _profileLookedAt < TimeSpan.FromSeconds(3))
            return;
        _profileLookedAt = DateTime.UtcNow;
        if (!NamedProfiles.Waiting(_profile))
            return;
        if (NamedProfiles.Take(_profile, out var changes))
        {
            ReloadSettings();
            if (changes.Count > 0) // else only what was bought grew
                WriteLog($"🔄 \"{_profile.ActiveProfile}\" profili başka bir yerde değiştirildi: {SettingHistory.Line(changes)}");
        }
        SaveProfile();
    }

    /// <summary>One change of the profile taken back, for every PARDUS that plays with it; the answer for the window.</summary>
    private string UndoSetting(string profile, SettingChange change)
    {
        if (!profile.Equals(_profile.ActiveProfile, StringComparison.OrdinalIgnoreCase))
            return $"Bu değişiklik \"{profile}\" profilinde; önce o profile geç.";
        TakeProfile(); // what came from elsewhere first
        string before = NamedProfiles.ToJson(_profile);
        NamedProfiles.Apply(SettingHistory.Undone(before, change), _profile);
        var done = SettingHistory.Differences(before, NamedProfiles.ToJson(_profile));
        if (done.Count == 0)
            return "Bu ayar zaten eski halinde.";
        SaveProfile();
        ReloadSettings();
        WriteLog($"↩ Ayar geri alındı: {SettingHistory.Line(done)}");
        return $"Geri alındı: {SettingHistory.Line(done)}";
    }

    private ComboBox? _profileBox;

    /// <summary>The profile part of the Sistem page: which one, a new one, taking one away.</summary>
    private void BuildProfileSettings(Panel page)
    {
        var card = Group(page, "Profil", "user", 0);
        var box = _profileBox = NewList();
        var delete = Theme.Button(card, "🗑  Sil", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        card.Add(new() { Title = "Kullanılan profil", Note = "Bütün ayarlar ondan gelir.", Controls = [box, delete], Width = 226, Tall = 28,
            Help = "Saldırı, toplama, satış, iksir, tuşlar, pazar listesi, mola, farm alanı… hepsi profilde; hangi karakter oynarsa oynasın aynı ayarlar. " +
                   "Bu bilgisayara ait kalanlar: Telegram, USB kart, pencere düzeni, oyunun klasörü, otomatik giriş." });
        var newName = NewText("yeni profilin adı");
        var saveAs = Theme.Button(card, "💾  Kaydet", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        card.Add(new() { Title = "Yeni profil", Note = "Şu anki ayarlarla.", Controls = [new Field(newName), saveAs], Width = 226, Tall = 28 });
        var history = Theme.Button(card, "🕘  Değişiklik geçmişi", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        history.Click += (_, _) => HistoryForm.Open(history.FindForm() ?? this, UndoSetting);
        card.Add(new() { Title = "Ne değişti?", Note = "Kim, ne zaman; geri alınabilir.", Controls = [history], Width = 226, Tall = 28 });
        var note = Live(card, "", 1);
        void Fill()
        {
            _reloading = true;
            try
            {
                box.Items.Clear();
                foreach (string name in NamedProfiles.All())
                    box.Items.Add(name);
                if (_profile.ActiveProfile.Length > 0 && box.Items.IndexOf(_profile.ActiveProfile) < 0)
                    box.Items.Add(_profile.ActiveProfile);
                box.SelectedItem = _profile.ActiveProfile;
            }
            finally { _reloading = false; }
        }
        Fill();
        box.DropDown += (_, _) => Fill();
        _reloads.Add(Fill);
        box.SelectedIndexChanged += (_, _) =>
        {
            if (_reloading || box.SelectedItem is not string chosen || chosen == _profile.ActiveProfile)
                return;
            SaveProfile();
            NamedProfiles.Use(chosen, _profile);
            SaveProfile();
            ReloadSettings();
            note.Text = $"\"{chosen}\" profiline geçildi.";
            WriteLog($"🗂 \"{chosen}\" profiline geçildi: bütün ayarlar o profilden.");
        };
        saveAs.Click += (_, _) =>
        {
            string name = newName.Text.Trim();
            if (name.Length == 0)
            {
                note.Text = "Önce yeni profilin adını yaz.";
                return;
            }
            if (NamedProfiles.Exists(name))
            {
                note.Text = $"\"{name}\" adında bir profil zaten var; listeden seçebilirsin.";
                return;
            }
            SaveProfile();
            NamedProfiles.Use(name, _profile);
            SaveProfile();
            newName.Text = "";
            Fill();
            note.Text = $"\"{name}\" kaydedildi ve seçildi.";
            WriteLog($"🗂 \"{name}\" profili şu anki ayarlarla kaydedildi; artık bu profille oynanıyor.");
        };
        delete.Click += (_, _) =>
        {
            var others = NamedProfiles.All().Where(n => !n.Equals(_profile.ActiveProfile, StringComparison.OrdinalIgnoreCase)).ToList();
            if (others.Count == 0)
            {
                note.Text = "Tek profil silinemez; önce başka bir profil kaydet.";
                return;
            }
            string gone = _profile.ActiveProfile;
            if (!AskBox.Ask(this, "Profili sil", $"\"{gone}\" profili silinsin mi?",
                    $"Bu profili kullanan bütün PARDUS'lar \"{others[0]}\" profiline geçer.", "Sil", "Vazgeç", AskBox.Kind.Danger))
                return;
            NamedProfiles.Use(others[0], _profile);
            NamedProfiles.Delete(gone);
            SaveProfile();
            ReloadSettings();
            note.Text = $"\"{gone}\" silindi; \"{others[0]}\" kullanılıyor.";
            WriteLog($"🗂 \"{gone}\" profili silindi; \"{others[0]}\" profiline geçildi.");
        };
    }

    /// <summary>The pool's part of the Sistem page.</summary>
    private void BuildPoolSettings(Panel page)
    {
        var card = Group(page, "Ortak havuz", "globe", 0);
        var link = PoolService.Link();
        var repo = NewText("kullanıcı/depo-adı");
        repo.Text = link.Repo;
        card.Add(new() { Title = "Gizli GitHub deposu", Note = "", Controls = [new Field(repo)], Width = 226, Tall = 28,
            Help = "Profiller, pazar, haritalar, eşya resimleri ve fiyatlar bütün bilgisayarlarda aynı olur; dakikada bir eşitlenir. Depo GitHub'da gizli " +
                   "(Private) olmalı; anahtar yalnız bu bilgisayarda, şifreli tutulur." });
        // Hidden like a password; a saved key isn't shown again (empty box: the saved one stays).
        var key = NewText(link.Set ? "kayıtlı" : link.KeyLost ? "yeniden yaz" : "");
        key.UseSystemPasswordChar = true;
        card.Add(new() { Title = "Havuz anahtarı", Note = "Boşsa kayıtlı olan kalır.", Controls = [new Field(key)], Width = 226, Tall = 28 });
        var connect = Theme.Button(card, "🔄  Bağlan", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        // The logs at once from everywhere (LiveLine): its settings travel through the pool.
        var live = Theme.Button(card, "⚡  Anlık takip", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        var off = Theme.Button(card, "⏻  Kapat", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        card.Add(new() { Controls = [connect, live, off], Tall = 30 });
        var keyState = Live(card, "", 1, link.Set ? "Anahtar kayıtlı ✓" : link.KeyLost ? "⚠ Anahtar açılamıyor" : "");
        connect.Click += async (_, _) =>
        {
            string name = repo.Text.Trim();
            if (name.Length > 0 && !GitHubPool.LooksRight(name))
            {
                _poolState!.Text = "Depo \"kullanıcı/depo-adı\" biçiminde yazılmalı.";
                return;
            }
            PoolService.SetLink(name, key.Text);
            key.Text = "";
            var saved = PoolService.Link();
            bool set = saved.Set;
            keyState.Text = set ? "Anahtar kayıtlı ✓" : saved.KeyLost ? "⚠ Anahtar açılamıyor" : "";
            if (!set)
            {
                _poolState!.Text = name.Length == 0 ? "Kapalı (ortak havuz kullanılmıyor)." : saved.KeyLost ? PoolService.KeyLostText : "Anahtar eksik.";
                if (name.Length == 0)
                    SharedSettings.On = false;
                return;
            }
            _poolState!.Text = "Bağlanıyor…";
            connect.Enabled = false;
            try { await PoolRoundAsync(byUser: true); }
            finally { connect.Enabled = true; }
        };
        live.Click += (_, _) =>
        {
            using var form = new LiveForm(ProfileStore.Directory);
            form.ShowDialog(this);
        };
        off.Click += (_, _) =>
        {
            PoolService.SetLink("", "");
            repo.Text = "";
            keyState.Text = "";
            SharedSettings.On = false;
            _poolState!.Text = "Kapalı (ortak havuz kullanılmıyor).";
            WriteLog("🔄 Ortak havuz kapatıldı: bu bilgisayar artık kendi dosyalarıyla oynuyor.");
        };
        _poolState = Live(card, "", 2, link.Set ? "Bağlanıyor…" : link.KeyLost ? PoolService.KeyLostText : "Kapalı (ortak havuz kullanılmıyor).");
    }
}
