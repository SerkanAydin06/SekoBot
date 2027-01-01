using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>The ground on the live map: hills and steep sides, walls, houses, rocks and trees, the places the bot learned to
/// keep away from and every mob of the map; each can be turned off under "Katmanlar".</summary>
internal sealed partial class LiveMap
{
    /// <summary>A map's ground and obstacles (null: not known); only asked in the memory mode.</summary>
    internal Func<string, MapTerrain?>? TerrainOf { get; init; }
    /// <summary>The ground's picture is drawn aside, the window going on meanwhile (not in the trial pictures).</summary>
    private bool BuildAside { get; init; }

    private RectangleF _layersButton;

    /// <summary>A rectangle of the world (world units).</summary>
    private readonly record struct Area(double X, double Y, double Width, double Height)
    {
        public RectangleF Box => new((float)X, (float)Y, (float)Width, (float)Height);
    }

    /// <summary>What the ground's picture was drawn from; another one is drawn when it changes.</summary>
    private readonly record struct GroundKey(string Map, int Roads, SlopeMap? Slopes, int Steep);

    private GroundKey _groundKey;
    private Task<Bitmap?>? _building;
    private GroundKey _buildingKey;
    private Area? _area;
    private MapTerrain? _terrainNow;

    private MapTerrain? TerrainFor(MapScene scene) => scene.Screen || scene.Map.Length == 0 ? null : TerrainOf?.Invoke(scene.Map);

    /// <summary>The ground's picture for the scene (null: nothing known, or the first one still being drawn); sets the map's extent.</summary>
    private Bitmap? Ground(MapScene scene)
    {
        string map = scene.Map;
        var roads = _roads = map.Length > 0 ? _roadsOf(map) : null;
        _terrainNow = TerrainFor(scene);
        var slopes = _terrainNow?.Slopes;
        if (slopes is { Columns: <= 0 } or { Rows: <= 0 })
            slopes = null;
        _area = roads != null ? new Area(roads.StartX, roads.StartY, roads.Columns * RoadMap.Cell, roads.Rows * RoadMap.Cell)
            : slopes != null ? new Area(slopes.StartX, slopes.StartY, slopes.Columns * slopes.Cell, slopes.Rows * slopes.Cell) : null;
        if (_area is not { } area)
            return null;
        if (!_profile().MapRelief)
            slopes = null;
        // What is walked over stops being steep, a cell at a time: drawn again after a good many.
        var key = new GroundKey(map, roads?.RoadCells ?? -1, slopes, (slopes?.SteepCells ?? 0) / 20_000);
        if (_building is { IsCompleted: true } done)
        {
            _building = null;
            if (done.Status == TaskStatus.RanToCompletion)
                Take(done.Result, _buildingKey);
            else
                _groundKey = _buildingKey; // told by Background; not tried again and again
        }
        if (_groundKey != key && _building == null)
        {
            if (BuildAside)
            {
                _buildingKey = key;
                _building = Task.Run<Bitmap?>(() => BuildGround(map, roads, slopes, area));
                Background.Forget(_building, "Harita zemininin çizilmesi");
            }
            else
                Take(BuildGround(map, roads, slopes, area), key);
        }
        return _groundKey.Map == map ? _ground : null;
    }

    private void Take(Bitmap? ground, GroundKey key)
    {
        _ground?.Dispose();
        _ground = ground;
        _groundKey = key;
    }

    /// <summary>A picture still being drawn when the map closes is thrown away when it is done.</summary>
    private void DropBuilding() =>
        _building?.ContinueWith(t => t.Result?.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);

    // ── The heights: lit from the top left, a line every 5 m up, the steep sides hatched ──

    /// <summary>Height between two contour lines, and between two strong ones (world units).</summary>
    private const int Contour = 500, StrongContour = 2500;

