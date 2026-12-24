using System.Text.Json;
using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>"Ping": each bot's delay to the game's server over hours to weeks, how much it sways, and how often it was cut off.</summary>
internal sealed partial class InsightForm
{
    private Card _pingCard = null!, _pingList = null!;
    private PingChart _pingChart = null!;
    private ProTable _pings = null!;
    private NavButton[] _pingSpans = [];
    private int _pingSpan = 1;
    private string? _pingWho;
    private SortedDictionary<string, LinkBook> _links = new(StringComparer.CurrentCultureIgnoreCase);
    private Dictionary<string, BotCard> _pingNow = new(StringComparer.CurrentCultureIgnoreCase);
    private sealed record PingRow(string Name, Color Color, string Vpn, int? Now, LinkStep All);
    private List<PingRow> _pingRows = [];
    private static readonly (string Name, int Minutes, int Count)[] PingSpans = [("3 saat", 5, 36), ("24 saat", 10, 144), ("7 gün", 60, 168), ("30 gün", 360, 120)];

    private void BuildPing()
    {
        _pingCard = new Card { Caption = "OYUN SUNUCUSUNA GECİKME" };
        Controls.Add(_pingCard);
        _pingChart = new PingChart();
        _pingCard.Controls.Add(_pingChart);
        _pingSpans = [.. PingSpans.Select((s, i) => Segment(_pingCard, s.Name, "", () => { _pingSpan = i; FillPing(); }))];
        _pingList = new Card();
        Controls.Add(_pingList);
        _pings = new ProTable { EmptyIcon = "globe", EmptyTitle = "Henüz ölçüm yok", EmptyText = "Botlar yeni sürüme geçip oyuna girince ping'leri burada toplanır." };
        _pings.SetColumns(new("KARAKTER", 170, Flex: true, Sorts: false), new("ŞU AN", 84, Right: true, Sorts: false), new("ORTALAMA", 92, Right: true, Sorts: false), new("EN DÜŞÜK – EN YÜKSEK", 150, Right: true, Drop: 2, Sorts: false),
            new("DALGALANMA", 104, Right: true, Sorts: false), new("CEVAPSIZ", 88, Right: true, Drop: 1, Sorts: false), new("OYUNDAN DÜŞME", 118, Right: true, Sorts: false), new("IP DEĞİŞMESİ", 104, Right: true, Drop: 3, Sorts: false));
        _pings.Cell = DrawPing;
        _pings.Mark = row => row < _pingRows.Count ? _pingRows[row].Color : null;
        _pings.Tip = (_, column) => column switch
        {
            4 => "Art arda iki ölçüm arasındaki ortalama fark: küçükse bağlantı kararlı",
            5 => "Sunucunun hiç cevap vermediği ölçümler",
            6 => "Planlı molalar sayılmaz; sunucu bakımı da olabilir",
            _ => null,
        };
        _pings.Picked += row =>
        {
            string? who = row < _pingRows.Count ? _pingRows[row].Name : null;
            _pingWho = who == _pingWho ? null : who;
            DrawPings();
        };
        _pingList.Controls.Add(_pings);
    }

    private static Dictionary<string, BotCard> CardsNow(string folder)
    {
        var all = new Dictionary<string, BotCard>(StringComparer.CurrentCultureIgnoreCase);
        if (Directory.Exists(folder))
            foreach (string path in Directory.EnumerateFiles(folder, "*" + AllLogs.StatusEnd))
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromMinutes(5) && JsonSerializer.Deserialize<BotCard>(File.ReadAllText(path)) is { } card)
                        all[Path.GetFileName(path)[..^AllLogs.StatusEnd.Length]] = card;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return all;
    }

    internal void FillPing()
    {
        var (_, minutes, count) = PingSpans[_pingSpan];
        var utc = DateTime.UtcNow;
        _pingRows = [.. _links.Select(l => new PingRow(l.Key, ColorOf(l.Key), l.Value.Vpn, _pingNow.GetValueOrDefault(l.Key)?.Ping, LinkBook.Sum(l.Value.Line(utc, minutes, count).OfType<LinkStep>(), utc)))
            .Where(r => r.All.N + r.All.Lost > 0).OrderBy(r => r.All.Mean ?? 9999)];
        if (_pingRows.All(r => r.Name != _pingWho))
            _pingWho = null;
        _pings.SetCount(_pingRows.Count);
        DrawPings();
        Arrange();
    }

    private void DrawPings()
    {
        for (int i = 0; i < _pingSpans.Length; i++)
            _pingSpans[i].Selected = i == _pingSpan;
        var (_, minutes, count) = PingSpans[_pingSpan];
        var utc = DateTime.UtcNow;
        var last = LinkMeter.StepOf(utc, minutes);
        _pingChart.Show([.. _pingRows.Select(r => new PingChart.Series(r.Name, r.Color, _links[r.Name].Line(utc, minutes, count)))],
            [.. Enumerable.Range(0, count).Select(i => last.AddMinutes(-(double)minutes * (count - 1 - i)).ToLocalTime())], minutes, _pingWho);
    }

    private void DrawPing(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _pingRows.Count)
            return;
        var p = _pingRows[row];
        var a = p.All;
        switch (column)
        {
            case 0: Cells.Two(g, r, p.Name, _name, Theme.Text, p.Vpn.Length > 0 ? p.Vpn : "VPN görülmedi", _small, Theme.Muted); break;
            case 1: Cells.Line(g, p.Now is int now ? now + " ms" : "—", _name, r, p.Now is int n ? PingChart.Tint(n) : Theme.Faint, right: true); break;
            case 2: Cells.Line(g, a.Mean is double m ? $"{m:0} ms" : "—", _name, r, a.Mean is double t ? PingChart.Tint(t) : Theme.Faint, right: true); break;
            case 3: Cells.Line(g, a.N > 0 ? $"{a.Min} – {a.Max} ms" : "—", _body, r, Theme.Muted, right: true); break;
            case 4: Cells.Line(g, a.N > 1 ? $"± {a.Sway / a.N:0.#} ms" : "—", _body, r, Theme.Text, right: true); break;
            case 5:
                double lost = 100.0 * a.Lost / (a.N + a.Lost);
                Cells.Line(g, $"%{lost:0.#}", _body, r, lost >= 2 ? Theme.Yellow : Theme.Muted, right: true);
                break;
            case 6: Cells.Line(g, a.Drops > 0 ? a.Drops + " kez" : "yok", _body, r, a.Drops > 0 ? Theme.Red : Theme.Muted, right: true); break;
            case 7: Cells.Line(g, a.Moves > 0 ? a.Moves + " kez" : "yok", _body, r, a.Moves > 0 ? Theme.Yellow : Theme.Muted, right: true); break;
        }
    }

    private void ArrangePing(int gap, int y, int inner, int bottom)
    {
        _pingCard.Visible = _pingList.Visible = _tab == Tab.Ping;
        if (_tab != Tab.Ping)
            return;
        int table = Math.Min(P(30) + Math.Max(2, _pingRows.Count) * P(46) + P(14), (bottom - y - gap) / 2);
        _pingCard.SetBounds(gap, y, inner, bottom - y - gap - table);
        for (int i = 0; i < _pingSpans.Length; i++)
            Place(_pingSpans[i], inner - P(10) - (_pingSpans.Length - i) * P(74), P(6), P(70), P(26));
        Place(_pingChart, P(6), P(38), inner - P(12), _pingCard.Height - P(44));
        _pingList.SetBounds(gap, bottom - table, inner, table);
        Place(_pings, P(6), P(6), inner - P(12), table - P(12));
    }
}
