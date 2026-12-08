using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// The bag emptied out of the farm area (the user: "eşya boşaltımı sırasında farm alanının dışına çıkıp boşaltsın.
/// Çünkü attıklarını tekrar alıyor"): before the inventory is opened the character walks past the area's limit, the
/// items are thrown there, and the spot is kept: items lying near it are never picked up again (only important ones).
/// </summary>
internal sealed partial class VisionBrain
{
    private bool _goOutside;
    /// <summary>Set by the engine while the bag is due: the brain walks out of the farm area first.</summary>
    public bool GoOutside
    {
        get => _goOutside;
        set
        {
            if (value == _goOutside)
                return;
            _goOutside = value;
            Outside = false;
            _outSince = null;
            _leaveWay = null;
        }
    }

    /// <summary>Out of the area (or it can't be: no limit, the little map not read, too long): the bag may be emptied here.</summary>
    public bool Outside { get; private set; }
    private TimeSpan? _outSince;
    private (double X, double Y)? _leaveWay;
    private double _outBest;
    private TimeSpan _outBestAt;
    private int _outTurns;
    /// <summary>No further out in this long: another way tried.</summary>
    internal static readonly TimeSpan OutsideTurnAfter = TimeSpan.FromSeconds(8);
    /// <summary>The spots on the little map where items were thrown.</summary>
    private readonly List<(double X, double Y)> _dumps = [];
    internal IReadOnlyList<(double X, double Y)> Dumps => _dumps;

    /// <summary>Thrown this far past the area's limit (the screen shows about 10 m each way: not seen from inside).</summary>
    internal const double OutsideMetres = 12;
    /// <summary>Items within this of a spot thrown at are left lying.</summary>
    internal const double DumpMetres = 9;
    /// <summary>Walking out given up after this: thrown where it stands.</summary>
    internal static readonly TimeSpan OutsideMost = TimeSpan.FromSeconds(60);

    /// <summary>Walks out past the area's limit (true: walking this tick).</summary>
    private bool WalkOut(VisionView view, TimeSpan now, BotProfile p, List<BotAction> actions)
    {
        if (Outside)
            return false;
        int h = view.State.Height;
        double r = AreaPx(p, h);
        if (r <= 0 || view.Map is not { } fix || _home is not Point home)
        {
            Outside = true; // nowhere known to go: thrown here, as before
            return false;
        }
        double perMetre = MinimapTracker.PixelsPerMetre(h);
        double ox = fix.X - home.X, oy = fix.Y - home.Y, d = Math.Sqrt(ox * ox + oy * oy);
        if (_outSince == null)
        {
            _outSince = now;
            (_outBest, _outBestAt, _outTurns) = (d, now, 0);
            // Straight out the way it already stands from the middle (at the middle: north).
            _leaveWay = d >= 1 ? (ox / d, oy / d) : (0, -1);
            actions.Add(new NoteAction($"🧭 Eşyalar atılmadan önce farm alanının dışına çıkılıyor (sınırın {OutsideMetres:0} m ötesine); atılanlar bir daha alınmasın."));
        }
        if (d >= r + OutsideMetres * perMetre || now - _outSince.Value >= OutsideMost)
        {
            Outside = true;
            Release(actions, p);
            _dumps.Add((fix.X, fix.Y));
            actions.Add(new NoteAction(d >= r + OutsideMetres * perMetre
                ? $"🧭 Farm alanının dışına çıkıldı (merkeze {d / perMetre:0} m); eşyalar burada atılacak."
                : $"🧭 Farm alanının dışına {OutsideMost.TotalSeconds:0} saniyede çıkılamadı; eşyalar burada atılacak (bu nokta hatırlanıyor)."));
            return false;
        }
        // Not getting further out a while (a tree, a wall, mobs in the way): another way out, turned a sixth of a turn
        // each time (seen: 60 s against a tree, thrown inside the area).
        if (d > _outBest + perMetre)
            (_outBest, _outBestAt) = (d, now);
        else if (now - _outBestAt >= OutsideTurnAfter)
        {
            var (wx, wy) = _leaveWay!.Value;
            double turn = Math.PI / 3 * (++_outTurns % 2 == 1 ? 1 : -2); // left, then the other side, …
            _leaveWay = (wx * Math.Cos(turn) - wy * Math.Sin(turn), wx * Math.Sin(turn) + wy * Math.Cos(turn));
            (_outBest, _outBestAt) = (d, now);
            actions.Add(new NoteAction("🧭 Dışarı çıkarken ilerlenemiyor; başka yönden çıkılıyor."));
        }
        var way = _leaveWay!.Value;
        Enter(BotPhase.Moving, now);
        WalkMap(way.X, way.Y, view, now, p, actions, "farm alanının dışına çıkarken yürüyemiyor");
        return true;
    }

    /// <summary>Items lying near a spot thrown at are left there (the important ones still taken).</summary>
    private VisionView LeaveDumped(VisionView view)
    {
        if (_dumps.Count == 0 || view.Items.Count == 0 || view.Map == null)
            return view;
        double most = DumpMetres * MinimapTracker.PixelsPerMetre(view.State.Height);
        List<ScreenItem>? items = null;
        for (int i = 0; i < view.Items.Count; i++)
        {
            var item = view.Items[i];
            if (item.Skip || item.Important || MobOnMap(new Point(item.Label.X + item.Label.Width / 2, item.Label.Bottom), view) is not { } at
                || !_dumps.Any(s => Math.Sqrt(Math.Pow(s.X - at.X, 2) + Math.Pow(s.Y - at.Y, 2)) <= most))
                continue;
            items ??= [.. view.Items];
            items[i] = item with { Skip = true };
        }
        return items == null ? view : view with { Items = items };
    }
}
