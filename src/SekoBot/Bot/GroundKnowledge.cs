using System.Collections;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>The cells of a map the characters really walked through (see <see cref="WalkedPaths"/>), as they were at one
/// moment: looked up hundreds of thousands of times for one way, so without a lock and without the links' texts.</summary>
internal sealed class WalkedGround
{
    private readonly BitArray _cells;
    private readonly int _x0, _y0, _w, _h;

    public WalkedGround(IReadOnlyCollection<(int X, int Y)> cells)
    {
        Count = cells.Count;
        if (Count == 0)
        {
            _cells = new BitArray(0);
            return;
        }
        (_x0, _y0) = (cells.Min(c => c.X), cells.Min(c => c.Y));
        (_w, _h) = (cells.Max(c => c.X) - _x0 + 1, cells.Max(c => c.Y) - _y0 + 1);
        _cells = new BitArray(_w * _h);
        foreach (var (x, y) in cells)
            _cells[(y - _y0) * _w + x - _x0] = true;
    }

    public int Count { get; }

    public bool Has(double x, double y)
    {
        int c = (int)Math.Floor(x / WalkedPaths.Cell) - _x0, r = (int)Math.Floor(y / WalkedPaths.Cell) - _y0;
        return c >= 0 && r >= 0 && c < _w && r < _h && _cells[r * _w + c];
    }

    /// <summary>The walked cells' middles (world units), for the map's picture.</summary>
    public IEnumerable<(double X, double Y)> Middles()
    {
        for (int i = 0; i < _cells.Length; i++)
            if (_cells[i])
                yield return ((i % _w + _x0 + 0.5) * WalkedPaths.Cell, (i / _w + _y0 + 0.5) * WalkedPaths.Cell);
    }
}

/// <summary>
/// Where the mobs of the whole map stand thick, at one moment: ground with more of them than the map has on average is dearer
/// to walk through, so a long way goes round the crowds where another is about as short. Taken once per trip and kept: the mobs
/// move, and a way chosen anew by them every moment led there and back (2026-11-28).
/// </summary>
internal sealed class CrowdMap
{
    internal const double Cell = 1000;
    /// <summary>The thickest crowd makes the ground this many times dearer at most.</summary>
    internal const float Most = 2.5f;
    /// <summary>Fewer mobs than this on a map say nothing.</summary>
    internal const int Least = 50;

    private readonly Dictionary<(int, int), float> _cost = [];

    public CrowdMap(IReadOnlyCollection<(double X, double Y)> mobs)
    {
        if (mobs.Count < Least)
            return;
        var count = new Dictionary<(int X, int Y), int>();
        foreach (var (x, y) in mobs)
        {
            var c = ((int)Math.Floor(x / Cell), (int)Math.Floor(y / Cell));
            count[c] = count.GetValueOrDefault(c) + 1;
        }
        // Each cell with its neighbours (30 m), against the average where there are mobs at all.
        var around = new Dictionary<(int X, int Y), int>();
        foreach (var ((x, y), n) in count)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    around[(x + dx, y + dy)] = around.GetValueOrDefault((x + dx, y + dy)) + n;
        double average = around.Values.Average();
        foreach (var (c, n) in around)
            if (n > average)
                _cost[c] = (float)Math.Min(Most, 1 + 0.6 * (n / average - 1));
    }

    /// <summary>Whether the straight way from a to b leads through a crowd.</summary>
    public bool On(Vec3 a, Vec3 b)
    {
        int steps = Math.Max(1, (int)Math.Ceiling(a.DistanceXY(b) / (Cell / 2)));
        return Enumerable.Range(0, steps + 1).Any(i => Cost(a.X + (b.X - a.X) * i / steps, a.Y + (b.Y - a.Y) * i / steps) > 1.2f);
    }

    /// <summary>How many times dearer a step at (x, y) is (1: no crowd).</summary>
    public float Cost(double x, double y) => _cost.GetValueOrDefault(((int)Math.Floor(x / Cell), (int)Math.Floor(y / Cell)), 1f);
}
