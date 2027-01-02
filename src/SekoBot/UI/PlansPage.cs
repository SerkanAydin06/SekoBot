using SekoBot.Bot;
using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>The center's "Planlar": what is done by itself at which time, and a line to add one.</summary>
internal sealed class PlansPage : Panel
{
    private readonly CenterForm.Links _links;
    private readonly string? _file;
    private readonly string _folder;
    private readonly Card _bar, _card;
    private readonly TextBox _clock;
    private readonly Field _clockField;
    private readonly ComboBox _days, _work, _who;
    private readonly ProButton _add;
    private readonly Label _note;
    private readonly ProTable _list;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 5000 };
    private readonly Font _big = new("Segoe UI", 13f, FontStyle.Bold), _bold = new("Segoe UI", 9.5f, FontStyle.Bold), _small = new("Segoe UI", 8.5f);
    private List<Plan> _plans = [];
    private List<string> _bots = [], _machines = [];
    private bool _looking, _machinesKnown;

    internal PlansPage(string folder, CenterForm.Links links, string? file = null)
    {
        (_folder, _links, _file) = (folder, links, file);
        BackColor = Theme.Background;
        DoubleBuffered = true;
        _bar = new Card();
        Controls.Add(_bar);
        _clock = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Inset, ForeColor = Theme.Text, Font = new Font("Segoe UI", 11f), PlaceholderText = "09:00", MaxLength = 5, TextAlign = HorizontalAlignment.Center };
        _clockField = new Field(_clock);
        _bar.Controls.Add(_clockField);
        ComboBox Choice()
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9.5f), MaxDropDownItems = 16 };
            _bar.Controls.Add(box);
            Fx.DarkList(box);
            return box;
        }
        _days = Choice();
        _days.Items.AddRange(["Her gün", "Bir kez", "Hafta içi", "Hafta sonu"]);
        _days.SelectedIndex = 0;
        _work = Choice();
        _work.Items.AddRange([.. Works.Select(w => w.Name)]);
        _who = Choice();
        _work.SelectedIndex = 0;
        _work.SelectedIndexChanged += (_, _) => FillWho();
        _add = new ProButton { Text = "Plan ekle", Icon = "plus", Kind = ButtonKind.Gold, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        _add.Click += (_, _) => Add();
        _clock.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter)
                return;
            e.SuppressKeyPress = true;
            Add();
        };
        _bar.Controls.Add(_add);
        _note = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = Theme.Muted, Font = _small, TextAlign = ContentAlignment.MiddleLeft, Text = Hint };
        _bar.Controls.Add(_note);
        _card = new Card();
        Controls.Add(_card);
        _list = new ProTable
        {
            RowUnits = 58, EmptyIcon = "clock", EmptyTitle = "Henüz plan yok",
            EmptyText = "Örnek: her gün 09:00'da bütün makineler kapansın, 01:00'de botlar farma geçsin. Yapılınca Telegram'a haber gelir.",
        };
        _list.SetColumns(new ProTable.Column("SAAT", 84, Sorts: false), new ProTable.Column("İŞ", 220, Sorts: false), new ProTable.Column("SIRADAKİ", 150, Sorts: false),
            new ProTable.Column("SON SEFER", 300, Flex: true, Drop: 1, Sorts: false), new ProTable.Column("", 76, Sorts: false), new ProTable.Column("", 40, Sorts: false));
        _list.Buttons.Add(4);
        _list.Buttons.Add(5);
        _list.Cell = Draw;
        _list.Mark = row => row < _plans.Count && _plans[row].On ? Theme.Gold : null;
        _list.Tip = (row, column) => row >= _plans.Count ? null : column switch { 3 => _plans[row].Result, 4 => _plans[row].On ? "Planı durdur (silinmez)" : "Planı yeniden aç", 5 => "Planı sil", _ => null };
        _list.ButtonClicked += (row, column) => { if (row < _plans.Count) Pressed(_plans[row], column); };
        _card.Controls.Add(_list);
        _timer.Tick += async (_, _) => await Background.StepAsync("Planlar sayfası", LookAsync);
        Resize += (_, _) => Arrange();
        VisibleChanged += (_, _) => { if (Visible) Background.Forget(LookAsync(), "Planlar sayfası"); };
    }

    private const string Hint = "Bu bilgisayar ve Merkez (ya da bot) o saatte açık olmalı; en çok 10 dakika gecikmeyle yapılır.";

    /// <summary>What can be planned here (machines only where there are some).</summary>
    private (string What, string Name)[] Works => _links.Machines != null ? Plans.Works : [.. Plans.Works.Where(w => !w.What.StartsWith("makine", StringComparison.Ordinal))];
    private string What => Works[Math.Max(0, _work.SelectedIndex)].What;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Arrange();
        FillWho();
        _timer.Start();
        Background.Forget(LookAsync(), "Planlar sayfası");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _big.Dispose();
            _bold.Dispose();
            _small.Dispose();
        }
        base.Dispose(disposing);
    }

    private int P(float units) => (int)MathF.Round(units * DeviceDpi / 96f);

    private void Arrange()
    {
        int w = Width, h = Height, gap = P(10);
        if (w < 100 || h < 100 || _list == null)
            return;
        SuspendLayout();
        int inner = w - 2 * gap, tall = P(92), pad = P(14), high = P(34), y = P(14);
        _bar.SetBounds(gap, gap, inner, tall);
        int add = P(128), clock = P(84), left = inner - 2 * pad - add - clock - 4 * P(8);
        int days = left * 24 / 100, work = left * 40 / 100, who = left - days - work, x = pad;
        _clockField.SetBounds(x, y, clock, high);
        x += clock + P(8);
        foreach (var (box, wide) in new[] { (_days, days), (_work, work), (_who, who) })
        {
            // As tall as the clock's box (a list's height follows its line height only).
            int line = high - 6;
            if (box.ItemHeight != line)
                box.ItemHeight = line;
            box.SetBounds(x, y, wide, high);
            x += wide + P(8);
        }
        _add.SetBounds(inner - pad - add, y, add, high);
        _note.SetBounds(pad, y + high + P(8), inner - 2 * pad, P(22));
        _card.SetBounds(gap, gap + tall + gap, inner, h - tall - 3 * gap);
        _list.SetBounds(P(6), P(6), inner - P(12), _card.Height - P(12));
        ResumeLayout(true);
    }

    private void FillWho()
    {
        bool machine = What.StartsWith("makine", StringComparison.Ordinal);
        List<string> names = [machine ? "Bütün makineler" : "Bütün botlar", .. machine ? _machines : _bots];
        if (_who.Items.Cast<string>().SequenceEqual(names))
            return;
        string? chosen = _who.SelectedItem as string;
        _who.Items.Clear();
        _who.Items.AddRange([.. names]);
        _who.SelectedIndex = chosen != null && names.IndexOf(chosen) is > 0 and var at ? at : 0;
    }

    internal async Task LookAsync()
    {
        if (_looking || IsDisposed || !Visible)
            return;
        _looking = true;
        try
        {
            var plans = await Task.Run(() => Plans.Load(_file));
            var bots = await Task.Run(() => BotWatch.Read(_folder).Select(b => b.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList());
            if (IsDisposed)
                return;
            _bots = bots;
            if (plans != null)
                Fill(plans);
            if (!_machinesKnown && _links.Machines is { } care)
            {
                var rows = await care.LookAsync();
                _machinesKnown = true; // failed: asked again at the next look
                if (IsDisposed)
                    return;
                _machines = rows.ConvertAll(r => r.Machine.Name);
            }
            if (!_who.DroppedDown)
                FillWho();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { _looking = false; }
    }

    private void Fill(List<Plan> plans)
    {
        _plans = plans;
        _list.SetCount(plans.Count, -1);
        _list.Invalidate();
    }

    private void Say(string text, bool wrong) => (_note.ForeColor, _note.Text) = (wrong ? Theme.Yellow : Theme.Green, text);

    private void Add()
    {
        if (Plans.ClockOf(_clock.Text) is not int at)
        {
            Say("Saati böyle yaz: 09:00", true);
            _clock.Focus();
            return;
        }
        var plan = new Plan
        {
            At = at, Days = _days.SelectedIndex switch { 1 => PlanDays.Once, 2 => PlanDays.Weekdays, 3 => PlanDays.Weekend, _ => PlanDays.Daily },
            What = What, Who = _who.SelectedIndex > 0 ? (string)_who.SelectedItem! : Plans.All, Since = DateTime.Now,
        };
        if (plan.What == "makinekapat" && !AskBox.Ask(FindForm(), "Plan", "Bu plan eklensin mi?", $"{Plans.Words(plan)}. Windows normal şekilde kapanır; iki dakikada kapanmayan makinenin gücü kesilir."))
            return;
        if (_plans.Any(p => p.On && p.At == plan.At && p.What == plan.What && p.Who == plan.Who && p.Days == plan.Days))
        {
            Say("Bu plan zaten var.", true);
            return;
        }
        if (_plans.Count >= Plans.Most || !Plans.Change(all => all.Add(plan), _file))
        {
            Say(_plans.Count >= Plans.Most ? "Çok fazla plan var; önce birini sil." : "Kaydedilemedi; biraz sonra yeniden dene.", true);
            return;
        }
        _links.Log($"🗓 Plan eklendi: {Plans.Words(plan)}");
        Say($"Eklendi: {Plans.Words(plan)}" + (Plans.Next(plan, DateTime.Now) is { } next ? $" ({PlansText.When(next, DateTime.Now)})" : ""), false);
        _clock.Clear();
        Background.Forget(LookAsync(), "Planlar sayfası");
    }

    private void Pressed(Plan plan, int column)
    {
        if (column == 5 && !AskBox.Ask(FindForm(), "Plan", "Bu plan silinsin mi?", Plans.Words(plan), "Sil", "Vazgeç", AskBox.Kind.Danger))
            return;
        Plans.Change(all =>
        {
            if (all.Find(p => p.Id == plan.Id) is not { } kept)
                return;
            if (column == 5)
                all.Remove(kept);
            else
                (kept.On, kept.Since) = (!kept.On, DateTime.Now);
        }, _file);
        Background.Forget(LookAsync(), "Planlar sayfası");
    }

    private void Draw(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _plans.Count)
            return;
        var p = _plans[row];
        var ink = p.On ? Theme.Text : Theme.Faint;
        Rectangle top = r with { Y = r.Y + P(9), Height = P(20) }, low = r with { Y = r.Y + P(30), Height = P(18) };
        switch (column)
        {
            case 0:
                Cells.Line(g, p.Clock, _big, r, p.On ? Theme.GoldLight : Theme.Faint);
                break;
            case 1:
                Cells.Line(g, Plans.WorkName(p.What), _bold, top, ink);
                Cells.Line(g, Plans.WhoName(p), _small, low, Theme.Muted);
                break;
            case 2:
                Cells.Line(g, !p.On ? p.Days == PlanDays.Once && p.Last != default ? "Yapıldı" : "Durduruldu" : Plans.Next(p, DateTime.Now) is { } next ? PlansText.When(next, DateTime.Now) : "—", _bold, top, ink);
                Cells.Line(g, Plans.DayNames[(int)p.Days], _small, low, Theme.Muted);
                break;
            case 3:
                Cells.Line(g, p.Result.Length > 0 ? BoardPicture.Plain(p.Result) : "Henüz yapılmadı", _small, r, p.Result.Contains('⚠') || p.Result.Contains("atlandı") ? Theme.Yellow : Theme.Muted);
                break;
            case 4:
                Cells.Line(g, p.On ? "Durdur" : "Aç", _bold, r, _list.Over == (row, column) ? Theme.GoldLight : Theme.Muted);
                break;
            case 5:
                int s = P(16);
                Icons.Draw(g, "x", new RectangleF(r.X + (r.Width - s) / 2f, r.Y + (r.Height - s) / 2f, s, s), _list.Over == (row, column) ? Theme.Red : Theme.Muted);
                break;
        }
    }
}
