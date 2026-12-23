using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>"Anlık takip": the message server's address and login (<see cref="LiveLink"/>), typed on one computer only.</summary>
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
        ClientSize = new Size(560, 330);
        (BackColor, ForeColor) = (Theme.Surface, Theme.Text);
        Font = new Font("Segoe UI", 9f);
        var link = LiveLink.Read(root);
        TextBox Box(string name, string text, int y, bool hidden = false)
        {
            Theme.Label(this, name, new Rectangle(24, y, 130, 28), 9f, Theme.Muted);
            var box = new TextBox { Text = text, BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f), UseSystemPasswordChar = hidden };
            Controls.Add(new Field(box) { Bounds = new Rectangle(160, y, 376, 28) });
            return box;
        }
        Theme.Label(this, "ANLIK TAKİP (HIVEMQ)", new Rectangle(24, 16, 400, 22), 9.5f, Theme.GoldLight);
        var host = Box("Sunucu adresi", link.Host, 50);
        host.PlaceholderText = "….hivemq.cloud";
        var user = Box("Kullanıcı adı", link.User, 86);
        var password = Box("Şifre", "", 122, hidden: true); // a saved one isn't shown again (empty: it stays)
        if (link.Password.Length > 0)
            password.PlaceholderText = "kayıtlı ✓";
        _state = Theme.Label(this, "", new Rectangle(24, 162, 512, 40), 9f, Theme.Text);
        var connect = Theme.Button(this, "⚡  Bağlan", new Rectangle(160, 208, 184, 32), Theme.Secondary, Theme.SecondaryHover);
        var off = Theme.Button(this, "⏻  Kapat", new Rectangle(352, 208, 184, 32), Theme.Secondary, Theme.SecondaryHover);
        Theme.Label(this, "Yalnız bir bilgisayarda yaz: ortak havuz öbür makinelere birkaç dakikada götürür. Bilgiler gizli havuz deposunda durur. " +
            "Botların günlükleri sunucudan şifreli geçer. Bağlantı kesilirse günlükler havuzdan gelmeye devam eder.", new Rectangle(24, 252, 512, 64), 8.5f, Theme.Muted);
        connect.Click += (_, _) =>
        {
            string name = LiveLink.Clean(host.Text);
            if (!LiveLink.LooksRight(name))
            {
                Say("Sunucu adresi eksik ya da yanlış yazılmış.");
                return;
            }
            if (user.Text.Trim().Length == 0 || password.Text.Length == 0 && LiveLink.Read(root).Password.Length == 0)
            {
                Say("Kullanıcı adı ve şifre gerekli.");
                return;
            }
            try { LiveLink.Save(root, name, user.Text, password.Text); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Say("Kaydedilemedi: " + ex.Message);
                return;
            }
            host.Text = name;
            password.Text = "";
            password.PlaceholderText = "kayıtlı ✓";
            _saidUntil = DateTime.MinValue;
            LiveLine.Status = "Bağlanıyor…";
            LiveLine.Again();
        };
        off.Click += (_, _) =>
        {
            if (!AskBox.Ask(this, "Anlık takip", "Anlık takip kapatılsın mı?", "Bütün bilgisayarlarda kapanır; günlükler yine havuzdan gelir.", "Kapat", "Vazgeç"))
                return;
            LiveLink.Off(root);
            (host.Text, user.Text, password.Text, password.PlaceholderText) = ("", "", "", "");
            LiveLine.Again();
        };
        _look.Tick += (_, _) => Look();
        _look.Start();
        Load += (_, _) => Fx.Polish(this);
        Look();

        void Say(string text)
        {
            _state.Text = text;
            _saidUntil = DateTime.UtcNow.AddSeconds(5);
        }
        void Look()
        {
            if (DateTime.UtcNow >= _saidUntil && _state.Text != LiveLine.Status)
                _state.Text = LiveLine.Status;
        }
    }

    private DateTime _saidUntil;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _look.Dispose();
        base.Dispose(disposing);
    }
}
