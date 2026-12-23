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
        PoolService.Came += _ => PostUi(() => { TakeSharedSettings(); TakeProfile(); });
        PoolService.Start();
        TakeSharedSettings();
        _poolTimer.Tick += (_, _) =>
        {
            TakeSharedSettings();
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
        if (NamedProfiles.Take(_profile))
        {
            ReloadSettings();
            WriteLog($"🔄 \"{_profile.ActiveProfile}\" profili başka bir yerde değiştirildi; bu PARDUS da artık o ayarlarla oynuyor.");
        }
        SaveProfile();
    }

    private ComboBox? _profileBox;

    /// <summary>The profile part of the Sistem page: which one, a new one, taking one away.</summary>
    private void BuildProfileSettings(Panel page, int y)
    {
        Section(page, "PROFİL", y);
        Theme.Label(page, "Kullanılan profil", new Rectangle(0, y + 26, 130, 26), 9f, Theme.Muted);
        var box = _profileBox = new ComboBox
        {
            Bounds = new Rectangle(134, y + 26, 302, 26), DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9f),
        };
        page.Controls.Add(box);
        var note = Theme.Label(page, "", new Rectangle(0, y + 93, 918, 24), 9f, Theme.Text);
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
        Theme.Label(page, "Yeni profil adı", new Rectangle(0, y + 60, 130, 26), 9f, Theme.Muted);
        var newName = new TextBox { BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f) };
        page.Controls.Add(new Field(newName) { Bounds = new Rectangle(134, y + 59, 302, 28) });
        var saveAs = Theme.Button(page, "💾  Bu adla kaydet", new Rectangle(R, y + 59, 214, 28), Theme.Secondary, Theme.SecondaryHover);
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
        var delete = Theme.Button(page, "🗑  Profili sil", new Rectangle(R, y + 25, 214, 28), Theme.Secondary, Theme.SecondaryHover);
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
    private void BuildPoolSettings(Panel page, int y)
    {
        Section(page, "ORTAK HAVUZ (GİZLİ GITHUB DEPOSU)", y);
        var link = PoolService.Link();
        Theme.Label(page, "Depo", new Rectangle(0, y + 26, 130, 26), 9f, Theme.Muted);
        var repo = new TextBox { Text = link.Repo, BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f) };
        page.Controls.Add(new Field(repo) { Bounds = new Rectangle(134, y + 25, 302, 28) });
        Theme.Label(page, "Havuz anahtarı", new Rectangle(0, y + 60, 130, 26), 9f, Theme.Muted);
        // Hidden like a password; a saved key isn't shown again (empty box: the saved one stays).
        var key = new TextBox { BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f), UseSystemPasswordChar = true };
        page.Controls.Add(new Field(key) { Bounds = new Rectangle(134, y + 59, 302, 28) });
        var keyState = Theme.Label(page, link.Set ? "kayıtlı ✓" : "", new Rectangle(R + 226, y + 60, 214, 26), 8.5f, Theme.Muted);
        var connect = Theme.Button(page, "🔄  Bağlan", new Rectangle(R, y + 25, 214, 28), Theme.Secondary, Theme.SecondaryHover);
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
            bool set = PoolService.Link().Set;
            keyState.Text = set ? "kayıtlı ✓" : "";
            if (!set)
            {
                _poolState!.Text = name.Length == 0 ? "Kapalı (ortak havuz kullanılmıyor)." : "Anahtar eksik.";
                if (name.Length == 0)
                    SharedSettings.On = false;
                return;
            }
            _poolState!.Text = "Bağlanıyor…";
            connect.Enabled = false;
            try { await PoolRoundAsync(byUser: true); }
            finally { connect.Enabled = true; }
        };
        // The logs at once from everywhere (LiveLine): its settings travel through the pool.
        var live = Theme.Button(page, "⚡  Anlık takip", new Rectangle(R + 226, y + 25, 214, 28), Theme.Secondary, Theme.SecondaryHover);
        live.Click += (_, _) =>
        {
            using var form = new LiveForm(ProfileStore.Directory);
            form.ShowDialog(this);
        };
        var off = Theme.Button(page, "⏻  Kapat", new Rectangle(R, y + 59, 214, 28), Theme.Secondary, Theme.SecondaryHover);
        off.Click += (_, _) =>
        {
            PoolService.SetLink("", "");
            repo.Text = "";
            keyState.Text = "";
            SharedSettings.On = false;
            _poolState!.Text = "Kapalı (ortak havuz kullanılmıyor).";
            WriteLog("🔄 Ortak havuz kapatıldı: bu bilgisayar artık kendi dosyalarıyla oynuyor.");
        };
        _poolState = Theme.Label(page, link.Set ? "Bağlanıyor…" : "Kapalı (ortak havuz kullanılmıyor).", new Rectangle(0, y + 94, 918, 24), 9f, Theme.Text);
        // One explanation for the profile and the pool (two boxes made the page scroll on a low screen).
        Hint(page, "Profil: saldırı, toplama, satış, iksir, tuşlar, pazar listesi, mola, farm alanı… hepsi profilde; hangi karakter " +
            "oynarsa oynasın aynı ayarlar. Bu bilgisayara ait kalanlar: Telegram, USB kart, pencere düzeni, oyunun klasörü, otomatik giriş.\n" +
            "Ortak havuz: profiller, pazar, haritalar, eşya resimleri ve fiyatlar bütün bilgisayarlarda aynı olur; dakikada bir eşitlenir. " +
            "Depo GitHub'da gizli (Private) olmalı; anahtar yalnız bu bilgisayarda, şifreli tutulur.", y + 124);
    }
}
