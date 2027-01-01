using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>"Anlık takip": which computer the message server (<see cref="LiveHost"/>) runs on; one button on one computer.</summary>
internal sealed class LiveForm : Form
{
    private readonly Label _state;
    private readonly System.Windows.Forms.Timer _look = new() { Interval = 500 };

    public LiveForm(string root)
    {
        Text = "Anlık takip";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        (MaximizeBox, MinimizeBox, ShowInTaskbar) = (false, false, false);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(560, 344);
        (BackColor, ForeColor) = (Theme.Surface, Theme.Text);
        Font = new Font("Segoe UI", 9f);
        Theme.Label(this, "ANLIK TAKİP", new Rectangle(24, 16, 400, 22), 9.5f, Theme.GoldLight);
        _state = Theme.Label(this, "", new Rectangle(24, 46, 512, 62), 9f, Theme.Text);
        var connect = Theme.Button(this, "⚡  Bu bilgisayarda aç", new Rectangle(24, 116, 252, 32), Theme.Secondary, Theme.SecondaryHover);
        var off = Theme.Button(this, "⏻  Kapat", new Rectangle(284, 116, 252, 32), Theme.Secondary, Theme.SecondaryHover);
        Theme.Label(this, "Yalnız günlükleri izlediğin ana bilgisayarda aç; öbür makineler adresi ortak havuzdan birkaç dakikada alır. " +
            "Bağlantı Cloudflare'in ücretsiz tünelinden, şifreli geçer; yalnız bu bilgisayarda PARDUS açıkken çalışır. " +
            "Koparsa günlükler havuzdan gelmeye devam eder.", new Rectangle(24, 164, 512, 90), 8.5f, Theme.Muted);
        var care = Theme.Button(this, "", new Rectangle(24, 254, 512, 32), Theme.Secondary, Theme.SecondaryHover);
        Theme.Label(this, "Açıkken ana bilgisayar bu makinenin dosyalarına bakabilir, komut çalıştırabilir. Yalnız onun imzalı emirleri yapılır; " +
            "hepsi günlüğe yazılır. Ana bilgisayarın kendisi kimseden emir almaz.", new Rectangle(24, 292, 512, 44), 8.5f, Theme.Muted);
        care.Click += (_, _) =>
        {
            var link = LiveLink.Read(root);
            bool main = link.RunsOn(Environment.MachineName);
            if (main && (!LiveLine.CareKeyLost || !AskBox.Ask(this, "Uzaktan bakım", "Anahtar yenilensin mi?",
                    "Önceden tanışmış her makinede uzaktan bakımı bir kez kapatıp açman gerekir. Eski anahtar silinmez, kenara alınır.", "Yenile", "Vazgeç")))
                return;
            try
            {
                if (main)
                {
                    Native.CareDesk.Renew(root);
                    LiveLink.Signed(root, link, Native.CareDesk.PublicKey(root));
                    LiveLine.CareKeyLost = false;
                }
                else
                    Native.RemoteCare.Switch(root, !Native.RemoteCare.Read(root).On);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { _state.Text = "Kaydedilemedi: " + ex.Message; }
            Look();
        };
        connect.Click += (_, _) =>
        {
            var now = LiveLink.Read(root);
            if (now.RunsOn(Environment.MachineName))
                return;
            if (now.Set && !AskBox.Ask(this, "Anlık takip", "Sunucu bu bilgisayara taşınsın mı?", $"Şimdi {now.Server} adlı bilgisayarda çalışıyor.", "Taşı", "Vazgeç"))
                return;
            try { LiveLink.TurnOn(root, Environment.MachineName); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _state.Text = "Kaydedilemedi: " + ex.Message;
                return;
            }
            LiveLine.Status = "Açılıyor…";
            LiveLine.Again();
        };
        off.Click += (_, _) =>
        {
            if (!AskBox.Ask(this, "Anlık takip", "Anlık takip kapatılsın mı?", "Bütün bilgisayarlarda kapanır; günlükler yine havuzdan gelir.", "Kapat", "Vazgeç"))
                return;
            LiveLink.Off(root);
            LiveLine.Again();
        };
        _look.Tick += (_, _) => Background.Step("Anlık takip penceresi", Look);
        _look.Start();
        Load += (_, _) => Fx.Polish(this);
        Look();

        void Look()
        {
            var link = LiveLink.Read(root);
            bool mine = link.RunsOn(Environment.MachineName);
            string text = "Bağlantı: " + LiveLine.Status + (mine ? "\nSunucu: bu bilgisayar. " + LiveLine.ServerStatus : link.Set ? "\nSunucu: " + link.Server : "");
            if (_state.Text != text)
                _state.Text = text;
            (connect.Enabled, off.Enabled) = (!mine, link.Set);
            var looked = mine ? null : Native.RemoteCare.Read(root);
            string word = looked == null ? LiveLine.CareKeyLost ? "🛠  Uzaktan bakım anahtarı açılamıyor — yenile" : "🛠  Uzaktan bakım: ana bilgisayar" : looked.On ? "🛠  Uzaktan bakım açık" + (looked.Key.Length > 0 ? $" (ana bilgisayar {Native.RemoteCare.Print(looked.Key)})" : "") + " — kapat" : "🛠  Uzaktan bakım kapalı — aç";
            if (care.Text != word)
                care.Text = word;
            care.Enabled = looked != null || LiveLine.CareKeyLost;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _look.Dispose();
        base.Dispose(disposing);
    }
}
