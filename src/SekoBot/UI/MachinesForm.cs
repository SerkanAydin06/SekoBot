using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>The virtual machines on this computer: on or off, which bot is in it, and the buttons for that (the center → Makineler).</summary>
internal sealed class MachinesForm : Form
{
    private readonly MachineCare _care;
    private readonly ProTable _list;
    private readonly ProButton _open, _close, _cut, _all;
    private readonly Label _said;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 4000 };
    private readonly Font _bold = new("Segoe UI", 10f, FontStyle.Bold), _small = new("Segoe UI", 8.5f);
    private List<MachineCare.Row> _rows = [];
    private string _chosen = "";
    private bool _looking;
    private static MachinesForm? _shown;

    public static void Open(Form owner, MachineCare care)
    {
        if (_shown is not { IsDisposed: false })
        {
            _shown = new MachinesForm(care) { StartPosition = FormStartPosition.CenterParent };
            _shown.Show(owner);
            _shown.Location = new Point(owner.Left + (owner.Width - _shown.Width) / 2, owner.Top + (owner.Height - _shown.Height) / 2);
        }
        _shown.Activate();
    }

    internal MachinesForm(MachineCare care)
    {
        _care = care;
        Text = "Makineler";
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        MinimizeBox = false;
        ClientSize = new Size(P(560), P(520));
        MinimumSize = new Size(P(480), P(360));
        _list = new ProTable { Header = false, RowUnits = 54, EmptyIcon = "screen", EmptyTitle = "Makineler okunuyor…", EmptyText = "VMware'e soruluyor." };
        _list.SetColumns(new ProTable.Column("MAKİNE", 200, Flex: true));
        _list.Cell = DrawRow;
        _list.Picked += row => { if (row < _rows.Count) { _chosen = _rows[row].Machine.File; Buttons(); } };
        Controls.Add(_list);
        ProButton Button(string text, string icon, ButtonKind kind, Action click)
        {
            var button = new ProButton { Text = text, Icon = icon, Kind = kind, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Enabled = false };
            button.Click += (_, _) => click();
            Controls.Add(button);
            return button;
        }
        _open = Button("Aç", "play", ButtonKind.Gold, () => { if (Chosen is { } r) Background.Forget(DoAsync(() => _care.OpenAsync(r.Machine)), "Makineler"); });
        _close = Button("Kapat", "stop", ButtonKind.Ghost, () =>
        {
            if (Chosen is { } r && AskBox.Ask(this, r.Machine.Name, "Bu makine kapatılsın mı?", "Bot durur, oyun kapanır, Windows normal şekilde kapanır."))
                Background.Forget(DoAsync(async () => (await _care.CloseAsync(r, cut: false)).Text), "Makineler");
        });
        _cut = Button("Gücünü kes", "bolt", ButtonKind.Danger, () =>
        {
            if (Chosen is { } r && AskBox.Ask(this, r.Machine.Name, "Makinenin gücü kesilsin mi?", "Fişi çekmek gibidir: kaydedilmemiş ne varsa gider. Yalnız normal kapanmıyorsa kullan.", kind: AskBox.Kind.Danger))
                Background.Forget(DoAsync(async () => (await _care.CloseAsync(r with { Bot = null }, cut: true)).Text), "Makineler");
        });
        _all = Button("Hepsini kapat", "stop", ButtonKind.Danger, () =>
        {
            var on = _rows.Where(r => r.Machine.On && r.Doing.Length == 0).ToList();
            if (on.Count > 0 && AskBox.Ask(this, "Bütün makineler", $"Açık {on.Count} makinenin hepsi kapatılsın mı?", "Windows normal şekilde kapanır; iki dakikada kapanmayanın gücü kesilir.", kind: AskBox.Kind.Danger))
                Background.Forget(DoAsync(async () => string.Join("  ", (await Task.WhenAll(on.Select(r => _care.CloseAsync(r, cut: true)))).Select(t => t.Text))), "Makineler");
        });
        _said = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = Theme.GoldLight, Font = _small, TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(_said);
        Load += (_, _) => { Fx.Polish(this); Arrange(); Background.Forget(LookAsync(), "Makineler"); _timer.Start(); };
        Resize += (_, _) => Arrange();
        _timer.Tick += async (_, _) => await Background.StepAsync("Makineler", LookAsync);
        FormClosed += (_, _) => { _timer.Dispose(); _bold.Dispose(); _small.Dispose(); };
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);
    private MachineCare.Row? Chosen => _rows.Find(r => r.Machine.File == _chosen);

    private void Arrange()
    {
        int w = ClientSize.Width, h = ClientSize.Height, pad = P(12), high = P(36), gap = P(8);
        int y = h - pad - high, x = pad;
        foreach (var (button, wide) in new[] { (_open, 92), (_close, 100), (_cut, 124) })
        {
            button.SetBounds(x, y, P(wide), high);
            x += P(wide) + gap;
        }
        _all.SetBounds(w - pad - P(132), y, P(132), high);
        _said.SetBounds(pad, y - P(28), w - 2 * pad, P(24));
        _list.SetBounds(pad, pad, w - 2 * pad, y - P(34) - pad);
    }

    private async Task LookAsync()
    {
        if (_looking || IsDisposed)
            return;
        _looking = true;
        try
        {
            var rows = await _care.LookAsync();
            if (!IsDisposed)
                Show(rows);
        }
        finally { _looking = false; }
    }

    internal void Show(List<MachineCare.Row> rows)
    {
        _rows = rows;
        if (rows.Count == 0)
            (_list.EmptyTitle, _list.EmptyText) = ("Makine bulunamadı", "VMware'in listesinde sanal makine yok.");
        if (Chosen == null && rows.Count > 0)
            _chosen = rows[0].Machine.File;
        _list.SetCount(rows.Count, rows.FindIndex(r => r.Machine.File == _chosen));
        Buttons();
    }

    private void Buttons()
    {
        var r = Chosen;
        bool free = r is { Doing.Length: 0 };
        _open.Enabled = free && !r!.Machine.On;
        _close.Enabled = free && r!.Machine.On;
        _cut.Enabled = free && r!.Machine.On;
        _all.Enabled = _rows.Any(x => x.Machine.On && x.Doing.Length == 0);
    }

    private async Task DoAsync(Func<Task<string>> what)
    {
        _said.Text = "";
        string text;
        try
        {
            var going = what();
            Background.Forget(LookAsync(), "Makineler"); // "Açılıyor…" at once
            text = await going;
        }
        catch (Exception ex)
        {
            // Whatever it was, the user pressed a button and is told.
            Background.Fault("Makine işlemi", ex);
            text = "⚠ Yapılamadı: " + ex.Message;
        }
        if (IsDisposed)
            return;
        _said.Text = BoardPicture.Plain(text);
        await Background.StepAsync("Makineler", LookAsync);
    }

    private void DrawRow(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _rows.Count)
            return;
        var x = _rows[row];
        var color = x.Doing.Length > 0 ? Theme.Yellow : x.Machine.On ? x.Bot != null ? Theme.Green : Theme.Yellow : Theme.Faint;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var dot = new SolidBrush(color))
            g.FillEllipse(dot, r.X + P(2), r.Y + (r.Height - P(10)) / 2, P(10), P(10));
        int left = r.X + P(24), w = r.Right - left;
        Cells.Line(g, x.Machine.Name, _bold, new Rectangle(left, r.Y + P(8), w, P(20)), x.Machine.On ? Theme.Text : Theme.Muted);
        Cells.Line(g, MachineCare.State(x), _small, new Rectangle(left, r.Y + P(28), w, P(18)), x.Doing.Length > 0 ? Theme.Yellow : Theme.Muted);
    }
}
