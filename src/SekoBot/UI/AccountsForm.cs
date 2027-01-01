using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>The accounts on this computer: added by the user, one of them chosen to log in with.</summary>
internal sealed class AccountsForm : Form
{
    private readonly AccountBook _book;
    private readonly Action _changed;
    private readonly TextBox _name, _password;
    private readonly Field _nameField, _passwordField;
    private readonly Button _add;
    private readonly ProTable _list;
    private readonly Label _said, _about;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private readonly Font _bold = new("Segoe UI", 9.75f, FontStyle.Bold), _text = new("Segoe UI", 9.25f), _small = new("Segoe UI", 8.5f);
    private static AccountsForm? _shown;

    public static void Open(Form owner, AccountBook book, Action changed)
    {
        if (_shown is not { IsDisposed: false })
        {
            _shown = new AccountsForm(book, changed) { StartPosition = FormStartPosition.Manual };
            var area = Screen.FromControl(owner).WorkingArea;
            _shown.Location = new Point(Math.Clamp(owner.Left + (owner.Width - _shown.Width) / 2, area.Left, Math.Max(area.Left, area.Right - _shown.Width)),
                Math.Clamp(owner.Top + (owner.Height - _shown.Height) / 2, area.Top, Math.Max(area.Top, area.Bottom - _shown.Height)));
            _shown.Show(owner);
        }
        _shown.Activate();
    }

    internal AccountsForm(AccountBook book, Action changed)
    {
        (_book, _changed) = (book, changed);
        Text = "Hesaplar";
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        MinimizeBox = false;
        ClientSize = new Size(P(760), P(460));
        MinimumSize = new Size(P(560), P(340));
        TextBox Box(string hint) => new() { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10f), PlaceholderText = hint };
        _name = Box("Hesap adı");
        _password = Box("Şifre (boş: oyundaki kayıtlı şifre)");
        _password.UseSystemPasswordChar = true;
        Controls.Add(_nameField = new Field(_name));
        Controls.Add(_passwordField = new Field(_password));
        _add = Theme.Button(this, "Kaydet", Rectangle.Empty, Theme.Primary, Theme.PrimaryHover);
        _add.Click += (_, _) => Put();
        foreach (var box in new[] { _name, _password })
            box.KeyDown += (_, k) => { if (k.KeyCode == Keys.Enter) { k.SuppressKeyPress = true; Put(); } };
        Label Line(string text) => new() { AutoSize = false, AutoEllipsis = true, ForeColor = Theme.Muted, Font = _small, TextAlign = ContentAlignment.MiddleLeft, Text = text };
        Controls.Add(_said = Line(""));
        Controls.Add(_about = Line("Şifreyi boş bırakırsan oyunun kutusunda kayıtlı olan kullanılır. Liste yalnız bu bilgisayarda durur."));
        _list = new ProTable { RowUnits = 50, EmptyIcon = "users", EmptyTitle = "Henüz hesap yok", EmptyText = "Hesap yokken oyunun kendi kayıtlı bilgileriyle girilir." };
        _list.SetColumns(new ProTable.Column("HESAP", 200, Flex: true, Sorts: false), new ProTable.Column("KARAKTER", 150, Sorts: false),
            new ProTable.Column("GİRİŞ", 150, Sorts: false), new ProTable.Column("", 60, Sorts: false));
        _list.Buttons.Add(2);
        _list.Buttons.Add(3);
        _list.Cell = Draw;
        _list.Tip = (row, column) => row >= _book.Accounts.Count ? null : column == 2 ? "Seçili hesapla girilir; seçiliye yeniden basınca oyunun kendi kayıtlı bilgilerine dönülür." : null;
        _list.ButtonClicked += (row, column) => { if (row < _book.Accounts.Count) Clicked(_book.Accounts[row], column); };
        Controls.Add(_list);
        Load += (_, _) => { Fx.Polish(this); Arrange(); Fill(); _timer.Start(); };
        Resize += (_, _) => Arrange();
        _timer.Tick += (_, _) => Background.Step("Hesaplar penceresi", Fill);
        FormClosed += (_, _) => { _timer.Dispose(); _bold.Dispose(); _text.Dispose(); _small.Dispose(); };
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private void Arrange()
    {
        int w = ClientSize.Width, h = ClientSize.Height, pad = P(12), high = P(34), gap = P(8), button = P(110), box = (w - 2 * pad - button - 2 * gap) / 2, line = P(22);
        _nameField.SetBounds(pad, pad, box, high);
        _passwordField.SetBounds(pad + box + gap, pad, box, high);
        _add.SetBounds(w - pad - button, pad, button, high);
        _said.SetBounds(pad, pad + high + P(4), w - 2 * pad, line);
        int top = pad + high + line + P(10);
        _list.SetBounds(pad, top, w - 2 * pad, h - top - line - pad - P(4));
        _about.SetBounds(pad, h - line - P(8), w - 2 * pad, line);
    }