    private static void DrawRelief(Graphics g, SlopeMap slopes, Area area, int width, int height)
    {
        double step = area.Width / width;
        var px = new int[width * height];
        // The heights of one row and the one under it (a row's right neighbour is the next in it).
        double?[] RowAt(int y)
        {
            var row = new double?[width + 1];
            for (int x = 0; x <= width; x++)
                row[x] = slopes.Ground(area.X + (x + 0.5) * step, area.Y + (y + 0.5) * step);
            return row;
        }
        // How high the map lies as a whole: the low ground a little darker, the high a little lighter.
        var some = new List<double>();
        for (int y = 0; y < height; y += 23)
            for (int x = 0; x < width; x += 23)
                if (slopes.Ground(area.X + x * step, area.Y + y * step) is { } z)
                    some.Add(z);
        some.Sort();
        double low = some.Count > 0 ? some[some.Count / 20] : 0, high = some.Count > 0 ? some[some.Count * 19 / 20] : 0;
        double range = Math.Max(1000, high - low);
        int steepLine = Color.FromArgb(150, 214, 96, 58).ToArgb(), steepFill = Color.FromArgb(78, 92, 40, 30).ToArgb();
        var here = RowAt(0);
        for (int y = 0; y < height; y++)
        {
            var below = RowAt(y + 1);
            for (int x = 0; x < width; x++)
            {
                int at = y * width + x;
                if (here[x] is not { } z)
                {
                    px[at] = Color.FromArgb(150, 8, 10, 14).ToArgb(); // no ground: outside the map
                    continue;
                }
                double right = here[x + 1] ?? z, down = below[x] ?? z;
                // Falling to the right or down: turned away from the light.
                double light = Math.Clamp(((right - z) + (down - z)) / step * 0.9, -1, 1) + Math.Clamp((z - low) / range - 0.5, -0.5, 0.5) * 0.35;
                px[at] = light >= 0 ? Color.FromArgb((int)Math.Min(120, light * 110), 255, 246, 220).ToArgb() : Color.FromArgb((int)Math.Min(170, -light * 170), 0, 0, 8).ToArgb();
                double wx = area.X + (x + 0.5) * step, wy = area.Y + (y + 0.5) * step;
                if (slopes.Steep(wx, wy))
                    px[at] = (x + y) % 7 < 2 ? steepLine : steepFill;
                else if (Crosses(z, right, down, Contour))
                    px[at] = Color.FromArgb(Crosses(z, right, down, StrongContour) ? 120 : 52, 232, 214, 170).ToArgb();
            }
            here = below;
        }
        using var relief = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = relief.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < height; y++)
            System.Runtime.InteropServices.Marshal.Copy(px, y * width, data.Scan0 + y * data.Stride, width);
        relief.UnlockBits(data);
        g.DrawImage(relief, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
    }

    private static bool Crosses(double z, double right, double down, int every)
    {
        double level = Math.Floor(z / every);
        return Math.Floor(right / every) != level || Math.Floor(down / every) != level;
    }

    // ── What stands on it ──

    private enum Stands { Wall, House, Rock, Tree, Thing }
    private sealed record Solid(Stands Kind, float[] Points, float X0, float Y0, float X1, float Y1, double Cx, double Cy, double Trunk);
    private IReadOnlyList<MapBlock>? _solidsOf;
    private int _solidsPassable;
    private List<Solid> _solids = [];

    private static Stands KindOf(MapBlock b) => b.IsTree ? Stands.Tree : MapReport.Kind(b.Name) switch
    {
        "Duvar" => Stands.Wall, "Yapı" => Stands.House, "Kaya" => Stands.Rock, "Ağaç" => Stands.Tree, _ => Stands.Thing,
    };

    private static (Color Fill, Color Edge) Look(Stands kind) => kind switch
    {
        Stands.Wall => (Color.FromArgb(52, 60, 78), Color.FromArgb(124, 138, 168)),
        Stands.House => (Color.FromArgb(104, 62, 48), Color.FromArgb(190, 126, 98)),
        Stands.Rock => (Color.FromArgb(96, 90, 84), Color.FromArgb(164, 156, 146)),
        Stands.Tree => (Color.FromArgb(70, 62, 138, 74), Color.FromArgb(120, 92, 176, 104)),
        _ => (Color.FromArgb(74, 68, 92), Color.FromArgb(132, 124, 160)),
    };

