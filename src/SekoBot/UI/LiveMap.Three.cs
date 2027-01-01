using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>
/// The live map in three dimensions (the user, 2027-01-01: "3d muhteşem detaylı bir şeyler"): the ground with its real
/// heights, walls, houses, rocks and trees as high as they are, and everything of the flat map standing on it. Left button:
/// move, right button: turn and tilt, wheel: nearer / farther. Only drawn while shown, and anew only when something changed.
/// </summary>
internal sealed partial class LiveMap
{
    private double _yaw = 28, _pitch = 42;
    private (double Yaw, double Pitch) _turnFrom;
    private bool _turning, _threeShown;
    private RectangleF _threeButton;
    private Relief3D? _relief;
    private GroundSkin? _skin;
    private Bitmap? _skinOf, _threePicture;
    private View3D _view;
    private (View3D View, Bitmap? Ground, SlopeMap Slopes, IReadOnlyList<Prism> Prisms, GroundSkin? Skin)? _threeDrawn;
    private (bool Solids, int Passable) _skinFor;
    private IReadOnlyList<MapBlock>? _prismsOf;
    private int _prismsPassable;
    private SlopeMap? _prismsOn;
    private List<Prism> _prisms = [];
    private static readonly IReadOnlyList<Prism> NoPrisms = [];

    internal const double LowestPitch = 15, HighestPitch = 88;
    /// <summary>At most this many pixels are computed; a bigger map is drawn smaller and stretched.</summary>
    private const int MostPixels = 700_000;

    /// <summary>The heights of the map are known and nothing is edited on it (that is done from above).</summary>
    private bool ThreePossible(MapScene scene) => !scene.Screen && _terrainNow?.Slopes is { Columns: > 0, Rows: > 0 };
    private bool ThreeNow(MapScene scene) => _threeShown = _profile().MapThree && ThreePossible(scene) && !_editObstacles && !_routes && Width > 40 && Height > 40;

    private float DrawThreeButton(Graphics g, MapScene scene, Action<RectangleF> glass, float u, float top)
    {
        _threeButton = RectangleF.Empty;
        if (!ThreePossible(scene) || _editObstacles || _routes)
            return top;
        using var bold = Sized(0.85f, FontStyle.Bold);
        string text = _threeShown ? "✓ 3B harita" : "3B harita";
        float w = Math.Max(84 * u, TextRenderer.MeasureText(text, bold).Width + 18 * u);
        var b = _threeButton = new RectangleF(Width - 12 * u - w, top, w, 26 * u);
        if (_threeShown)
        {
            using var path = Theme.RoundRect(b, 8 * u);
            using var back = new SolidBrush(Color.FromArgb(230, Theme.Gold));
            g.FillPath(back, path);
        }
        else
            glass(b);
        TextRenderer.DrawText(g, text, bold, Rectangle.Round(b), _threeShown ? Accent.Tint(20, 16, 8) : Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        return b.Bottom + 6 * u;
    }

    private bool ThreeClick(Point at)
    {
        if (_threeButton.IsEmpty || !_threeButton.Contains(at))
            return false;
        _profile().MapThree = !_profile().MapThree;
        if (!_profile().MapThree)
            DropThree();
        EventsToggled?.Invoke();
        Invalidate();
        return true;
    }

    private bool ThreeDown(MouseEventArgs e)
    {
        if (!_threeShown || e.Button is not (MouseButtons.Left or MouseButtons.Right))
            return false;
        _dragFrom = e.Location;
        _dragCentre = (_cx, _cy);
        _turnFrom = (_yaw, _pitch);
        _turning = e.Button == MouseButtons.Right;
        return true;
    }

    private bool ThreeDrag(MouseEventArgs e, Point from)
    {
        if (!_threeShown)
            return false;
        if (Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) < 3)
            return true;
        if (_turning)
        {
            _yaw = (_turnFrom.Yaw - (e.X - from.X) * 0.4) % 360;
            _pitch = Math.Clamp(_turnFrom.Pitch + (e.Y - from.Y) * 0.3, LowestPitch, HighestPitch);
        }
        else
        {
            if (_whole)
                _radius = Math.Clamp(WholeRadius, 12, 450);
            _whole = false;
            var (dx, dy) = (_view with { Width = Width, Height = Height }).Dragged(e.X - from.X, e.Y - from.Y);
            _pan = (_dragCentre.X - dx, _dragCentre.Y - dy);
        }
        Invalidate();
        return true;
    }