    private void Fill()
    {
        _list.SetCount(_book.Accounts.Count, -1);
        _list.Invalidate();
    }

    private void Say(string text, bool wrong = false) => (_said.ForeColor, _said.Text) = (wrong ? Theme.Red : Theme.GoldLight, text);

    private void Try(Action work)
    {
        try { work(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("Kaydedilemedi: " + ex.Message, true); }
        Fill();
    }

    private void Put() => Try(() =>
    {
        bool known = _book.Find(_name.Text.Trim()) != null;
        if (_book.Put(_name.Text, _password.Text) is { } wrong)
        {
            Say(wrong, true);
            return;
        }
        _name.Clear();
        _password.Clear();
        _changed();
        Say(known ? "Hesap güncellendi." : "Hesap eklendi. Girmek için listeden seç.");
    });

    private void Clicked(Account account, int column)
    {
        if (column == 2)
            Try(() =>
            {
                _book.Chosen = _book.Chosen == account.Name ? "" : account.Name;
                _book.Save();
                _changed();
                Say(_book.Chosen.Length > 0 ? "Seçildi. Oyun giriş ekranındayken Başlat'a basınca bu hesapla girilir." : "Oyunun kendi kayıtlı bilgileriyle girilecek.");
            });
        else if (column == 3 && AskBox.Ask(this, "Hesaplar", $"{account.Name} listeden silinsin mi?", "Yalnız bu bilgisayardaki kayıt silinir, oyundaki hesaba bir şey olmaz.", "Sil", "Vazgeç"))
            Try(() => { _book.Remove(account.Name); _changed(); Say("Silindi."); });
    }

    private void Draw(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _book.Accounts.Count)
            return;
        var a = _book.Accounts[row];
        bool chosen = a.Name == _book.Chosen, over = _list.Over == (row, column);
        switch (column)
        {
            case 0:
                if (a.Closed is not { } closed)
                {
                    Cells.Line(g, a.Name, _bold, r, Theme.Text);
                    break;
                }
                Cells.Line(g, a.Name, _bold, r with { Y = r.Y + P(6), Height = P(20) }, Theme.Text);
                Cells.Line(g, $"Engellendi ({closed:d.MM HH:mm})", _small, r with { Y = r.Y + P(25), Height = P(18) }, Theme.Red);
                break;
            case 1:
                Cells.Line(g, a.Character.Length > 0 ? a.Character : "Henüz girilmedi", _text, r, a.Character.Length > 0 ? Theme.Text : Theme.Faint);
                break;
            case 2:
                Cells.Line(g, chosen ? "✓ Seçili" : "Bu hesapla gir", _bold, r, chosen || over ? Theme.GoldLight : Theme.Muted);
                break;
            case 3:
                Cells.Line(g, "Sil", _bold, r, over ? Theme.Red : Theme.Muted);
                break;
        }
    }
}
