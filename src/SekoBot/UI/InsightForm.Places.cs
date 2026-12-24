using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>"Analiz" → Moblar → "Farm yerleri": what every place farmed at brings an hour (<see cref="FarmPlaces"/>).</summary>
internal sealed partial class InsightForm
{
    private ComboBox _mobView = null!, _placeSpan = null!, _placeSort = null!;
    private ProTable _places = null!;
    private List<FarmPlaces.Place> _placeRows = [];
    private FarmPlaces.Place? _bestPlace;

    private bool PlacesShown => _mobView.SelectedIndex == 1;

    /// <summary>The window on the places' list.</summary>
    internal void ShowPlaces()
    {
        Show(Tab.Mobs);
        _mobView.SelectedIndex = 1;
    }

    private void BuildPlaces()
    {
        ComboBox Pick(params string[] items)
        {
            var box = Choice(_mobFilters);
            box.Items.AddRange(items);
            box.SelectedIndex = 0;
            return box;
        }
        _mobView = Pick("Moblar", "Farm yerleri");
        _placeSpan = Pick("Son 7 gün", "Bugün", "Son 30 gün");
        _placeSort = Pick("En çok EXP", "En çok yang", "En çok mob", "En az iksir", "En uzun kalınan");
        _mobView.SelectedIndexChanged += (_, _) => { Arrange(); FillPlaces(); FillMobs(); };
        _placeSpan.SelectedIndexChanged += (_, _) => FillPlaces();
        _placeSort.SelectedIndexChanged += (_, _) => FillPlaces();
        _places = new ProTable { EmptyIcon = "trend", EmptyTitle = "Henüz ölçülmüş yer yok", EmptyText = "Botlar yeni sürümle farm yaptıkça her yerin saatlik kazancı burada toplanır." };
        _places.SetColumns(new("FARM YERİ", 190, Flex: true, Sorts: false), new("SÜRE", 84, Right: true, Sorts: false), new("EXP / SAAT", 92, Right: true, Sorts: false), new("MOB / SAAT", 88, Right: true, Drop: 1, Sorts: false),
            new("YANG / SAAT", 94, Right: true, Sorts: false), new("İKSİR / SAAT", 94, Right: true, Sorts: false), new("ÖLÜM", 60, Right: true, Sorts: false));
        _places.Cell = DrawPlace;
        _places.Mark = row => row < _placeRows.Count && _placeRows[row] == _bestPlace ? Theme.Gold : null;
        _places.Tip = (row, _) => row >= _placeRows.Count ? null : string.Join("\n", _placeRows[row].Who.Select(w =>
            $"{w.Name}{(w.Level > 0 ? $" (Sv {w.Level})" : "")}: {Span(w.Farm)}" + (w.ExpHour is double e ? $" · {Short(e)} EXP, {w.KillHour:N0} mob, {Short(w.YangHour ?? 0)} yang/saat" : "") +
            (w.PotionHour is double p ? $", {p:N0} iksir/saat" : "") + (w.Deaths > 0 ? $" · {w.Deaths} ölüm" : "")));
        _mobCard.Controls.Add(_places);
    }

    /// <summary>The filters and the table, when the places are shown (over the whole width).</summary>
    private void ArrangePlaces(int gap, int y, int inner, int bottom)
    {
        bool places = PlacesShown;
        _mobFindBox.Visible = _mobMap.Visible = _mobSort.Visible = _mobs.Visible = !places;
        _placeSpan.Visible = _placeSort.Visible = _places.Visible = places;
        Place(_mobView, P(12), P(10), P(130), P(34));
        if (!places)
            return;
        _dropCard.Visible = false;
        Place(_placeSpan, P(152), P(10), P(130), P(34));
        Place(_placeSort, P(292), P(10), P(160), P(34));
        Place(_mobCount, P(466), P(10), inner - P(480), P(34));
        _mobCard.SetBounds(gap, y, inner, bottom - y);
        Place(_places, P(6), P(6), inner - P(12), _mobCard.Height - P(12));
    }

    private void FillPlaces()
    {
        if (!PlacesShown)
            return;
        var today = DateTime.Today;
        var rows = FarmPlaces.Of(_all.Select(a => (a.Key, a.Value.Places)), _placeSpan.SelectedIndex switch { 1 => today, 2 => today.AddDays(-29), _ => today.AddDays(-6) });
        double Low(double? v) => v ?? double.MinValue;
        _bestPlace = rows.Where(p => p.All.ExpHour != null).MaxBy(p => p.All.ExpHour);
        IEnumerable<FarmPlaces.Place> sorted = _placeSort.SelectedIndex switch
        {
            1 => rows.OrderByDescending(p => Low(p.All.YangHour)), 2 => rows.OrderByDescending(p => Low(p.All.KillHour)),
            3 => rows.OrderBy(p => p.All.PotionHour ?? double.MaxValue), 4 => rows, _ => rows.OrderByDescending(p => Low(p.All.ExpHour)),
        };
        _placeRows = [.. sorted];
        _mobCount.Text = $"{_placeRows.Count:N0} yer · EXP etkinliğe, partiye ve seviyeye göre de değişir";
        _places.SetCount(_placeRows.Count, _places.Selected);
    }

    private void DrawPlace(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _placeRows.Count)
            return;
        var p = _placeRows[row];
        void Rate(double? v, Font font, Color color) => Cells.Line(g, v is double x ? Short(x) : "—", font, r, v == null ? Theme.Faint : color, right: true);
        switch (column)
        {
            case 0:
                string where = $"{MapNames.Name(p.Map)} ({p.X}, {p.Y})", who = string.Join(", ", p.Who.Select(w => w.Name));
                Cells.Two(g, r, p.Mobs.Length > 0 ? p.Mobs : where, _name, Theme.Text, p.Mobs.Length > 0 ? $"{where} · {who}" : who, _small, Theme.Muted);
                break;
            case 1: Cells.Line(g, Span(p.All.Farm), _body, r, Theme.Muted, right: true); break;
            case 2: Rate(p.All.ExpHour, _name, p == _bestPlace ? Theme.GoldLight : Theme.Text); break;
            case 3: Rate(p.All.KillHour, _body, Theme.Text); break;
            case 4: Rate(p.All.YangHour, _body, Theme.Text); break;
            case 5: Rate(p.All.PotionHour, _body, Theme.Text); break;
            default: Cells.Line(g, p.All.Deaths.ToString(), _name, r, p.All.Deaths > 0 ? Theme.Red : Theme.Faint, right: true); break;
        }
    }
}
