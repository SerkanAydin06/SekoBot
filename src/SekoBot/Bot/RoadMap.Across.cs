using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// GÖRÜNTÜ mode's way across a map (to the seller and back), by the roads (the user: "yolları kullanarak gidecek ki
/// takılmasın"; seen: with no road within 80 m of the farm area the way was a straight line through the trees and the
/// bot got caught in them): to the nearest road, along it to where it comes nearest the goal, off it to the goal. The
/// stretches off the road go round the mountains and the spots the bot got caught in (<see cref="WayAcross"/>).
/// </summary>
internal sealed partial class RoadMap
{
    /// <summary>A step off the road costs this many road steps (the road is worth a long detour).</summary>
    internal const float OffRoadCost = 6f;
    /// <summary>The search is kept to the box round both ends grown by this (world units, 300 m) or by half the way's
    /// length, whichever is more: many SekoBots run at once, a whole big map's arrays are too much memory.</summary>
    internal const double AcrossMargin = 30000;

    /// <summary>The road is looked for this far round each end of a trip (world units, 500 m).</summary>
    internal const double TripRoadReach = 50000;

    /// <summary>
    /// The way for a trip: by the roads (onto the nearest road, along it, off it where it comes nearest the goal) unless
    /// the character is already nearer the goal than the road comes, then across the fields straight for the goal; the stretches off the road round mountains and <paramref name="slow"/>.
    /// Null: no way at all (an end off the map, walled off by mountains).
    /// </summary>
    internal Across? TripWay((double X, double Y) from, (double X, double Y) to, IReadOnlyList<(double X, double Y, double R)>? slow = null)
    {
        static double Far((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        var along = WayAlong(new Vec3(from.X, from.Y, 0), new Vec3(to.X, to.Y, 0), TripRoadReach, slow);
        if (along is { Count: > 0 })
        {
            (double X, double Y) onto = (along[0].X, along[0].Y), off = (along[^1].X, along[^1].Y);
            // By the road whatever it costs, to where it comes nearest the goal (the user: "her ne olursa olsun bot farm
            // alanına en yakın yola kadar sürekli yoldan yürümeli": off the road the ground is rough, on it only mobs
            // move about). Across the fields only when the character is already nearer the goal than the road gets.
            if (Far(from, to) > Far(off, to))
            {
                var corners = new List<(double X, double Y)>();
                if (Far(from, onto) > Cell * 1.5)
                {
                    if (WayAcross(from, onto, slow) is not { } toRoad)
                        return WayAcross(from, to, slow);
                    corners.AddRange(toRoad.Corners);
                }
                corners.AddRange(along.Skip(1).Select(v => (v.X, v.Y)));
                if (Far(off, to) > Cell * 1.5)
                {
                    if (WayAcross(off, to, slow) is not { } fromRoad)
                        return WayAcross(from, to, slow);
                    corners.AddRange(fromRoad.Corners);
                }
                if (corners.Count == 0 || corners[^1] != to)
                    corners.Add(to);
                return Measured(from, corners);
            }
        }
        return WayAcross(from, to, slow);
    }

    /// <summary>A way's length and how much of it is on the road (looked at every half metre).</summary>
    internal Across Measured((double X, double Y) from, List<(double X, double Y)> corners)
    {
        double metres = 0;
        int all = 0, onRoad = 0;
        var was = from;
        foreach (var c in corners)
        {
            double len = Math.Sqrt((c.X - was.X) * (c.X - was.X) + (c.Y - was.Y) * (c.Y - was.Y));
            metres += len / 100;
            int steps = Math.Max(1, (int)Math.Ceiling(len / 50));
            for (int i = 0; i < steps; i++)
            {
                double t = (double)i / steps;
                all++;
                if (OnRoad(was.X + (c.X - was.X) * t, was.Y + (c.Y - was.Y) * t))
                    onRoad++;
            }
            was = c;
        }
        return new Across(corners, metres, all > 0 ? (double)onRoad / all : 0);
    }

    /// <summary>A way across: its corners (world units, the last the goal itself), its length (metres), and how much
    /// of it is on the road (0..1).</summary>
    internal sealed record Across(List<(double X, double Y)> Corners, double Metres, double RoadShare);

    /// <summary>
    /// The cheapest way across the fields from <paramref name="from"/> to <paramref name="to"/> (world units): road steps by the road's
    /// cost (its middle cheapest), field steps <see cref="OffRoadCost"/>, mountains shut; steps inside the round
    /// places of <paramref name="slow"/> (where the bot got caught) cost <see cref="SlowCost"/> times more. Null: an
    /// end off the map, or the goal walled off by mountains (within the box searched).
    /// </summary>
    internal Across? WayAcross((double X, double Y) from, (double X, double Y) to,
        IReadOnlyList<(double X, double Y, double R)>? slow = null)
    {
        // The cells searched: a box round both ends (indexes below are of this box).
        double grow = Math.Max(AcrossMargin, Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y)) / 2);
        int c0 = Math.Max(0, (int)Math.Floor((Math.Min(from.X, to.X) - grow - StartX) / Cell));
        int r0 = Math.Max(0, (int)Math.Floor((Math.Min(from.Y, to.Y) - grow - StartY) / Cell));
        int c1 = Math.Min(Columns - 1, (int)Math.Floor((Math.Max(from.X, to.X) + grow - StartX) / Cell));
        int r1 = Math.Min(Rows - 1, (int)Math.Floor((Math.Max(from.Y, to.Y) + grow - StartY) / Cell));
        int w = c1 - c0 + 1, h = r1 - r0 + 1;
        if (w <= 0 || h <= 0)
            return null;
        int CellOf(double x, double y)
        {
            int c = (int)Math.Floor((x - StartX) / Cell) - c0, r = (int)Math.Floor((y - StartY) / Cell) - r0;
            return c < 0 || r < 0 || c >= w || r >= h ? -1 : r * w + c;
        }
        // A box cell's index on the whole map.
        int Whole(int i) => (i / w + r0) * Columns + i % w + c0;
        int start = CellOf(from.X, from.Y), goal = CellOf(to.X, to.Y);
        if (start < 0 || goal < 0)
            return null;
        double X(int i) => StartX + (i % w + c0 + 0.5) * Cell;
        double Y(int i) => StartY + (i / w + r0 + 0.5) * Cell;
        var roadCost = Costs();
        float Slow(int i)
        {
            if (slow == null)
                return 1;
            double x = X(i), y = Y(i);
            foreach (var s in slow)
                if ((x - s.X) * (x - s.X) + (y - s.Y) * (y - s.Y) < s.R * s.R)
                    return SlowCost;
            return 1;
        }
        // The two ends are walkable whatever is drawn there (the bot stands at one).
        float Step(int i)
        {
            int whole = Whole(i);
            if (_mountain != null && _mountain[whole] && i != start && i != goal)
                return float.PositiveInfinity;
            return (roadCost[whole] > 0 ? roadCost[whole] : OffRoadCost) * Slow(i);
        }
        var cost = new float[w * h];
        Array.Fill(cost, float.MaxValue);
        var came = new int[w * h];
        var open = new PriorityQueue<int, float>();
        int gc = goal % w, gr = goal / w;
        float Guess(int i) => (float)Math.Sqrt((i % w - gc) * (i % w - gc) + (i / w - gr) * (i / w - gr)) * MiddleCost;
        cost[start] = 0;
        open.Enqueue(start, Guess(start));
        bool found = false;
        while (open.TryDequeue(out int i, out float pri))
        {
            if (i == goal)
            {
                found = true;
                break;
            }
            if (pri - Guess(i) > cost[i] + 0.01f)
                continue;
            int x = i % w, y = i / w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if ((dx == 0 && dy == 0) || nx < 0 || ny < 0 || nx >= w || ny >= h)
                        continue;
                    int n = ny * w + nx;
                    float step = Step(n);
                    if (float.IsPositiveInfinity(step))
                        continue;
                    float c = cost[i] + (dx != 0 && dy != 0 ? 1.4142f : 1f) * step;
                    if (c < cost[n])
                    {
                        cost[n] = c;
                        came[n] = i;
                        open.Enqueue(n, c + Guess(n));
                    }
                }
        }
        if (!found)
            return null;
        var cells = new List<int>();
        for (int i = goal; i != start; i = came[i])
            cells.Add(i);
        cells.Add(start);
        cells.Reverse();