    private void DrawSolids(Graphics g, MapTerrain terrain, Func<double, double, PointF> at, double scale, float u)
    {
        int passable = terrain.Blocks.Count(b => b.Passable);
        if (!ReferenceEquals(_solidsOf, terrain.Blocks) || passable != _solidsPassable)
        {
            (_solidsOf, _solidsPassable) = (terrain.Blocks, passable);
            _solids = [.. terrain.Blocks.Where(b => b.Corners >= 3 && (!b.Passable || b.IsTree)).Select(b =>
            {
                var xs = Enumerable.Range(0, b.Corners).Select(b.X).ToList();
                var ys = Enumerable.Range(0, b.Corners).Select(b.Y).ToList();
                var (cx, cy) = b.Centre;
                return new Solid(KindOf(b), b.Points, (float)xs.Min(), (float)ys.Min(), (float)xs.Max(), (float)ys.Max(), cx, cy, b.IsTree ? b.TrunkRadius : 0);
            }).OrderByDescending(s => s.Kind)]; // the crowns first, the walls on top
        }
        var (x0, y0) = World(new Point(0, 0));
        var (x1, y1) = World(new Point(Width, Height));
        var brushes = Enum.GetValues<Stands>().ToDictionary(k => k, k => new SolidBrush(Look(k).Fill));
        var pens = Enum.GetValues<Stands>().ToDictionary(k => k, k => new Pen(Look(k).Edge, 2f * u));
        using var trunk = new SolidBrush(Color.FromArgb(235, 96, 150, 84));
        // All the edges of a kind first, its fills over them: blocks that overlap (one wall is made of many) become one shape.
        var outlines = new List<PointF[]>();
        void Fill(Stands kind)
        {
            foreach (var p in outlines)
                g.FillPolygon(brushes[kind], p);
            outlines.Clear();
        }
        Stands? now = null;
        foreach (var s in _solids)
        {
            if (now is { } before && before != s.Kind)
                Fill(before);
            now = s.Kind;
            if (s.X1 < x0 || s.X0 > x1 || s.Y1 < y0 || s.Y0 > y1)
                continue;
            float size = (float)(Math.Max(s.X1 - s.X0, s.Y1 - s.Y0) * scale);
            if (size < 2.5f)
            {
                // Too small to have a shape from here: a dot, so that it is still seen.
                var c = at(s.Cx, s.Cy);
                g.FillRectangle(brushes[s.Kind], c.X - 1, c.Y - 1, 2, 2);
                continue;
            }
            var points = new PointF[s.Points.Length / 2];
            for (int i = 0; i < points.Length; i++)
                points[i] = at(s.Points[2 * i], s.Points[2 * i + 1]);
            if (size >= 6)
                g.DrawPolygon(pens[s.Kind], points);
            if (s.Kind == Stands.Tree)
                g.FillPolygon(brushes[s.Kind], points);
            else
                outlines.Add(points);
            if (s.Trunk > 0)
            {
                // Only the trunk holds the character up; under the crown it walks.
                var c = at(s.Cx, s.Cy);
                float r = Math.Max(1.2f * u, (float)(s.Trunk * scale));
                g.FillEllipse(trunk, c.X - r, c.Y - r, 2 * r, 2 * r);
            }
        }
        if (now is { } last)
            Fill(last);
        foreach (var b in brushes.Values) b.Dispose();
        foreach (var p in pens.Values) p.Dispose();
    }