    private double WholeRadius => _area is { } a ? Math.Max(a.Width, a.Height) / 200 * 1.05 : _radius;

    /// <summary>What was kept for the three-dimensional picture let go (the map closed or flat again).</summary>
    private void DropThree()
    {
        _threePicture?.Dispose();
        _threePicture = null;
        _relief = null;
        _skin = null;
        _skinOf = null;
        _threeDrawn = null;
        _prismsOf = null;
        _prisms = [];
    }

    /// <summary>The ground's height between the grid's cells (null outside the map).</summary>
    internal static double? SmoothGround(SlopeMap slopes, double x, double y)
    {
        double cell = slopes.Cell, gx = (x - slopes.StartX) / cell - 0.5, gy = (y - slopes.StartY) / cell - 0.5;
        double fx = gx - Math.Floor(gx), fy = gy - Math.Floor(gy), x0 = slopes.StartX + (Math.Floor(gx) + 0.5) * cell, y0 = slopes.StartY + (Math.Floor(gy) + 0.5) * cell;
        double? a = slopes.Ground(x0, y0), b = slopes.Ground(x0 + cell, y0), c = slopes.Ground(x0, y0 + cell), d = slopes.Ground(x0 + cell, y0 + cell);
        return a is { } p && b is { } q && c is { } r && d is { } s ? (p * (1 - fx) + q * fx) * (1 - fy) + (r * (1 - fx) + s * fx) * fy : slopes.Ground(x, y);
    }

    /// <summary>The game's own invisible walls ("Cube…", up to 9 hectares and 80 m high; seen on c2, c3, c4): nothing stands there
    /// in the game, so they are marked on the ground as closed instead of hiding the map as huge boxes.</summary>
    internal static bool Unseen(MapBlock b) => b.Name.StartsWith("Cube", StringComparison.OrdinalIgnoreCase);

