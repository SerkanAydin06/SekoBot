namespace SekoBot.UI;

/// <summary>The center's settings: the pages of PARDUS's own window lent to it (one set of controls, one way of saving). What
/// is in the profile goes to every bot that plays with it, within a minute or two over the pool; the rest is this computer's.</summary>
internal sealed class CenterSettings : Panel
{
    /// <param name="Everywhere">In the profile: for every bot, not only this computer.</param>
    internal sealed record Item(string Name, string Icon, string Info, bool Everywhere, Panel Page);

    /// <param name="GiveBack">The page back into its own window.</param>
    internal sealed record Source(string Profile, IReadOnlyList<Item> Items, Action<Panel> GiveBack);

    private readonly Source _source;
    private readonly Panel _host = new() { BackColor = Theme.Background };
    private readonly List<NavButton> _buttons = [];
    private readonly Font _title = new("Segoe UI", 13f, FontStyle.Bold), _info = new("Segoe UI", 9f), _caption = new("Segoe UI", 7.75f, FontStyle.Bold);
    private int _now = -1;

    internal CenterSettings(Source source)
    {
        _source = source;
        BackColor = Theme.Background;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        Controls.Add(_host);
        for (int i = 0; i < source.Items.Count; i++)
        {
            int index = i;
            var button = new NavButton { Text = source.Items[i].Name, Icon = source.Items[i].Icon, Font = new Font("Segoe UI", 9.5f) };
            button.Click += (_, _) => Go(index);
            _buttons.Add(button);
            Controls.Add(button);
        }
        Resize += (_, _) => Arrange();
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private int Left_ => P(196);

    private void Arrange()
    {
        if (Width < 200 || Height < 200)
            return;
        SuspendLayout();
        int y = P(16), row = P(36);
        bool? group = null;
        for (int i = 0; i < _buttons.Count; i++)
        {
            if (group != _source.Items[i].Everywhere)
            {
                y += (group == null ? 0 : P(12)) + P(22);
                group = _source.Items[i].Everywhere;
            }
            _buttons[i].SetBounds(P(10), y, Left_ - P(20), row);
            y += row + P(2);
        }
        _host.SetBounds(Left_ + P(10), P(70), Width - Left_ - P(20), Height - P(80));
        FitPage();
        ResumeLayout(true);
        Invalidate();
    }

    private void FitPage()
    {
        if (_now < 0 || _source.Items[_now].Page is not { } page || page.Parent != _host)
            return;
        page.Bounds = new Rectangle(0, 0, Math.Min(_host.Width, P(1180)), _host.Height);
        SettingBoard.Arrange(page);
    }

    internal void Go(int index)
    {
        if (index < 0 || index >= _source.Items.Count)
            return;
        if (_now != index)
            Release();
        _now = index;
        var page = _source.Items[index].Page;
        for (int i = 0; i < _buttons.Count; i++)
            _buttons[i].Selected = i == index;
        if (page.Parent != _host)
            _host.Controls.Add(page);
        FitPage();
        page.Visible = true;
        Fx.Polish(FindForm()!);
        Invalidate();
    }

    /// <summary>Shown again: the page it had, or the first.</summary>
    internal void Take() => Go(Math.Max(0, _now));

    /// <summary>The page borrowed goes back (another page of the center, the bot's own window opened, the end).</summary>
    internal void Release()
    {
        if (_now >= 0 && _source.Items[_now].Page is { IsDisposed: false } page && page.Parent == _host)
            _source.GiveBack(page);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Release();
            _title.Dispose();
            _info.Dispose();
            _caption.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        bool? group = null;
        for (int i = 0; i < _buttons.Count; i++)
        {
            if (group == _source.Items[i].Everywhere)
                continue;
            group = _source.Items[i].Everywhere;
            Cells.Line(g, group == true ? "BÜTÜN BOTLAR" : "BU BİLGİSAYAR", _caption, new Rectangle(P(22), _buttons[i].Top - P(22), Left_ - P(30), P(18)), Theme.Faint);
        }
        using (var line = new Pen(Theme.Border))
            g.DrawLine(line, Left_, 0, Left_, Height);
        if (_now < 0)
            return;
        var item = _source.Items[_now];
        int x = Left_ + P(12), w = Width - x - P(12);
        Cells.Line(g, item.Name, _title, new Rectangle(x, P(10), w, P(28)), Theme.Text);
        Cells.Line(g, item.Everywhere ? $"\"{_source.Profile}\" profiliyle oynayan bütün botlara 1-2 dakikada gider. {item.Info}" : $"Yalnız bu bilgisayar. {item.Info}", _info,
            new Rectangle(x, P(38), w, P(20)), item.Everywhere ? Theme.GoldLight : Theme.Muted);
    }
}
