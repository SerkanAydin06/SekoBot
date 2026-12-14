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
        PoolService.Came += _ => PostUi(TakeSharedSettings);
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
        if (!SharedSettings.Waiting())
            return;
        if (SharedSettings.Apply(_profile))
        {
            ReloadSettings();
            WriteLog("🔄 Ortak ayarlar değişti (başka bir PARDUS'ta değiştirildi); bu PARDUS da artık onlarla oynuyor.");
        }
        SaveProfile();
    }

    /// <summary>The pool's part of the Sistem page.</summary>
    private void BuildPoolSettings(Panel page, int y)
    {
        Section(page, "ORTAK HAVUZ (GİZLİ GITHUB DEPOSU)", y);
        var link = PoolService.Link();
        Theme.Label(page, "Depo", new Rectangle(0, y + 26, 130, 26), 9f, Theme.Muted);
        var repo = new TextBox { Text = link.Repo, BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f) };
        page.Controls.Add(new Field(repo) { Bounds = new Rectangle(134, y + 25, 300, 28) });
        Theme.Label(page, "Havuz anahtarı", new Rectangle(0, y + 60, 130, 26), 9f, Theme.Muted);
        // Hidden like a password; a saved key isn't shown again (empty box: the saved one stays).
        var key = new TextBox { BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f), UseSystemPasswordChar = true };
        page.Controls.Add(new Field(key) { Bounds = new Rectangle(134, y + 59, 300, 28) });
        var keyState = Theme.Label(page, link.Set ? "kayıtlı ✓" : "", new Rectangle(444, y + 60, 90, 26), 8.5f, Theme.Muted);
        var connect = Theme.Button(page, "🔄  Bağlan", new Rectangle(546, y + 25, 146, 28), Theme.Secondary, Theme.SecondaryHover);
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
        var off = Theme.Button(page, "Kapat", new Rectangle(546, y + 59, 146, 28), Theme.Secondary, Theme.SecondaryHover);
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
        Hint(page, "Ortak havuz: pazar bilgileri, haritalar (engeller, elle eklenen yollar, farm alanları, ısı haritası, NPC yerleri), eşya " +
            "resimleri ve satış fiyatları, genel ayarlar (tut / sat / at listeleri, eşya değerleri, hedefler, iksir alma, satış, pazar listesi, " +
            "mola ve güvenlik) bütün bilgisayarlardaki PARDUS'larda aynı olur; biri değiştirince herkesinki değişir. Karakterin dövüş ayarları, " +
            "tuşları ve seçili farm alanı kendine kalır. Dakikada bir eşitlenir. Depo GitHub'da gizli (Private) olmalı; anahtar yalnız bu bilgisayarda, " +
            "şifreli tutulur.", y + 124);
    }
}
