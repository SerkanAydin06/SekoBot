namespace SekoBot.UI;

/// <summary>
/// Where the three-dimensional map is looked at from: a point on the ground, turned around it (<paramref name="Yaw"/>,
/// degrees; 0: north up) and tilted (<paramref name="Pitch"/>; 90: straight down), this far from it. World units, heights up.
/// </summary>
internal readonly record struct View3D(double X, double Y, double Z, double Yaw, double Pitch, double Distance, int Width, int Height)
{
    /// <summary>Half the picture's height at a distance of 1.</summary>
    internal const double HalfView = 0.42;
    internal const double Near = 40;

    private double Focus => Height / 2.0 / HalfView;
    private (double Sy, double Cy, double Sp, double Cp) Turns
    {
        get
        {
            double y = Yaw * Math.PI / 180, p = Pitch * Math.PI / 180;
            return (Math.Sin(y), Math.Cos(y), Math.Sin(p), Math.Cos(p));
        }
    }

    /// <summary>Where a point is seen (picture pixels) and how far in front (not in front: a depth under <see cref="Near"/>).</summary>
    public (float X, float Y, float Depth) Project(double x, double y, double z)
    {
        var (sy, cy, sp, cp) = Turns;
        double dx = x - X, dy = y - Y, dz = z - Z;
        double right = dx * cy + dy * sy, ahead = dx * sy - dy * cy;
        double depth = Distance + ahead * cp - dz * sp, up = ahead * sp + dz * cp;
        if (depth < Near)
            return (0, 0, (float)Math.Min(depth, Near - 1));
        double k = Focus / depth;
        return ((float)(Width / 2.0 + right * k), (float)(Height / 2.0 - up * k), (float)depth);
    }

    /// <summary>World movement for a drag of (dx, dy) pixels: the ground follows the mouse.</summary>
    public (double X, double Y) Dragged(double dx, double dy)
    {
        var (sy, cy, sp, _) = Turns;
        double unit = Distance / Focus, right = dx * unit, ahead = -dy * unit / Math.Max(0.35, sp);
        return (right * cy + ahead * sy, right * sy - ahead * cy);
    }
}

/// <summary>Something standing on the ground: an outline (world units) from one height to another; pointed: a tree's crown.</summary>
internal sealed record Prism(float[] Points, float Bottom, float Top, int Colour, bool Pointed = false);

/// <summary>The ground's picture from above (ARGB, rows along Y) and the world rectangle it covers.</summary>
internal sealed record GroundSkin(int[] Pixels, int Width, int Height, double X, double Y, double WorldWidth, double WorldHeight);

/// <summary>
/// Draws the ground with its real heights, lit by a low sun, and what stands on it into a picture; computed by the
/// processor alone (no graphics card needed: PARDUS runs in virtual machines too), rows in parallel.
/// </summary>
internal sealed class Relief3D
{
    /// <summary>Cells along each side of the two nets of ground: a fine one around the middle, a coarse one to the horizon.</summary>
    internal const int Cells = 190;
    private const int Bands = 24;

    private struct Corner { public float X, Y, Inv, U, V, Light, Fog; public bool Seen; }
    private struct Triangle { public Corner A, B, C; public int Colour; public float Top, Bottom; }

    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>The picture drawn last (ARGB).</summary>
    public int[] Pixels { get; private set; } = [];
    private float[] _inv = [];
    private readonly List<Triangle> _triangles = [];

    private const float SunX = -0.52f, SunY = -0.42f, SunZ = 0.74f;
    private static readonly (float R, float G, float B) Haze = (34, 44, 62);

    /// <summary>A point this far in front at the pixel isn't hidden behind the ground or a building.</summary>
    public bool Seen(float x, float y, float depth, float allow = 120)
    {
        int px = (int)x, py = (int)y;
        if (depth < View3D.Near || px < 0 || py < 0 || px >= Width || py >= Height)
            return false;
        float inv = _inv[py * Width + px];
        return inv <= 0 || depth <= 1 / inv * 1.01f + allow;
    }