        // Only the corners: on in a straight line while no point of it costs more than the way's own steps there (a
        // road stretch stays on the road, a field stretch never cuts a mountain or a place the bot got caught).
        bool Straight(int a, int b)
        {
            double ax = X(cells[a]), ay = Y(cells[a]), bx = X(cells[b]), by = Y(cells[b]);
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) / (Cell * 0.5)));
            for (int s = 1; s < steps; s++)
            {
                double t = (double)s / steps;
                int here = CellOf(ax + (bx - ax) * t, ay + (by - ay) * t);
                if (here < 0)
                    return false;
                float onWay = Step(cells[Math.Clamp(a + (int)Math.Round(t * (b - a)), a, b)]);
                if (Step(here) > Math.Max(CornerCost, onWay) + 0.01f)
                    return false;
            }
            return true;
        }
        var corners = new List<(double X, double Y)>();
        int k = 0;
        while (k < cells.Count - 1)
        {
            int far = k + 1;
            while (far + 1 < cells.Count && Straight(k, far + 1))
                far++;
            corners.Add((X(cells[far]), Y(cells[far])));
            k = far;
        }
        // The last corner is the goal itself (not its cell's middle).
        if (corners.Count == 0)
            corners.Add(to);
        else
            corners[^1] = to;
        return Measured(from, corners);
    }
}