    /// <summary>The ground's picture made ready for the light on it: brighter, the closed parts cool and striped.</summary>
    private static GroundSkin SkinOf(Bitmap ground, Area area, IReadOnlyList<MapBlock> closed)
    {
        var pixels = new int[ground.Width * ground.Height];
        var data = ground.LockBits(new Rectangle(0, 0, ground.Width, ground.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        for (int y = 0; y < ground.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * ground.Width, ground.Width);
        ground.UnlockBits(data);
        var mask = new byte[pixels.Length];
        if (closed.Count > 0)
        {
            using var shapes = new Bitmap(ground.Width, ground.Height, PixelFormat.Format32bppRgb);
            using (var on = Graphics.FromImage(shapes))
                foreach (var b in closed)
                    on.FillPolygon(Brushes.White, Enumerable.Range(0, b.Corners).Select(i =>
                        new PointF((float)((b.X(i) - area.X) / area.Width * ground.Width), (float)((b.Y(i) - area.Y) / area.Height * ground.Height))).ToArray());
            var bits = shapes.LockBits(new Rectangle(0, 0, ground.Width, ground.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var row = new int[ground.Width];
            for (int y = 0; y < ground.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(bits.Scan0 + y * bits.Stride, row, 0, row.Length);
                for (int x = 0; x < row.Length; x++)
                    mask[y * ground.Width + x] = (byte)(row[x] & 1);
            }
            shapes.UnlockBits(bits);
        }
        var brighter = new byte[256];
        for (int i = 0; i < 256; i++)
            brighter[i] = (byte)(255 * Math.Pow(i / 255.0, 0.68));
        int width = ground.Width, height = ground.Height;
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int at = y * width + x, p = pixels[at];
                int r = brighter[p >> 16 & 255], g = brighter[p >> 8 & 255] + 8, b = brighter[p & 255];
                if (mask[at] != 0)
                {
                    bool edge = x == 0 || y == 0 || x == width - 1 || y == height - 1 || mask[at - 1] == 0 || mask[at + 1] == 0 || mask[at - width] == 0 || mask[at + width] == 0;
                    (r, g, b) = edge ? (176, 128, 210) : (x + y) % 9 < 2 ? (r / 2 + 52, g / 2 + 34, b / 2 + 76) : (r / 2 + 22, g / 2 + 18, b / 2 + 44);
                }
                pixels[at] = r << 16 | Math.Min(g, 255) << 8 | b;
            }
        });
        return new GroundSkin(pixels, ground.Width, ground.Height, area.X, area.Y, area.Width, area.Height);
    }

    /// <summary>What stands on the map as bodies: from the ground (or under it) to their top; a tree as its trunk and a pointed crown.</summary>
    internal static List<Prism> Bodies(IReadOnlyList<MapBlock> blocks, SlopeMap slopes)
    {
        var made = new List<Prism>();
        foreach (var b in blocks)
        {
            if (b.Corners < 3 || b.Passable && !b.IsTree || Unseen(b))
                continue;
            var (cx, cy) = b.Centre;
            float ground = (float)(SmoothGround(slopes, cx, cy) ?? b.Bottom);
            float bottom = Math.Min(b.Bottom, ground), top = b.Top;
            // Its height not known (or under the ground): low, so that it is seen without hiding anything.
            if (!float.IsFinite(top) || top < ground + 60)
                top = ground + 150;
            top = Math.Min(top, ground + 4000);
            bottom = Math.Max(bottom, ground - 1500);
            if (!b.IsTree)
            {
                made.Add(new Prism(b.Points, bottom, top, KindOf(b) switch
                {
                    Stands.Wall => 0x7C8698, Stands.House => 0xA2684C, Stands.Rock => 0x877E74, _ => 0x756C96,
                }));
                continue;
            }
            float trunk = (float)b.TrunkRadius * 0.6f, tall = top - ground;
            float[] Ring(float r) => [.. Enumerable.Range(0, 7).SelectMany(i => new[] { (float)cx + r * MathF.Cos(i * MathF.Tau / 7), (float)cy + r * MathF.Sin(i * MathF.Tau / 7) })];
            var (x0, y0, x1, y1) = b.Box;
            float crown = (float)Math.Clamp(Math.Min(x1 - x0, y1 - y0) / 2 * 0.8, 80, 450);
            made.Add(new Prism(Ring(trunk), ground - 50, ground + tall * 0.45f, 0x5E4630));
            made.Add(new Prism(Ring(crown), ground + tall * 0.28f, ground + tall * 0.8f, 0x3C7A42, Pointed: true));
            made.Add(new Prism(Ring(crown * 0.7f), ground + tall * 0.55f, top, 0x4A8E4C, Pointed: true));
        }
        return made;
    }

    private void PaintThree(Graphics g, MapScene scene, Bitmap? ground, float u)
    {
        var slopes = _terrainNow!.Slopes!;
        double radius = _whole ? WholeRadius : _radius;
        double scale = Math.Min(1, Math.Sqrt((double)MostPixels / (Width * (double)Height)));
        double middle = SmoothGround(slopes, _cx, _cy) ?? _view.Z;
        // The height looked at follows slowly: small bumps under the character don't shake the picture.
        middle = Math.Round(middle / 50) * 50;
        var view = _view = new View3D(Math.Round(_cx / 5) * 5, Math.Round(_cy / 5) * 5, middle, _yaw, _pitch, Math.Max(600, radius * 100 / View3D.HalfView), (int)(Width * scale), (int)(Height * scale));
        int passable = _terrainNow.Blocks.Count(b => b.Passable);
        bool solids = _profile().MapSolids;
        if (ground != null && _area is { } area && (!ReferenceEquals(_skinOf, ground) || _skinFor != (solids, passable)))
        {
            _skin = SkinOf(ground, area, solids ? [.. _terrainNow.Blocks.Where(b => b.Corners >= 3 && !b.Passable && Unseen(b))] : []);
            (_skinOf, _skinFor) = (ground, (solids, passable));
        }
        if (!ReferenceEquals(_prismsOf, _terrainNow.Blocks) || passable != _prismsPassable || !ReferenceEquals(_prismsOn, slopes))
            (_prismsOf, _prismsPassable, _prismsOn, _prisms) = (_terrainNow.Blocks, passable, slopes, Bodies(_terrainNow.Blocks, slopes));
        var prisms = solids ? _prisms : NoPrisms;
        var relief = _relief ??= new Relief3D();
        if (_threeDrawn != (view, ground, slopes, prisms, _skin) || _threePicture == null)
        {
            relief.Draw(view, (x, y) => SmoothGround(slopes, x, y), ground == null ? null : _skin, prisms);
            if (_threePicture == null || _threePicture.Width != view.Width || _threePicture.Height != view.Height)
            {
                _threePicture?.Dispose();
                _threePicture = new Bitmap(view.Width, view.Height, PixelFormat.Format32bppRgb);
            }
            var data = _threePicture.LockBits(new Rectangle(0, 0, view.Width, view.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            for (int y = 0; y < view.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(relief.Pixels, y * view.Width, data.Scan0 + y * data.Stride, view.Width);
            _threePicture.UnlockBits(data);
            _threeDrawn = (view, ground, slopes, prisms, _skin);
        }
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.DrawImage(_threePicture, new Rectangle(0, 0, Width, Height));
        Standing(g, scene, view, relief, slopes, (float)(Width / (double)view.Width), (float)(Height / (double)view.Height), u);
    }

    /// <summary>Everything moving or marked, on the ground drawn: what a hill or a wall hides is faint.</summary>
    private void Standing(Graphics g, MapScene scene, View3D view, Relief3D relief, SlopeMap slopes, float kx, float ky, float u)
    {
        (PointF P, float Depth, bool Front, bool Seen) Put(double x, double y, double over = 0)
        {
            var (px, py, depth) = view.Project(x, y, (SmoothGround(slopes, x, y) ?? view.Z) + over);
            bool front = depth >= View3D.Near;
            return (front ? new PointF(px * kx, py * ky) : new PointF(-9999, -9999), depth, front, front && relief.Seen(px, py, depth));
        }
        using var label = Sized(0.82f, FontStyle.Bold);
        var labels = new List<Action>();
        void Tag(string text, PointF at, Color color, float below) => labels.Add(() =>
        {
            var sz = TextRenderer.MeasureText(text, label);
            var box = new RectangleF(at.X - sz.Width / 2f - 5 * u, at.Y + below, sz.Width + 10 * u, sz.Height + 2 * u);
            using (var path = Theme.RoundRect(box, box.Height / 2))
            using (var back = new SolidBrush(Color.FromArgb(200, 8, 11, 16)))
                g.FillPath(back, path);
            TextRenderer.DrawText(g, text, label, Rectangle.Round(box), color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        });
        // A line laid over the ground, a piece every few metres; behind a hill thin and faint.
        void Laid(IReadOnlyList<(double X, double Y)> line, Color color, float width)
        {
            double piece = Math.Max(150, view.Distance / 70);
            using var clear = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var faint = new Pen(Color.FromArgb(color.A / 4, color), width * 0.7f);
            for (int i = 1; i < line.Count; i++)
            {
                var (ax, ay) = line[i - 1];
                var (bx, by) = line[i];
                int parts = Math.Clamp((int)Math.Ceiling(Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) / piece), 1, 400);
                var last = Put(ax, ay, 30);
                for (int k = 1; k <= parts; k++)
                {
                    var next = Put(ax + (bx - ax) * k / parts, ay + (by - ay) * k / parts, 30);
                    if (last.Front && next.Front)
                        g.DrawLine(last.Seen && next.Seen ? clear : faint, last.P, next.P);
                    last = next;
                }
            }
        }
        static List<(double X, double Y)> Circle(double x, double y, double r) =>
            [.. Enumerable.Range(0, 73).Select(i => (x + r * Math.Cos(i * Math.PI / 36), y + r * Math.Sin(i * Math.PI / 36)))];
        bool near = view.Distance < 26_000;
        float Size(float depth) => (float)Math.Clamp(view.Distance / depth, 0.55, 1.7) * u;

        foreach (var (x, y, r) in scene.Learned)
            if (view.Distance < 60_000)
                Laid(Circle(x, y, Math.Max(40, r)), Color.FromArgb(170, Theme.Red), 1.4f * u);
        if (scene.Farm is { } farm)
        {
            Laid(Circle(farm.X, farm.Y, farm.Metres * 100), Color.FromArgb(70, Theme.Gold), 6 * u);
            Laid(Circle(farm.X, farm.Y, farm.Metres * 100), Color.FromArgb(235, Theme.Gold), 2 * u);
            if (Put(farm.X, farm.Y - farm.Metres * 100) is { Front: true } edge)
                Tag("Farm alanı", edge.P, Theme.GoldLight, -9 * u);
        }
        if (scene.Map.Length > 0)
            foreach (var route in VisionRoutes.On(scene.Map))
                Laid([.. route.Line.Select(p => (p.X, p.Y))], Color.FromArgb(220, 70, 215, 190), 2.4f * u);
        if (scene.Way is { Count: > 0 } way)
        {
            List<(double, double)> line = [(scene.X, scene.Y), .. way];
            Laid(line, Color.FromArgb(60, Theme.Blue), 8 * u);
            Laid(line, Color.FromArgb(240, 130, 190, 255), 2.6f * u);
            if (Put(way[^1].X, way[^1].Y) is { Front: true } end)
            {
                using var pin = new SolidBrush(Theme.Blue);
                using var dot = new SolidBrush(Color.White);
                float r = 6 * u;
                g.FillEllipse(pin, end.P.X - r, end.P.Y - r, 2 * r, 2 * r);
                g.FillEllipse(dot, end.P.X - r * 0.4f, end.P.Y - r * 0.4f, r * 0.8f, r * 0.8f);
            }
        }

        // The far side first: what is nearer covers it.
        var marks = new List<(float Depth, Action Draw)>();
        void Ball(double x, double y, Color color, float size, bool halo = false, bool target = false, bool stone = false, string name = "")
        {
            var foot = Put(x, y);
            if (!foot.Front || foot.P.X < -60 || foot.P.Y < -60 || foot.P.X > Width + 60 || foot.P.Y > Height + 60)
                return;
            float s = size * Size(foot.Depth), lift = s * 1.7f;
            marks.Add((foot.Depth, () =>
            {
                int alpha = foot.Seen ? 255 : 70;
                var c = new PointF(foot.P.X, foot.P.Y - lift);
                using (var shadow = new SolidBrush(Color.FromArgb(alpha / 3, 0, 0, 0)))
                    g.FillEllipse(shadow, foot.P.X - s, foot.P.Y - s * 0.45f, 2 * s, 0.9f * s);
                if (halo)
                    using (var red = new SolidBrush(Color.FromArgb(alpha / 4, Theme.Red)))
                        g.FillEllipse(red, c.X - 2 * s, c.Y - 2 * s, 4 * s, 4 * s);
                PointF[] shape = [new(c.X, c.Y - 1.5f * s), new(c.X + s, c.Y), new(c.X, c.Y + 1.5f * s), new(c.X - s, c.Y)];
                using (var fill = new SolidBrush(Color.FromArgb(alpha, color)))
                using (var edge = new Pen(Color.FromArgb(alpha * 4 / 5, 10, 12, 18), 1.1f * u))
                {
                    if (stone)
                    {
                        g.FillPolygon(fill, shape);
                        g.DrawPolygon(edge, shape);
                    }
                    else
                    {
                        g.FillEllipse(fill, c.X - s, c.Y - s, 2 * s, 2 * s);
                        g.DrawEllipse(edge, c.X - s, c.Y - s, 2 * s, 2 * s);
                        using var shine = new SolidBrush(Color.FromArgb(alpha / 3, 255, 255, 255));
                        g.FillEllipse(shine, c.X - s * 0.55f, c.Y - s * 0.65f, s * 0.7f, s * 0.6f);
                    }
                }
                if (target)
                    using (var ring = new Pen(Color.White, 1.8f * u))
                        g.DrawEllipse(ring, foot.P.X - 2.1f * s, foot.P.Y - s, 4.2f * s, 2 * s);
            }));
            if (name.Length > 0)
                Tag(name, foot.P, color, 4 * u);
        }
        foreach (var m in scene.Far)
            Ball(m.X, m.Y, m.Metin ? Theme.Violet : Color.FromArgb(206, 146, 58), m.Metin ? 6 : 2.6f, stone: m.Metin, name: m.Metin ? m.Name.Length > 0 ? m.Name : "Metin" : "");
        foreach (var d in scene.Drops)
            Ball(d.X, d.Y, Theme.GoldLight, 3, stone: true);
        foreach (var m in scene.Mobs)
            Ball(m.X, m.Y, m.Hits ? Theme.Red : m.Metin ? Theme.Violet : Theme.Yellow, m.Metin ? 6 : 4.6f, m.Hits, m.Target, m.Metin);
        foreach (var pl in scene.Players)
            Ball(pl.X, pl.Y, pl.Gm ? Theme.Violet : pl.Enemy ? Theme.Red : Theme.Blue, 5.4f, name: near ? pl.Gm ? "GM " + pl.Name : pl.Name : "");
        foreach (var shop in scene.Map.Length > 0 ? NpcBook.Shared.On(scene.Map) : [])
            if (NpcBook.IsShop(shop.Vnum))
                Ball(shop.X, shop.Y, Theme.Green, 5.4f, name: near ? NpcBook.Shops.GetValueOrDefault(shop.Vnum, "Satıcı") : "");
        foreach (var (_, draw) in marks.OrderByDescending(m => m.Depth))
            draw();

        // The character: an arrow lying on the ground the way the camera looks, always seen.
        var mine = Put(scene.X, scene.Y, 40);
        if (mine.Front)
        {
            double yaw = (scene.Yaw ?? -90) * Math.PI / 180, s = Math.Max(110, mine.Depth * 0.022);
            PointF Turn(double fx, double fy) => Put(scene.X + s * (fx * Math.Cos(yaw) - fy * Math.Sin(yaw)), scene.Y + s * (fx * Math.Sin(yaw) + fy * Math.Cos(yaw)), 40).P;
            float glow = 13 * u;
            using (var back = new SolidBrush(Color.FromArgb(80, Theme.Blue)))
                g.FillEllipse(back, mine.P.X - glow * 1.3f, mine.P.Y - glow * 0.8f, 2.6f * glow, 1.6f * glow);
            PointF[] arrow = [Turn(1.3, 0), Turn(-0.9, 0.85), Turn(-0.4, 0), Turn(-0.9, -0.85)];
            if (arrow.All(p => p.X > -9000))
            {
                using var white = new SolidBrush(Color.White);
                using var edge = new Pen(Color.FromArgb(30, 60, 110), 1.6f * u) { LineJoin = LineJoin.Round };
                g.FillPolygon(white, arrow);
                g.DrawPolygon(edge, arrow);
            }
        }
        DrawEvents(g, scene, (x, y) => Put(x, y).P, Height / 2.0 / (view.Distance * View3D.HalfView), u);
        foreach (var draw in labels)
            draw();
    }
}