    public void Draw(View3D view, Func<double, double, double?> height, GroundSkin? skin, IReadOnlyList<Prism> prisms)
    {
        (Width, Height) = (view.Width, view.Height);
        if (Pixels.Length != Width * Height)
        {
            Pixels = new int[Width * Height];
            _inv = new float[Width * Height];
        }
        _triangles.Clear();
        double far = view.Distance * 3.2;
        // Seen from above only what is near the middle counts; flat over the ground the far side too.
        double lean = Math.Cos(view.Pitch * Math.PI / 180) * view.Distance;
        double yaw = view.Yaw * Math.PI / 180, mx = view.X + Math.Sin(yaw) * lean * 0.9, my = view.Y - Math.Cos(yaw) * lean * 0.9;
        double wide = view.Distance * 1.9, fine = view.Distance * 0.62;
        Net(view, height, skin, mx, my, wide, far, (view.X, view.Y, fine));
        Net(view, height, skin, view.X, view.Y, fine, far, null);
        foreach (var prism in prisms)
            Stand(view, prism, far);

        int rows = (Height + Bands - 1) / Bands;
        Parallel.For(0, Bands, band =>
        {
            int from = band * rows, to = Math.Min(Height, from + rows);
            for (int y = from; y < to; y++)
            {
                float t = (float)y / Height;
                int sky = Pack(10 + 24 * t, 14 + 30 * t, 24 + 38 * t);
                Array.Fill(Pixels, sky, y * Width, Width);
                Array.Clear(_inv, y * Width, Width);
            }
            foreach (ref readonly var t in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_triangles))
                if (t.Bottom >= from && t.Top < to)
                    Fill(in t, skin, from, to);
        });
    }

    private static int Pack(float r, float g, float b) =>
        unchecked((int)0xFF000000) | (int)Math.Clamp(r, 0, 255) << 16 | (int)Math.Clamp(g, 0, 255) << 8 | (int)Math.Clamp(b, 0, 255);

    private static float Fog(float depth, double far) => Math.Clamp((float)((depth - far * 0.42) / (far * 0.6)), 0, 0.92f);

    /// <summary>A square net over the ground around (<paramref name="mx"/>, <paramref name="my"/>), without the part a finer one covers.</summary>
    private void Net(View3D view, Func<double, double, double?> height, GroundSkin? skin, double mx, double my, double half, double far, (double X, double Y, double Half)? without)
    {
        const int n = Cells + 1;
        double step = 2 * half / Cells;
        // On whole steps: following the character, the ground doesn't shimmer.
        mx = Math.Round(mx / step) * step;
        my = Math.Round(my / step) * step;
        double X(int c) => mx - half + c * step;
        double Y(int r) => my - half + r * step;
        var heights = new float[(n + 2) * (n + 2)];
        Parallel.For(0, n + 2, r =>
        {
            for (int c = 0; c < n + 2; c++)
                heights[r * (n + 2) + c] = height(X(c - 1), Y(r - 1)) is { } z ? (float)z : float.NaN;
        });
        var corners = new Corner[n * n];
        Parallel.For(0, n, r =>
        {
            for (int c = 0; c < n; c++)
            {
                int at = (r + 1) * (n + 2) + c + 1;
                float z = heights[at];
                if (float.IsNaN(z))
                    continue;
                var (x, y, depth) = view.Project(X(c), Y(r), z);
                if (depth < View3D.Near)
                    continue;
                float Side(float v) => float.IsNaN(v) ? z : v;
                float gx = (Side(heights[at - 1]) - Side(heights[at + 1])) / (float)(2 * step), gy = (Side(heights[at - n - 2]) - Side(heights[at + n + 2])) / (float)(2 * step);
                float length = MathF.Sqrt(gx * gx + gy * gy + 1);
                float sun = Math.Max(0, (gx * SunX + gy * SunY + SunZ) / length);
                corners[r * n + c] = new Corner
                {
                    X = x, Y = y, Inv = 1 / depth, Light = 0.42f + 0.84f * sun, Fog = Fog(depth, far), Seen = true,
                    U = skin == null ? 0 : (float)((X(c) - skin.X) / skin.WorldWidth * skin.Width), V = skin == null ? 0 : (float)((Y(r) - skin.Y) / skin.WorldHeight * skin.Height),
                };
            }
        });
        for (int r = 0; r < Cells; r++)
            for (int c = 0; c < Cells; c++)
            {
                if (without is { } w && Math.Abs(X(c) + step / 2 - w.X) < w.Half - step * 1.5 && Math.Abs(Y(r) + step / 2 - w.Y) < w.Half - step * 1.5)
                    continue;
                ref var a = ref corners[r * n + c];
                ref var b = ref corners[r * n + c + 1];
                ref var d = ref corners[(r + 1) * n + c];
                ref var e = ref corners[(r + 1) * n + c + 1];
                Add(in a, in b, in d, 0);
                Add(in b, in e, in d, 0);
            }
    }

    private void Add(in Corner a, in Corner b, in Corner c, int colour)
    {
        if (!a.Seen || !b.Seen || !c.Seen)
            return;
        float top = Math.Min(a.Y, Math.Min(b.Y, c.Y)), bottom = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        if (bottom < 0 || top >= Height || Math.Max(a.X, Math.Max(b.X, c.X)) < 0 || Math.Min(a.X, Math.Min(b.X, c.X)) >= Width)
            return;
        _triangles.Add(new Triangle { A = a, B = b, C = c, Colour = colour, Top = top, Bottom = bottom });
    }

    private void Stand(View3D view, Prism p, double far)
    {
        int n = p.Points.Length / 2;
        if (n < 3)
            return;
        float mx = 0, my = 0;
        for (int i = 0; i < n; i++)
        {
            mx += p.Points[2 * i] / n;
            my += p.Points[2 * i + 1] / n;
        }
        Corner At(float x, float y, float z, float light)
        {
            var (sx, sy, depth) = view.Project(x, y, z);
            return depth < View3D.Near ? default : new Corner { X = sx, Y = sy, Inv = 1 / depth, Light = light, Fog = Fog(depth, far), Seen = true };
        }
        var middle = At(mx, my, p.Top, p.Pointed ? 1.3f : 1.35f);
        // Far away or off the picture: nothing worth its triangles.
        if (middle.Seen && (1 / middle.Inv > far || middle.X < -Width || middle.X > 2 * Width || middle.Y < -Height || middle.Y > 2 * Height))
            return;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float ax = p.Points[2 * j], ay = p.Points[2 * j + 1], bx = p.Points[2 * i], by = p.Points[2 * i + 1];
            // The side's outward direction (away from the middle), lit by the sun.
            float nx = by - ay, ny = ax - bx, length = MathF.Sqrt(nx * nx + ny * ny);
            if (length < 0.01f)
                continue;
            if (nx * ((ax + bx) / 2 - mx) + ny * ((ay + by) / 2 - my) < 0)
                (nx, ny) = (-nx, -ny);
            float light = 0.72f + 0.75f * Math.Max(0, (nx * SunX + ny * SunY) / length + (p.Pointed ? 0.35f : 0));
            var a = At(ax, ay, p.Bottom, light * 0.8f);
            var b = At(bx, by, p.Bottom, light * 0.8f);
            if (p.Pointed)
            {
                Add(in a, in b, in middle, p.Colour);
                continue;
            }
            var ta = At(ax, ay, p.Top, light);
            var tb = At(bx, by, p.Top, light);
            Add(in a, in b, in ta, p.Colour);
            Add(in b, in tb, in ta, p.Colour);
            var ra = ta with { Light = 1.35f };
            var rb = tb with { Light = 1.35f };
            Add(in ra, in rb, in middle, p.Colour);
        }
    }

    private void Fill(in Triangle t, GroundSkin? skin, int from, int to)
    {
        ref readonly var a = ref t.A;
        ref readonly var b = ref t.B;
        ref readonly var c = ref t.C;
        float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
        if (Math.Abs(area) < 1e-4f)
            return;
        int y0 = Math.Max(from, (int)MathF.Ceiling(t.Top - 0.5f)), y1 = Math.Min(to - 1, (int)MathF.Floor(t.Bottom - 0.5f));
        int x0 = Math.Max(0, (int)MathF.Ceiling(Math.Min(a.X, Math.Min(b.X, c.X)) - 0.5f)), x1 = Math.Min(Width - 1, (int)MathF.Floor(Math.Max(a.X, Math.Max(b.X, c.X)) - 0.5f));
        float over = 1 / area, stepB = (c.Y - a.Y) * over, stepC = -(b.Y - a.Y) * over;
        for (int y = y0; y <= y1; y++)
        {
            float px = x0 + 0.5f - a.X, py = y + 0.5f - a.Y;
            float wb = (px * (c.Y - a.Y) - (c.X - a.X) * py) * over, wc = ((b.X - a.X) * py - px * (b.Y - a.Y)) * over;
            int at = y * Width + x0;
            for (int x = x0; x <= x1; x++, at++, wb += stepB, wc += stepC)
            {
                float wa = 1 - wb - wc;
                if (wa < -1e-4f || wb < -1e-4f || wc < -1e-4f)
                    continue;
                float inv = wa * a.Inv + wb * b.Inv + wc * c.Inv;
                if (inv <= _inv[at])
                    continue;
                _inv[at] = inv;
                float light = wa * a.Light + wb * b.Light + wc * c.Light, fog = wa * a.Fog + wb * b.Fog + wc * c.Fog;
                float red, green, blue;
                if (t.Colour != 0 || skin == null)
                {
                    int colour = t.Colour != 0 ? t.Colour : 0x3A4A3C;
                    (red, green, blue) = (colour >> 16 & 255, colour >> 8 & 255, colour & 255);
                }
                else
                    (red, green, blue) = Skin(skin, (wa * a.U * a.Inv + wb * b.U * b.Inv + wc * c.U * c.Inv) / inv, (wa * a.V * a.Inv + wb * b.V * b.Inv + wc * c.V * c.Inv) / inv);
                float clear = light * (1 - fog);
                Pixels[at] = Pack(red * clear + Haze.R * fog, green * clear + Haze.G * fog, blue * clear + Haze.B * fog);
            }
        }
    }

    /// <summary>The ground picture's colour between its pixels.</summary>
    private static (float R, float G, float B) Skin(GroundSkin skin, float u, float v)
    {
        u = Math.Clamp(u - 0.5f, 0, skin.Width - 1.001f);
        v = Math.Clamp(v - 0.5f, 0, skin.Height - 1.001f);
        int x = (int)u, y = (int)v, at = y * skin.Width + x;
        int right = x + 1 < skin.Width ? 1 : 0, down = y + 1 < skin.Height ? skin.Width : 0;
        float fx = u - x, fy = v - y;
        int p = skin.Pixels[at], q = skin.Pixels[at + right], r = skin.Pixels[at + down], s = skin.Pixels[at + down + right];
        float Mix(int shift) => ((p >> shift & 255) * (1 - fx) + (q >> shift & 255) * fx) * (1 - fy) + ((r >> shift & 255) * (1 - fx) + (s >> shift & 255) * fx) * fy;
        return (Mix(16), Mix(8), Mix(0));
    }
}
