using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>What was changed in the settings, when and where, each with a button that puts it back (Sistem → Profil).</summary>
internal sealed class HistoryForm : Form
{
    private readonly Func<string, SettingChange, string> _undo;
    private readonly string? _file;
    private readonly TextBox _find;
    private readonly Field _findField;
    private readonly ProTable _list;
    private readonly Label _said;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };
    private readonly Font _bold = new("Segoe UI", 9.75f, FontStyle.Bold), _text = new("Segoe UI", 9.25f), _small = new("Segoe UI", 8.5f);
    private List<(SettingEntry Of, SettingChange Change)> _rows = [];
    private static HistoryForm? _shown;

    public static void Open(Form owner, Func<string, SettingChange, string> undo)
    {
        if (_shown is not { IsDisposed: false })
        {
            _shown = new HistoryForm(undo) { StartPosition = FormStartPosition.Manual };
            _shown.Location = new Point(owner.Left + (owner.Width - _shown.Width) / 2, Math.Max(Screen.FromControl(owner).WorkingArea.Top, owner.Top + (owner.Height - _shown.Height) / 2));
            _shown.Show(owner);
        }
        _shown.Activate();
    }

    internal HistoryForm(Func<string, SettingChange, string> undo, string? file = null)
    {
        (_undo, _file) = (undo, file);
        Text = "Ayar geçmişi";
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        MinimizeBox = false;
        ClientSize = new Size(P(980), P(600));
        MinimumSize = new Size(P(620), P(360));
        _find = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10f) };
        StayingHint.Give(_find, "Ayar, eşya ya da bilgisayar ara"); // it has the keyboard as the window opens
        _find.TextChanged += (_, _) => Fill();
        _findField = new Field(_find);
        Controls.Add(_findField);
        _said = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = Theme.Muted, Font = _small, TextAlign = ContentAlignment.MiddleLeft, Text = "Hangi bilgisayarda yapılırsa yapılsın burada görünür." };
        Controls.Add(_said);
        _list = new ProTable { RowUnits = 50, EmptyIcon = "clock", EmptyTitle = "Henüz değişiklik yok", EmptyText = "Bundan sonra yapılan her ayar değişikliği burada durur." };
        _list.SetColumns(new ProTable.Column("ZAMAN", 104, Sorts: false), new ProTable.Column("AYAR", 220, Sorts: false), new ProTable.Column("NE DEĞİŞTİ", 300, Flex: true, Sorts: false),
            new ProTable.Column("NEREDE", 140, Drop: 1, Sorts: false), new ProTable.Column("", 78, Sorts: false));
        _list.Buttons.Add(4);
        _list.Cell = Draw;
        _list.Tip = (row, column) => row >= _rows.Count ? null : column == 4 ? "Yalnız bu ayarı eski haline getir" : column == 2 ? SettingHistory.Words(_rows[row].Change, 40) : null;
        _list.ButtonClicked += (row, _) => { if (row < _rows.Count) Undo(_rows[row].Of, _rows[row].Change); };
        Controls.Add(_list);
        Load += (_, _) => { Fx.Polish(this); Arrange(); Fill(); _timer.Start(); };
        Resize += (_, _) => Arrange();
        _timer.Tick += (_, _) => Background.Step("Ayar geçmişi", Fill);
        FormClosed += (_, _) => { _timer.Dispose(); _bold.Dispose(); _text.Dispose(); _small.Dispose(); };
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private void Arrange()
    {
        int w = ClientSize.Width, h = ClientSize.Height, pad = P(12), high = P(34), find = Math.Min(P(320), w / 2);
        _findField.SetBounds(pad, pad, find, high);
        _said.SetBounds(pad + find + P(12), pad, w - find - 2 * pad - P(12), high);
        _list.SetBounds(pad, pad + high + P(10), w - 2 * pad, h - high - 2 * pad - P(10));
    }

    private void Fill()
    {
        string find = _find.Text.Trim();
        bool Fits((SettingEntry Of, SettingChange Change) r) => find.Length == 0 || $"{SettingHistory.TitleOf(r.Change.Name)} {SettingHistory.Words(r.Change, int.MaxValue)} {Where(r.Of)}".Contains(find, StringComparison.CurrentCultureIgnoreCase);
        _rows = [.. SettingHistory.Load(_file).SelectMany(e => e.Changes.Select(c => (e, c))).Where(Fits)];
        _list.SetCount(_rows.Count, -1);
        _list.Invalidate();
    }

    private static string Where(SettingEntry e) => e.Character.Length > 0 ? $"{e.Character} {e.Machine}" : e.Machine;

    private void Undo(SettingEntry of, SettingChange change)
    {
        if (!AskBox.Ask(this, "Ayar geçmişi", $"{SettingHistory.TitleOf(change.Name)} eski haline dönsün mü?",
                $"O gün yapılan: {SettingHistory.Words(change, 8)}. Geri alınca \"{of.Profile}\" profiliyle oynayan bütün botlarda değişir.", "Geri al", "Vazgeç"))
            return;
        (_said.ForeColor, _said.Text) = (Theme.GoldLight, _undo(of.Profile, change));
        Fill();
    }

    private void Draw(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _rows.Count)
            return;
        var (of, change) = _rows[row];
        Rectangle top = r with { Y = r.Y + P(6), Height = P(20) }, low = r with { Y = r.Y + P(25), Height = P(18) };
        switch (column)
        {
            case 0:
                Cells.Line(g, of.AtUtc.ToLocalTime().ToString("HH:mm"), _bold, top, Theme.GoldLight);
                Cells.Line(g, of.AtUtc.ToLocalTime().Date == DateTime.Today ? "bugün" : of.AtUtc.ToLocalTime().ToString("d MMMM", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")), _small, low, Theme.Muted);
                break;
            case 1:
                Cells.Line(g, SettingHistory.TitleOf(change.Name), _bold, r, Theme.Text);
                break;
            case 2:
                Cells.Line(g, SettingHistory.Words(change), _text, r, Theme.Text);
                break;
            case 3:
                Cells.Line(g, of.Character.Length > 0 ? of.Character : "Oyun kapalıyken", _text, top, Theme.Text);
                Cells.Line(g, of.Machine, _small, low, Theme.Muted);
                break;
            case 4:
                Cells.Line(g, "Geri al", _bold, r, _list.Over == (row, column) ? Theme.GoldLight : Theme.Muted);
                break;
        }
    }
}