    /// <summary>The places learned by running into something there: red, hatched.</summary>
    private void DrawLearned(Graphics g, MapScene scene, Func<double, double, PointF> at, double scale, float u)
    {
        if (scene.Learned.Count == 0)
            return;
        using var fill = new HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(130, Theme.Red), Color.FromArgb(40, Theme.Red));
        using var edge = new Pen(Color.FromArgb(190, Theme.Red), 1.1f * u);
        foreach (var (x, y, radius) in scene.Learned)
        {
            var c = at(x, y);
            float r = Math.Max(1.8f * u, (float)(radius * scale));
            if (c.X < -r || c.Y < -r || c.X > Width + r || c.Y > Height + r)
                continue;
            g.FillEllipse(fill, c.X - r, c.Y - r, 2 * r, 2 * r);
            g.DrawEllipse(edge, c.X - r, c.Y - r, 2 * r, 2 * r);
        }
    }

    /// <summary>The mobs of the whole map the game doesn't draw now: small and pale; the Metin stones big, named.</summary>
    private void DrawFar(Graphics g, MapScene scene, Func<double, double, PointF> at, float u, Action<string, PointF, Color, float> tag)
    {
        using var mob = new SolidBrush(Color.FromArgb(165, 226, 160, 62));
        using var metin = new SolidBrush(Theme.Violet);
        using var ring = new Pen(Color.FromArgb(220, 255, 255, 255), 1.2f * u);
        float r = 1.9f * u, s = 6.5f * u;
        foreach (var m in scene.Far)
        {
            var c = at(m.X, m.Y);
            if (c.X < -s || c.Y < -s || c.X > Width + s || c.Y > Height + s)
                continue;
            if (!m.Metin)
            {
                g.FillEllipse(mob, c.X - r, c.Y - r, 2 * r, 2 * r);
                continue;
            }
            PointF[] stone = [new(c.X, c.Y - s), new(c.X + s, c.Y), new(c.X, c.Y + s), new(c.X - s, c.Y)];
            g.FillPolygon(metin, stone);
            g.DrawPolygon(ring, stone);
            tag(m.Name.Length > 0 ? m.Name : "Metin", c, Theme.Violet, s + 2 * u);
        }
    }

    /// <summary>The scene with what the engine knows of the whole map: its mobs (the drawn ones left out: they are on the map
    /// already) and the learned obstacles. Nothing turned off is read.</summary>
    internal static MapScene WithMap(MapScene scene, WorldSnapshot world, IReadOnlyList<WorldMob> far, IReadOnlyList<(double X, double Y, double Radius)> learned)
    {
        var drawn = world.Mobs.Select(m => m.Id).ToHashSet();
        var others = far.Where(m => !drawn.Contains(m.Id)).Select(m => new MapScene.Mob(m.Position.X, m.Position.Y, Metin: m.IsMetin) { Name = m.Name }).ToList();
        return scene with
        {
            Far = others, Learned = learned,
            Counts = scene.Counts + (far.Count > 0 ? $"  ·  haritada {far.Count(m => !m.IsMetin)} mob, {far.Count(m => m.IsMetin)} metin" : ""),
        };
    }

    // ── "Katmanlar": what is shown ──

    private float DrawLayersButton(Graphics g, MapScene scene, Action<RectangleF> glass, float u, float top)
    {
        _layersButton = RectangleF.Empty;
        if (scene.Screen || scene.Map.Length == 0 || TerrainOf == null)
            return top;
        using var bold = Sized(0.85f, FontStyle.Bold);
        const string text = "Katmanlar ▾";
        float w = Math.Max(84 * u, TextRenderer.MeasureText(text, bold).Width + 18 * u);
        var b = _layersButton = new RectangleF(Width - 12 * u - w, top, w, 26 * u);
        glass(b);
        TextRenderer.DrawText(g, text, bold, Rectangle.Round(b), Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        return b.Bottom + 6 * u;
    }

    private bool LayersClick(Point at)
    {
        if (_layersButton.IsEmpty || !_layersButton.Contains(at))
            return false;
        var p = _profile();
        var menu = new ContextMenuStrip { Font = Font };
        DarkMenu.Use(menu);
        void Layer(string text, bool on, Action<bool> set)
        {
            var item = new ToolStripMenuItem((on ? "✓  " : "     ") + text);
            item.Click += (_, _) =>
            {
                set(!on);
                EventsToggled?.Invoke();
                Invalidate();
            };
            menu.Items.Add(item);
        }
        Layer("Yükselti ve dik yamaçlar", p.MapRelief, v => p.MapRelief = v);
        Layer("Duvar, yapı, kaya ve ağaçlar", p.MapSolids, v => p.MapSolids = v);
        Layer("Botun öğrendiği engeller", p.MapLearned, v => p.MapLearned = v);
        Layer("Haritadaki bütün moblar", p.MapFarMobs, v => p.MapFarMobs = v);
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(this, Point.Round(new PointF(_layersButton.Left, _layersButton.Bottom + 2)));
        return true;
    }
}
