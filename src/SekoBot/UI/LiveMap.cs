using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>
/// The map as the bot knows it, live: the roads, the mountains it never walks into, the water and fields of the game's
/// own M map, and on it the character (which way the camera looks), the mobs, the items on the ground, the other
/// players (another kingdom in red), the saved farm area and the way the bot is walking. BELLEK: everything from the
/// game's memory; GÖRÜNTÜ: from the screen alone (<see cref="BotEngine.VisionScene"/>). Light to draw (a few times a
/// second).
/// </summary>
internal sealed partial class LiveMap : Drawn
{
    /// <summary>The scene now, or why there is none (the text shown).</summary>
    private readonly Func<(MapScene? Scene, string Empty)> _scene;
    private readonly Func<string, RoadMap?> _roadsOf;
    private readonly Func<BotProfile> _profile;
    private Bitmap? _ground;
    private RoadMap? _roads;

    /// <summary>The ground picture's pixels per road cell (sharp at every zoom, the roads soft-edged).</summary>
    private const int Detail = 3;

    /// <summary>Metres from the middle to the nearest edge (the mouse wheel and the +/− buttons change it).</summary>
    private double _radius = 70;
    /// <summary>The whole map in view, not the character's surroundings.</summary>
    private bool _whole;
    /// <summary>Dragged away from the character (world units); null: following the character.</summary>
    private (double X, double Y)? _pan;
    private Point? _dragFrom;
    private (double X, double Y) _dragCentre;
    private double _scale, _cx, _cy;

    /// <summary>
    /// Obstacles edited with the mouse (GÖRÜNTÜ): a click on the ground puts one there, a click on one takes it away (the
    /// user: "ben harita üzerinden düzenleme yapabileyim buralar engel diye").
    /// </summary>
    public bool EditObstacles
    {
        get => _editObstacles;
        set
        {
            bool was = _editObstacles;
            _editObstacles = value;
            if (value)
            {
                _routes = false;
                _drawing.Clear();
            }
            Cursor = value ? Cursors.Cross : Cursors.Default;
            Invalidate();
            if (was != value)
                EditingChanged?.Invoke();
        }
    }

    private bool _editObstacles;
    /// <summary>The map an obstacle is put on (the GÖRÜNTÜ scene's, "" when not known).</summary>
    private string _editMap = "";
    /// <summary>The map routes are drawn on (both modes; obstacles only in GÖRÜNTÜ).</summary>
    private string _routeMap = "";

    /// <summary>Editing the obstacles began or ended (the bot paused meanwhile).</summary>
    public event Action? EditingChanged;

    /// <summary>An obstacle put (true) or taken away (false) by a click.</summary>
    public event Action<bool>? ObstacleEdited;

    /// <summary>What is on the map now, in words (for the window's bar).</summary>
    public string Counts { get; private set; } = "";

    /// <param name="screen">GÖRÜNTÜ mode now: the scene from the screen alone, the memory never read.</param>
    public LiveMap(Func<BotEngine?> engine, Func<BotProfile> profile, Func<bool> screen)
        : this(() => SceneNow(engine(), profile(), screen()), map => engine()?.RoadsOf(map) ?? SavedRoads(map), profile)
    {
        _saved = () => screen() && engine() is not { BotRunning: true } ? SavedScene(profile()) : null;
        _engine = engine;
        TerrainOf = map => engine()?.TerrainOf(map);
        BuildAside = true;
    }

    /// <summary>
    /// GÖRÜNTÜ while the bot doesn't play (the user: "bot çalışmıyorken de yan paneldeki haritadan haritayı seçsek, üzerine
    /// engel ekleme yapılsa"): a saved map, picked on the map, with its obstacles and the farm area.
    /// </summary>
    private readonly Func<MapScene?>? _saved;

    /// <summary>The saved map picked (its code, "c2"); empty: the farm area's map, else the first one saved.</summary>
    private string _picked = "";

    /// <summary>The maps whose roads are kept (read off the game's M map): their codes.</summary>
    internal static IReadOnlyList<string> SavedMaps()
    {
        try
        {
            return [.. Directory.GetFiles(MapTerrain.Folder, "*.yollar.json")
                .Select(f => Path.GetFileName(f)[..^".yollar.json".Length])
                .Where(m => m.Length > 0 && !BotEngine.IsLoginScreen(m))
                .OrderBy(m => MapNames.Full(m), StringComparer.CurrentCulture)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static readonly Dictionary<string, (DateTime At, RoadMap? Roads)> SavedRoadsRead = [];

    /// <summary>A map's roads from disk (no game open); read again after a minute.</summary>
    private static RoadMap? SavedRoads(string map)
    {
        if (SavedRoadsRead.TryGetValue(map, out var read) && DateTime.Now - read.At < TimeSpan.FromMinutes(1))
            return read.Roads;
        RoadMap? roads;
        try { roads = RoadMap.Load(MapTerrain.Folder, map); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { roads = null; }
        SavedRoadsRead[map] = (DateTime.Now, roads);
        return roads;
    }

    /// <summary>The saved map picked (or the farm area's) with its obstacles; null: no map saved.</summary>
    private MapScene? SavedScene(BotProfile profile)
    {
        var maps = SavedMaps();
        if (maps.Count == 0)
            return null;
        var farm = BotEngine.SavedFarmPlace();
        string map = maps.Contains(_picked) ? _picked : farm != null && maps.Contains(farm.Map) ? farm.Map : maps[0];
        var roads = _roadsOf(map);
        (double X, double Y) middle = farm != null && farm.Map == map ? (farm.X, farm.Y)
            : roads != null ? (roads.StartX + roads.Columns * RoadMap.Cell / 2, roads.StartY + roads.Rows * RoadMap.Cell / 2) : (0, 0);
        (double X, double Y, double Metres)? area = farm != null && farm.Map == map && profile.LeashMeters > 0 ? (farm.X, farm.Y, profile.LeashMeters) : null;
        var caught = VisionObstacles.On(map).Where(s => s.Sure).Select(s => (s.X, s.Y, s.Size / 100)).ToList();
        return new MapScene(map, MapNames.Full(map) + "  ·  kayıtlı harita", "Bot çalışmıyor: engelleri buradan düzenleyebilirsin",
            middle.X, middle.Y, null, [], [], [], null, area, caught, caught.Count > 0 ? $"{caught.Count} engel" : "engel yok", Screen: true, Saved: true)
        {
            Shapes = VisionObstacles.On(map).Where(s => s.Sure).ToList(),
            Planned = _engine?.Invoke()?.PlannedWay() is { } plan && plan.Map == map ? (plan.From, plan.Corners, plan.Source) : null,
        };
    }

    /// <summary>Another saved map picked (from the button on the map).</summary>
    private void Pick(string map)
    {
        if (map == _picked)
            return;
        _picked = map;
        _pan = null;
        _whole = false;
        Invalidate();
    }

    private RectangleF _pickButton;

    internal LiveMap(Func<(MapScene? Scene, string Empty)> scene, Func<string, RoadMap?> roadsOf, Func<BotProfile> profile)
    {
        _scene = scene;
        _roadsOf = roadsOf;
        _profile = profile;
        BackColor = Theme.Inset;
        Cursor = Cursors.Default; // no "move" cursor (the user: "taşıma simgesi çıkmasın")
    }

    private static (MapScene? Scene, string Empty) SceneNow(BotEngine? engine, BotProfile profile, bool screen)
    {
        if (engine == null)
            return (null, "Oyun bağlı değil");
        if (screen)
            return engine.VisionScene() is { } seen ? (seen, "") : (null, engine.BotRunning ? "Küçük harita okunuyor…" : "Bot başlayınca harita görünür");
        var world = engine.World;
        if (world == null || world.MapName.Length == 0)
            return (null, "Harita okunuyor…");
        if (BotEngine.IsLoginScreen(world.MapName))
            return (null, "Oyun giriş ekranında");
        return (WithMap(FromWorld(world, engine.WayNow, profile), world,
            profile.MapFarMobs ? engine.FarMobs(world) : [], profile.MapLearned ? engine.LearnedObstacles(world.MapName) : []), "");
    }

    /// <summary>BELLEK: the scene from the game's memory.</summary>
    internal static MapScene FromWorld(WorldSnapshot world, IReadOnlyList<Vec3>? way, BotProfile p)
    {
        var me = world.Player;
        var target = world.Target;
        var mobs = world.Mobs.Where(m => m.Hp > 0)
            .Select(m => new MapScene.Mob(m.Position.X, m.Position.Y, m.AttacksMe, m.IsMetin, target != null && target.Id == m.Id)).ToList();
        int own = p.Empire;
        var players = (world.Players ?? []).Select(pl =>
        {
            string why = pl.TargetsMe ? "seni hedef aldı" : pl.PvpMode != 0 ? "saldırı modunda" : own > 0 && pl.Empire > 0 && pl.Empire != own ? "başka ırk" : "";
            return new MapScene.Player(pl.Position.X, pl.Position.Y, pl.Name, why.Length > 0, pl.IsGm, pl.Level, pl.Class, pl.Guild, pl.Empire, why);
        }).ToList();
        var drops = (world.Drops ?? []).Select(d => (d.Position.X, d.Position.Y)).ToList();
        (double, double, double)? farm = (p.MySpot ?? p.FarmSpot) is { } spot && spot.MapName == world.MapName && p.UseFarmSpot
            ? (spot.X, spot.Y, Math.Max(p.LeashMeters, 5)) : null;
        int hitting = mobs.Count(m => m.Hits);
        return new MapScene(world.MapName,
            MapNames.Full(world.MapName) + (world.Channel > 0 ? $"  ·  Kanal {world.Channel}" : "") + (world.Server.Length > 0 ? $"  ·  {world.Server}" : ""),
            $"X {me.X / 100:0}   Y {me.Y / 100:0}", me.X, me.Y, world.Camera?.Yaw ?? -90, mobs, drops, players,
            way?.Select(v => (v.X, v.Y)).ToList(), farm, [],
            $"{mobs.Count} mob" + (hitting > 0 ? $" ({hitting} saldırıyor)" : "") + $"  ·  {players.Count} oyuncu  ·  {drops.Count} eşya yerde");
    }

    // ── Moving about: wheel / buttons zoom, dragging moves the view, double click: the whole map ──

    public void ZoomBy(double k)
    {
        _whole = false;
        _radius = Math.Clamp(_radius * k, 12, 450);
        Invalidate();
    }

    /// <summary>The saved maps to pick from (a menu under the button); the one shown ticked.</summary>
    private void ShowMapMenu()
    {
        var menu = new ContextMenuStrip { Font = Font };
        DarkMenu.Use(menu);
        string shown = _saved?.Invoke()?.Map ?? "";
        foreach (var map in SavedMaps())
        {
            int count = VisionObstacles.On(map).Count(o => o.Sure);
            var item = new ToolStripMenuItem((map == shown ? "✓  " : "     ") + MapNames.Full(map) + (count > 0 ? $"   ·   {count} engel" : ""));
            string code = map;
            item.Click += (_, _) => Pick(code);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(new ToolStripMenuItem("Kayıtlı harita yok (bot M haritasına bakınca kaydedilir)") { Enabled = false });
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(this, Point.Round(new PointF(_pickButton.Left, _pickButton.Bottom + 2)));
    }

    public void CenterOnMe()
    {
        _pan = null;
        _whole = false;
        Invalidate();
    }

    public void ToggleWhole() { _whole = !_whole; _pan = null; Invalidate(); }
    public bool Whole => _whole;
    public bool Following => _pan == null && !_whole;

    /// <summary>An "Ortala" button on the map itself while not following (the small mode has no tool row).</summary>
    public bool ShowCenterButton { get; init; }
    private RectangleF _centerButton;
    /// <summary>"Engel koy" on the map itself (the small mode has no tool row; the user: "bot çalışırken ben nasıl engel
    /// koyucam burda?").</summary>
    private RectangleF _obstacleButton;
    /// <summary>The heat map shown over the map (where the bot was, how long; the user 2026-12-13).</summary>
    private bool _heat;
    private RectangleF _heatButton;
    /// <summary>
    /// The routes edited on the map (the user, 2026-12-14: "hem oyuncu kendi yürüyerek öğretebilsin hem haritadan
    /// çizebilsin"): drawn a click a corner, walked by hand (the bot stopped), taken away with a click on one.
    /// </summary>
    private bool _routes;
    private RectangleF _routesButton, _heatClearButton;
    /// <summary>The route tool: 0 draw (a click a corner), 1 take away (a click on a route).</summary>
    private int _routeTool;
    private readonly List<(double X, double Y)> _drawing = [];
    /// <summary>The route row's buttons: draw, walk, take away, keep the drawn one, drop it.</summary>
    private readonly RectangleF[] _routeButtons = new RectangleF[5];
    private readonly Func<BotEngine?>? _engine;
    /// <summary>A route kept or taken away, the heat map cleared: the words for the log.</summary>
    public event Action<string>? RouteNote;
    private bool OnButton(Point p) => !_threeButton.IsEmpty && _threeButton.Contains(p) || !_layersButton.IsEmpty && _layersButton.Contains(p) || !_eventsButton.IsEmpty && _eventsButton.Contains(p) || !_centerButton.IsEmpty && _centerButton.Contains(p) || !_obstacleButton.IsEmpty && _obstacleButton.Contains(p)
                                      || !_heatButton.IsEmpty && _heatButton.Contains(p)
                                      || !_routesButton.IsEmpty && _routesButton.Contains(p) || !_heatClearButton.IsEmpty && _heatClearButton.Contains(p)
                                      || _routeButtons.Any(b => !b.IsEmpty && b.Contains(p))
                                      || !_pickButton.IsEmpty && _pickButton.Contains(p) || _toolButtons.Any(b => !b.IsEmpty && b.Contains(p));

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        // Editing, on an obstacle: it grows or shrinks (the user: "boyutları değiştirilebilse"); elsewhere the map zooms.
        if (_editObstacles && _editMap.Length > 0 && _scale > 0)
        {
            var (x, y) = World(e.Location);
            if (VisionObstacles.Grow(_editMap, x, y, e.Delta > 0 ? 1.15 : 1 / 1.15))
            {
                Invalidate();
                return;
            }
        }
        ZoomBy(e.Delta > 0 ? 0.8 : 1.25);
    }

    /// <summary>The shape a drag draws while editing the obstacles.</summary>
    public ObstacleShape Tool { get => _tool; set { _tool = value; Invalidate(); } }
    private ObstacleShape _tool = ObstacleShape.Circle;
    /// <summary>The tool buttons (circle, line, box) while editing.</summary>
    private readonly RectangleF[] _toolButtons = new RectangleF[3];
    /// <summary>A shape being drawn (world units): where the drag began, where the mouse is.</summary>
    private (double X, double Y)? _drawFrom;
    private (double X, double Y) _drawTo;
    /// <summary>Where the mouse is on the map (world units): the obstacle under it is lit.</summary>
    private (double X, double Y)? _mouseWorld;

    /// <summary>A screen point on the map (world units; as At() puts the map on the screen).</summary>
    private (double X, double Y) World(Point p) => (_cx + (p.X - Width / 2.0) / _scale, _cy + (p.Y - Height / 2.0) / _scale);

    /// <summary>The shape a drag from <paramref name="from"/> to <paramref name="to"/> draws with the tool (world units).</summary>
    internal static VisionObstacles.Spot ShapeOf(ObstacleShape tool, (double X, double Y) from, (double X, double Y) to) => tool switch
    {
        ObstacleShape.Line => new() { Shape = ObstacleShape.Line, X = from.X, Y = from.Y, X2 = to.X, Y2 = to.Y },
        ObstacleShape.Box => new() { Shape = ObstacleShape.Box, X = from.X, Y = from.Y, X2 = to.X, Y2 = to.Y },
        _ => new()
        {
            X = from.X, Y = from.Y,
            R = Math.Clamp(Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2)), VisionObstacles.MinSize, VisionObstacles.MaxSize),
        },
    };

    /// <summary>The map hidden (its window closed, another page shown): the editing ends, the bot goes on.</summary>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible && _editObstacles)
            EditObstacles = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        // Not while editing (two quick clicks put and take away obstacles there).
        if (!_editObstacles && !_routes)
            ToggleWhole();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_scale <= 0)
            return;
        // Editing: the left button draws a shape, the right one moves the map; else the left one moves it.
        if (ThreeDown(e))
            return;
        bool draw = _editObstacles && e.Button == MouseButtons.Left && _editMap.Length > 0 && !OnButton(e.Location);
        if (draw)
        {
            _drawFrom = _drawTo = World(e.Location);
            _dragFrom = e.Location;
            return;
        }
        if (e.Button != (_editObstacles ? MouseButtons.Right : MouseButtons.Left))
            return;
        _dragFrom = e.Location;
        _dragCentre = (_cx, _cy);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var cursor = OnButton(e.Location) ? Cursors.Hand : _editObstacles || _routes ? Cursors.Cross : Cursors.Default;
        if (Cursor != cursor)
            Cursor = cursor;
        if (EventsHover(e.Location))
            Invalidate();
        if ((_editObstacles || _routes) && _scale > 0)
        {
            _mouseWorld = World(e.Location);
            Invalidate();
        }
        if (_dragFrom is not { } from || _scale <= 0)
            return;
        if (ThreeDrag(e, from))
            return;
        if (_drawFrom != null)
        {
            _drawTo = World(e.Location);
            Invalidate();
            return;
        }
        if (Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) < 3 && _pan == null)
            return;
        _whole = false;
        _pan = (_dragCentre.X - (e.X - from.X) / _scale, _dragCentre.Y - (e.Y - from.Y) / _scale);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        bool click = _dragFrom is { } from && Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) < 3;
        _dragFrom = null;
        _turning = false;
        var drawn = _drawFrom;
        _drawFrom = null;
        int tool = Array.FindIndex(_toolButtons, b => !b.IsEmpty && b.Contains(e.Location));
        if (drawn is { } start && !click && _editMap.Length > 0)
        {
            // A shape drawn by dragging: kept (a line or a box a metre at least).
            var spot = ShapeOf(_tool, start, World(e.Location));
            if (spot.Shape == ObstacleShape.Circle || Math.Max(Math.Abs(spot.X2 - spot.X), Math.Abs(spot.Y2 - spot.Y)) >= VisionObstacles.MinSize)
            {
                VisionObstacles.Add(_editMap, spot);
                ObstacleEdited?.Invoke(true);
            }
            Invalidate();
        }
        else if (click && tool >= 0)
            Tool = (ObstacleShape)tool;
        else if (click && !_pickButton.IsEmpty && _pickButton.Contains(e.Location))
            ShowMapMenu();
        else if (click && !_centerButton.IsEmpty && _centerButton.Contains(e.Location))
            CenterOnMe();
        else if (click && !_obstacleButton.IsEmpty && _obstacleButton.Contains(e.Location))
            EditObstacles = !EditObstacles;
        else if (click && Array.FindIndex(_routeButtons, b => !b.IsEmpty && b.Contains(e.Location)) is int routeButton && routeButton >= 0)
            RouteButton(routeButton);
        else if (click && !_routesButton.IsEmpty && _routesButton.Contains(e.Location))
        {
            _routes = !_routes;
            _drawing.Clear();
            _routeTool = 0;
            if (_routes && _editObstacles)
                EditObstacles = false;
            Invalidate();
        }
        else if (click && (EventsClick(e.Location) || LayersClick(e.Location) || ThreeClick(e.Location))) { }
        else if (click && !_heatClearButton.IsEmpty && _heatClearButton.Contains(e.Location))
            ClearHeat();
        else if (click && _routes && e.Button == MouseButtons.Left && _routeMap.Length > 0 && _scale > 0)
        {
            // Drawing: a corner put; taking away: the route under the click (14 px) taken away.
            var (x, y) = World(e.Location);
            if (_routeTool == 0)
                _drawing.Add((x, y));
            else if (VisionRoutes.RemoveNear(_routeMap, x, y, 14 * Math.Max(1f, Font.Height / 15f) / _scale))
                RouteNote?.Invoke("🛣 Haritadaki rota silindi.");
            Invalidate();
        }
        else if (click && !_heatButton.IsEmpty && _heatButton.Contains(e.Location))
        {
            _heat = !_heat;
            Invalidate();
        }
        else if (click && _editObstacles && e.Button == MouseButtons.Left && _editMap.Length > 0 && _scale > 0)
        {
            // A click: the obstacle under it taken away; on the ground a circle put (the circle tool; the others draw by dragging).
            var (x, y) = World(e.Location);
            if (VisionObstacles.Remove(_editMap, x, y))
                ObstacleEdited?.Invoke(false);
            else if (_tool == ObstacleShape.Circle)
            {
                VisionObstacles.Add(_editMap, new VisionObstacles.Spot { X = x, Y = y });
                ObstacleEdited?.Invoke(true);
            }
            Invalidate();
        }
    }

    /// <summary>A button of the route row clicked: draw, walk (start / end), take away, keep the drawn one, drop it.</summary>
    private void RouteButton(int i)
    {
        var engine = _engine?.Invoke();
        switch (i)
        {
            case 0:
                _routeTool = 0;
                break;
            case 1:
                if (engine == null)
                    RouteNote?.Invoke("🚶 Yürüyerek rota kaydı için oyun açık ve PARDUS'a bağlı olmalı.");
                else if (engine.RecordingRoute)
                {
                    var (kept, text) = engine.StopRouteRecording(true);
                    if (!kept)
                        RouteNote?.Invoke("🚶 " + text);
                }
                else if (engine.BotRunning)
                    RouteNote?.Invoke("🚶 Yürüyerek rota kaydı için önce botu durdur: yolu sen yürüyeceksin.");
                else
                    engine.StartRouteRecording();
                break;
            case 2:
                _routeTool = 1;
                _drawing.Clear();
                break;
            case 3:
                if (_drawing.Count >= 2 && _routeMap.Length > 0)
                {
                    double metres = VisionRoutes.Length(_drawing) / 100;
                    var route = VisionRoutes.Add(_routeMap, _drawing, "çizim");
                    RouteNote?.Invoke($"🛣 Rota kaydedildi: {route.Name}, {metres:0} m. Bot satışa giderken ve dönerken bundan sonra bu rotayı kullanacak.");
                    _drawing.Clear();
                }
                break;
            case 4:
                if (engine is { RecordingRoute: true })
                    RouteNote?.Invoke("🚶 " + engine.StopRouteRecording(false).Text);
                _drawing.Clear();
                break;
        }
        Invalidate();
    }

    /// <summary>The heat map emptied, asked first (the user: "ısı haritasını sıfırlama da yapalım").</summary>
    private void ClearHeat()
    {
        if (!AskBox.Ask(FindForm(), "Isı haritasını sıfırla", "Isı haritası tamamen silinsin mi?",
                "Botun nerede ne kadar kaldığı ve nerelerde takıldığı bütün haritalarda silinir; geri alınamaz. "
                + "Bot ısı haritasından yol da bulduğu için bu yollar da unutulur. Ortak havuzdaysan diğer bilgisayarlarda da silinir.",
                "Sıfırla", "Vazgeç", AskBox.Kind.Danger))
            return;
        SekoBot.Bot.VisionHeat.Shared.Clear();
        RouteNote?.Invoke("🌡 Isı haritası sıfırlandı.");
        Invalidate();
    }

    /// <summary>
    /// The view kept over the map (the user: "haritadan çok çok uzaklaşıp gidebiliyorum"): its middle stays on the
    /// map's ground, or within a few hundred metres of the character when the map's size isn't known.
    /// </summary>
    internal static (double X, double Y) KeepOnMap((double X, double Y) centre, RectangleF? map, (double X, double Y) me, double reach)
    {
        if (map is { } m && m.Width > 0 && m.Height > 0)
            return (Math.Clamp(centre.X, m.Left, m.Right), Math.Clamp(centre.Y, m.Top, m.Bottom));
        return (Math.Clamp(centre.X, me.X - reach, me.X + reach), Math.Clamp(centre.Y, me.Y - reach, me.Y + reach));
    }

    // ── The ground: the game's own map picture, the mountains and the roads, drawn once per map ──

    /// <summary>The ground's picture: the game's own map, the hills over it, then the mountains and the roads.</summary>
    private static Bitmap BuildGround(string map, RoadMap? roads, SlopeMap? slopes, Area area)
    {
        if (roads == null)
        {
            // No roads read yet: the hills alone.
            double unit = Math.Max(RoadMap.Cell / Detail, Math.Max(area.Width, area.Height) / 2400);
            var bare = new Bitmap(Math.Max(1, (int)(area.Width / unit)), Math.Max(1, (int)(area.Height / unit)), PixelFormat.Format32bppPArgb);
            using var on = Graphics.FromImage(bare);
            on.Clear(Color.FromArgb(38, 48, 42));
            if (slopes != null)
                DrawRelief(on, slopes, area, bare.Width, bare.Height);
            return bare;
        }
        int w = roads.Columns, h = roads.Rows;
        // Masks a pixel a cell: the roads, the mountains.
        // Smooth outlines (the cells' steps blurred and drawn sharp again): roads and mountains as drawn by hand.
        using var roadCells = Mask(roads, w, h, roads.OnRoad);
        using var mountainCells = Mask(roads, w, h, roads.Mountain);
        using var roadMask = Smooth(roadCells, w * Detail, h * Detail, Detail + 1);
        using var mountainMask = Smooth(mountainCells, w * Detail, h * Detail, Detail + 2);
        var ground = new Bitmap(w * Detail, h * Detail, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(ground))
        {
            g.Clear(Color.FromArgb(20, 27, 24));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var all = new Rectangle(0, 0, ground.Width, ground.Height);
            // The game's picture, a little darker and calmer (the marks on it must stand out).
            try
            {
                string file = RoadMap.PictureOf(Path.Combine(ProfileStore.Directory, "haritalar"), map);
                if (File.Exists(file))
                {
                    using var picture = new Bitmap(file);
                    using var calm = new ImageAttributes();
                    calm.SetColorMatrix(new ColorMatrix(
                    [
                        [0.50f, 0.04f, 0.04f, 0, 0],
                        [0.06f, 0.52f, 0.06f, 0, 0],
                        [0.04f, 0.04f, 0.56f, 0, 0],
                        [0, 0, 0, 1, 0],
                        [0.02f, 0.03f, 0.05f, 0, 1],
                    ]));
                    g.DrawImage(picture, all, 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, calm);
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException) { }
            if (slopes != null)
                DrawRelief(g, slopes, area, ground.Width, ground.Height);
            // A mask drawn in a colour (its white made that colour, soft at its edges).
            void Tinted(Bitmap mask, Color color, int dx = 0, int dy = 0)
            {
                using var tint = new ImageAttributes();
                tint.SetColorMatrix(new ColorMatrix(
                [
                    [0, 0, 0, 0, 0],
                    [0, 0, 0, 0, 0],
                    [0, 0, 0, 0, 0],
                    [0, 0, 0, color.A / 255f, 0],
                    [color.R / 255f, color.G / 255f, color.B / 255f, 0, 1],
                ]));
                g.DrawImage(mask, new Rectangle(dx, dy, ground.Width, ground.Height), 0, 0, mask.Width, mask.Height, GraphicsUnit.Pixel, tint);
            }
            // Mountains: violet, hatched (never walked into).
            Tinted(mountainMask, Color.FromArgb(150, 46, 34, 82));
            using (var hatched = Hatched(mountainMask, ground.Width, ground.Height))
                g.DrawImage(hatched, 0, 0);
            // Roads: a dark edge under them, then the road, sand-coloured, soft-edged, a light top edge.
            foreach (var (dx, dy) in new[] { (-2, 0), (2, 0), (0, -2), (0, 2) })
                Tinted(roadMask, Color.FromArgb(120, 20, 16, 10), dx, dy);
            Tinted(roadMask, Color.FromArgb(235, 176, 150, 104));
            Tinted(roadMask, Color.FromArgb(60, 236, 214, 160), 0, -1);
        }
        return ground;
    }

    private static Bitmap Mask(RoadMap roads, int w, int h, Func<double, double, bool> on)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var row = new int[w];
        int white = Color.White.ToArgb();
        for (int y = 0; y < h; y++)
        {
            double wy = roads.StartY + (y + 0.5) * RoadMap.Cell;
            for (int x = 0; x < w; x++)
                row[x] = on(roads.StartX + (x + 0.5) * RoadMap.Cell, wy) ? white : 0;
            System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, w);
        }
        bmp.UnlockBits(data);
        return bmp;
    }

    /// <summary>
    /// The cells' mask made <paramref name="width"/> × <paramref name="height"/> with a smooth outline: drawn big, blurred
    /// (a box of <paramref name="radius"/> twice), then the edge made crisp again (a soft step at half way).
    /// </summary>
    private static Bitmap Smooth(Bitmap cells, int width, int height, int radius)
    {
        var big = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(cells, new Rectangle(0, 0, width, height), 0, 0, cells.Width, cells.Height, GraphicsUnit.Pixel);
        }
        var data = big.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        int n = width * height;
        var px = new int[n];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, n);
        var a = new float[n];
        for (int i = 0; i < n; i++)
            a[i] = ((uint)px[i] >> 24) / 255f;
        var t = new float[n];
        for (int pass = 0; pass < 2; pass++)
        {
            // Rows, then columns: running sums.
            for (int y = 0; y < height; y++)
            {
                float sum = 0;
                int row = y * width;
                for (int x = -radius; x < width; x++)
                {
                    if (x + radius < width) sum += a[row + x + radius];
                    if (x - radius - 1 >= 0) sum -= a[row + x - radius - 1];
                    if (x >= 0) t[row + x] = sum / (2 * radius + 1);
                }
            }
            for (int x = 0; x < width; x++)
            {
                float sum = 0;
                for (int y = -radius; y < height; y++)
                {
                    if (y + radius < height) sum += t[(y + radius) * width + x];
                    if (y - radius - 1 >= 0) sum -= t[(y - radius - 1) * width + x];
                    if (y >= 0) a[y * width + x] = sum / (2 * radius + 1);
                }
            }
        }
        for (int i = 0; i < n; i++)
        {
            float v = Math.Clamp((a[i] - 0.38f) / 0.24f, 0, 1);
            v = v * v * (3 - 2 * v);
            px[i] = (int)((uint)(v * 255) << 24 | 0xFFFFFFu);
        }
        System.Runtime.InteropServices.Marshal.Copy(px, 0, data.Scan0, n);
        big.UnlockBits(data);
        return big;
    }

    /// <summary>Thin diagonal lines where the mask is (the mountains), nothing elsewhere.</summary>
    private static Bitmap Hatched(Bitmap mask, int width, int height)
    {
        var big = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(mask, new Rectangle(0, 0, width, height), 0, 0, mask.Width, mask.Height, GraphicsUnit.Pixel);
        }
        var data = big.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var row = new int[width];
        int line = Color.FromArgb(34, 210, 190, 255).ToArgb();
        for (int y = 0; y < height; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, width);
            for (int x = 0; x < width; x++)
                row[x] = (uint)row[x] >> 24 >= 128 && (x + y) % 9 == 0 ? line : 0;
            System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, width);
        }
        big.UnlockBits(data);
        return big;
    }

    /// <summary>One obstacle on the map: a circle, a thick line with round ends, or a box.</summary>
    private static void DrawObstacle(Graphics g, VisionObstacles.Spot spot, Func<double, double, PointF> at, double scale, float u, Brush fill, Pen edge)
    {
        switch (spot.Shape)
        {
            case ObstacleShape.Line:
            {
                var a = at(spot.X, spot.Y);
                var b = at(spot.X2, spot.Y2);
                float w = Math.Max(4f * u, (float)(spot.Size * 2 * scale));
                using var path = new GraphicsPath();
                path.AddLine(a, b);
                if (a == b)
                    path.AddEllipse(a.X - w / 2, a.Y - w / 2, w, w);
                else
                    using (var widen = new Pen(Color.Black, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        path.Widen(widen);
                g.FillPath(fill, path);
                g.DrawPath(edge, path);
                break;
            }
            case ObstacleShape.Box:
            {
                var a = at(Math.Min(spot.X, spot.X2), Math.Min(spot.Y, spot.Y2));
                var b = at(Math.Max(spot.X, spot.X2), Math.Max(spot.Y, spot.Y2));
                var r = RectangleF.FromLTRB(a.X, a.Y, Math.Max(b.X, a.X + 3 * u), Math.Max(b.Y, a.Y + 3 * u));
                g.FillRectangle(fill, r);
                g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height);
                break;
            }
            default:
            {
                var c = at(spot.X, spot.Y);
                float r = Math.Max(3f * u, (float)(spot.Size * scale));
                g.FillEllipse(fill, c.X - r, c.Y - r, 2 * r, 2 * r);
                g.DrawEllipse(edge, c.X - r, c.Y - r, 2 * r, 2 * r);
                break;
            }
        }
    }

    /// <summary>The map seen straight from above: the ground, what stands on it, everything on it and the names.</summary>
    private void PaintFlat(Graphics g, MapScene scene, Bitmap? ground, float u)
    {
        var me = (scene.X, scene.Y);
        double scale = _scale;
        PointF At(double x, double y) => new((float)(Width / 2.0 + (x - _cx) * scale), (float)(Height / 2.0 + (y - _cy) * scale));
        bool near = scale * 100 >= 3.2; // close enough for names
        if (ground != null && _area is { } drawn)
        {
            var tl = At(drawn.X, drawn.Y);
            var size = new SizeF((float)(drawn.Width * scale), (float)(drawn.Height * scale));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(ground, new RectangleF(tl, size));
            g.PixelOffsetMode = PixelOffsetMode.Default;
            using var edge = new Pen(Color.FromArgb(90, Theme.BorderStrong), 1.5f * u);
            g.DrawRectangle(edge, tl.X, tl.Y, size.Width, size.Height);
        }
        if (_roads == null)
        {
            using var note = Sized(0.95f);
            TextRenderer.DrawText(g, scene.Map.Length == 0 ? "Hangi haritada olunduğu henüz bilinmiyor (M haritasına bakılınca yollar görünür)."
                : "Bu haritanın yolları henüz bilinmiyor.", note, new Rectangle(0, Height - (int)(70 * u), Width, (int)(24 * u)), Theme.Faint, TextFormatFlags.HorizontalCenter);
        }
        // A light grid every 50 m (100 m far out): distances at a glance.
        {
            double step = scale * 5000 >= 60 * u ? 5000 : 10000;
            using var grid = new Pen(Color.FromArgb(16, 255, 255, 255), 1f);
            double x0 = Math.Floor((_cx - Width / 2.0 / scale) / step) * step, y0 = Math.Floor((_cy - Height / 2.0 / scale) / step) * step;
            for (double x = x0; x < _cx + Width / 2.0 / scale; x += step)
                g.DrawLine(grid, At(x, 0).X, 0, At(x, 0).X, Height);
            for (double y = y0; y < _cy + Height / 2.0 / scale; y += step)
                g.DrawLine(grid, 0, At(0, y).Y, Width, At(0, y).Y);
        }

        if (_heat && scene.Screen && scene.Map.Length > 0)
            DrawHeat(g, scene.Map, At, scale, u);

        using var label = Sized(0.82f, FontStyle.Bold);
        // Names drawn last, over every mark (a mob dot hid part of "Farm alanı").
        var labels = new List<Action>();
        void Tag(string text, PointF at, Color color, float below) => labels.Add(() => DrawTag(text, at, color, below));
        void DrawTag(string text, PointF at, Color color, float below)
        {
            var sz = TextRenderer.MeasureText(text, label);
            var box = new RectangleF(at.X - sz.Width / 2f - 5 * u, at.Y + below, sz.Width + 10 * u, sz.Height + 2 * u);
            using (var path = Theme.RoundRect(box, box.Height / 2))
            using (var back = new SolidBrush(Color.FromArgb(200, 8, 11, 16)))
                g.FillPath(back, path);
            TextRenderer.DrawText(g, text, label, Rectangle.Round(box), color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        if (_terrainNow is { } terrain && _profile().MapSolids)
            DrawSolids(g, terrain, At, scale, u);
        DrawLearned(g, scene, At, scale, u);

        // The saved farm area: a gold ring, softly filled.
        if (scene.Farm is { } spot)
        {
            var c = At(spot.X, spot.Y);
            float r = (float)(spot.Metres * 100 * scale);
            if (r > 2)
            {
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(c.X - r, c.Y - r, 2 * r, 2 * r);
                    using var fill = new PathGradientBrush(path) { CenterColor = Color.FromArgb(8, Theme.Gold), SurroundColors = [Color.FromArgb(48, Theme.Gold)] };
                    g.FillPath(fill, path);
                }
                using var pen = new Pen(Color.FromArgb(210, Theme.Gold), 1.8f * u) { DashStyle = DashStyle.Dash };
                g.DrawEllipse(pen, c.X - r, c.Y - r, 2 * r, 2 * r);
                if (r > 18 * u)
                    Tag("Farm alanı", new PointF(c.X, c.Y - r), Theme.GoldLight, -9 * u);
            }
        }

        // The obstacles the user put (GÖRÜNTÜ): red hatched shapes (circles, lines, boxes), kept away from; the one under
        // the mouse lit gold while editing (a click takes it away, the wheel grows it); the one being drawn dashed gold.
        if (scene.Shapes is { } shapes)
        {
            var lit = _editObstacles && _mouseWorld is { } mouse && _drawFrom == null ? VisionObstacles.Under(shapes, mouse.X, mouse.Y) : null;
            using var fill = new HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(110, Theme.Red), Color.FromArgb(30, Theme.Red));
            using var edge = new Pen(Color.FromArgb(170, Theme.Red), 1.2f * u);
            using var litFill = new HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(150, Theme.Gold), Color.FromArgb(40, Theme.Gold));
            using var litEdge = new Pen(Theme.GoldLight, 1.8f * u);
            foreach (var shape in shapes)
                DrawObstacle(g, shape, At, scale, u, shape == lit ? litFill : fill, shape == lit ? litEdge : edge);
            if (_drawFrom is { } start)
            {
                using var preview = new SolidBrush(Color.FromArgb(50, Theme.Gold));
                using var dashed = new Pen(Theme.GoldLight, 1.6f * u) { DashStyle = DashStyle.Dash };
                DrawObstacle(g, ShapeOf(_tool, start, _drawTo), At, scale, u, preview, dashed);
            }
        }
        else
        using (var caughtFill = new System.Drawing.Drawing2D.HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(110, Theme.Red), Color.FromArgb(30, Theme.Red)))
        using (var caughtEdge = new Pen(Color.FromArgb(170, Theme.Red), 1.2f * u))
            foreach (var (x, y, metres) in scene.Caught)
            {
                var c = At(x, y);
                float r = Math.Max(3f * u, (float)(metres * 100 * scale));
                g.FillEllipse(caughtFill, c.X - r, c.Y - r, 2 * r, 2 * r);
                g.DrawEllipse(caughtEdge, c.X - r, c.Y - r, 2 * r, 2 * r);
            }

        // The routes taught (drawn or walked): teal lines, their names while editing them; the one being drawn gold, dashed,
        // to the mouse; the one being walked orange.
        if (scene.Map.Length > 0)
        {
            using var routeUnder = new Pen(Color.FromArgb(120, 8, 20, 20), 6f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var routeLine = new Pen(Color.FromArgb(235, 70, 215, 190), 2.6f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            foreach (var route in VisionRoutes.On(scene.Map))
            {
                PointF[] line = [.. route.Line.Select(p => At(p.X, p.Y))];
                if (line.Length < 2)
                    continue;
                g.DrawLines(routeUnder, line);
                g.DrawLines(routeLine, line);
                if (_routes)
                    Tag(route.Name, line[0], Color.FromArgb(120, 230, 210), 5 * u);
            }
            if (_engine?.Invoke() is { RecordingRoute: true } rec && rec.RecordedMap == scene.Map && rec.RecordedSoFar is { Count: > 0 } walked)
            {
                PointF[] line = [.. walked.Select(p => At(p.X, p.Y))];
                using var walkPen = new Pen(Color.FromArgb(240, 255, 150, 50), 3f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
                if (line.Length >= 2)
                    g.DrawLines(walkPen, line);
                using var dot = new SolidBrush(Color.FromArgb(255, 255, 170, 70));
                float r = 5 * u;
                g.FillEllipse(dot, line[^1].X - r, line[^1].Y - r, 2 * r, 2 * r);
            }
            if (_routes && _drawing.Count > 0)
            {
                var line = _drawing.Select(p => At(p.X, p.Y)).ToList();
                if (_mouseWorld is { } m)
                    line.Add(At(m.X, m.Y));
                using var dashed = new Pen(Theme.GoldLight, 2.4f * u) { DashStyle = DashStyle.Dash, LineJoin = LineJoin.Round };
                if (line.Count >= 2)
                    g.DrawLines(dashed, [.. line]);
                using var corner = new SolidBrush(Theme.Gold);
                foreach (var p in _drawing.Select(p => At(p.X, p.Y)))
                    g.FillEllipse(corner, p.X - 4 * u, p.Y - 4 * u, 8 * u, 8 * u);
            }
        }

        // The way the bot would take to the seller from here (not on a trip; the user: "normal zamanda da göstersen gideceği
        // yolu"): a dashed green line, its length at the seller.
        if (scene.Way is not { Count: > 0 } && scene.Planned is { } planned && planned.Corners.Count > 0)
        {
            var line = new List<PointF> { At(planned.From.X, planned.From.Y) };
            line.AddRange(planned.Corners.Select(p => At(p.X, p.Y)));
            using var under = new Pen(Color.FromArgb(90, 10, 30, 10), 5f * u) { LineJoin = LineJoin.Round };
            using var pen = new Pen(Color.FromArgb(220, 120, 230, 120), 2f * u) { DashStyle = DashStyle.Dash, LineJoin = LineJoin.Round };
            g.DrawLines(under, [.. line]);
            g.DrawLines(pen, [.. line]);
            var all = new List<(double X, double Y)> { planned.From };
            all.AddRange(planned.Corners);
            Tag($"Satıcıya ≈ {VisionRoutes.Length(all) / 100:0} m", line[^1], Color.FromArgb(150, 240, 150), -24 * u);
        }

        // The shops known on this map: a small round badge, the name when close.
        foreach (var shop in scene.Map.Length > 0 ? NpcBook.Shared.On(scene.Map) : [])
        {
            if (!NpcBook.IsShop(shop.Vnum))
                continue;
            var c = At(shop.X, shop.Y);
            if (c.X < -20 || c.Y < -20 || c.X > Width + 20 || c.Y > Height + 20)
                continue;
            float s = 7f * u;
            using (var back = new SolidBrush(Color.FromArgb(235, 20, 26, 36)))
                g.FillEllipse(back, c.X - s, c.Y - s, 2 * s, 2 * s);
            using (var ring = new Pen(Theme.Green, 1.6f * u))
                g.DrawEllipse(ring, c.X - s, c.Y - s, 2 * s, 2 * s);
            Icons.Draw(g, "cart", new RectangleF(c.X - s * 0.65f, c.Y - s * 0.65f, s * 1.3f, s * 1.3f), Theme.Green, 1.6f);
            if (near)
                Tag(NpcBook.Shops.GetValueOrDefault(shop.Vnum, "Satıcı"), c, Theme.Green, s + 3 * u);
        }

        // The way the bot is walking: a glow under a bright line, arrows along it, a pin at its end.
        if (scene.Way is { Count: > 0 } way)
        {
            var points = new List<PointF> { At(me.X, me.Y) };
            points.AddRange(way.Select(v => At(v.X, v.Y)));
            using (var glow = new Pen(Color.FromArgb(60, Theme.Blue), 7f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(glow, [.. points]);
            using (var line = new Pen(Color.FromArgb(235, 130, 190, 255), 2.2f * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(line, [.. points]);
            float every = 60 * u, carried = every / 2;
            using var arrow = new SolidBrush(Color.FromArgb(235, 210, 232, 255));
            for (int i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                float dx = b.X - a.X, dy = b.Y - a.Y, len = MathF.Sqrt(dx * dx + dy * dy);
                if (len < 1)
                    continue;
                float ux = dx / len, uy = dy / len, at = carried;
                for (; at < len; at += every)
                {
                    float x = a.X + ux * at, y = a.Y + uy * at, s = 4.2f * u;
                    g.FillPolygon(arrow, [new PointF(x + ux * s, y + uy * s), new PointF(x - ux * s * 0.6f - uy * s * 0.8f, y - uy * s * 0.6f + ux * s * 0.8f),
                        new PointF(x - ux * s * 0.6f + uy * s * 0.8f, y - uy * s * 0.6f - ux * s * 0.8f)]);
                }
                carried = at - len;
            }
            var end = points[^1];
            float pin = 6f * u;
            using (var pinFill = new SolidBrush(Theme.Blue))
                g.FillEllipse(pinFill, end.X - pin, end.Y - pin, 2 * pin, 2 * pin);
            using (var pinDot = new SolidBrush(Color.White))
                g.FillEllipse(pinDot, end.X - pin * 0.4f, end.Y - pin * 0.4f, pin * 0.8f, pin * 0.8f);
        }

        DrawFar(g, scene, At, u, Tag);

        // Items on the ground: gold diamonds, outlined.
        using (var item = new SolidBrush(Theme.GoldLight))
        using (var itemEdge = new Pen(Color.FromArgb(200, 60, 40, 0), 1f * u))
            foreach (var d in scene.Drops)
            {
                var c = At(d.X, d.Y);
                float s = 4f * u;
                PointF[] diamond = [new(c.X, c.Y - s), new(c.X + s, c.Y), new(c.X, c.Y + s), new(c.X - s, c.Y)];
                g.FillPolygon(item, diamond);
                g.DrawPolygon(itemEdge, diamond);
            }

        // Mobs: amber, red with a halo when hitting the character, Metin stones violet; the target ringed with a cross.
        using var mobEdge = new Pen(Color.FromArgb(210, 10, 12, 18), 1.2f * u);
        foreach (var m in scene.Mobs)
        {
            var c = At(m.X, m.Y);
            var color = m.Hits ? Theme.Red : m.Metin ? Theme.Violet : Theme.Yellow;
            float s = (m.Metin ? 6f : 4.2f) * u;
            if (m.Hits)
            {
                using var halo = new SolidBrush(Color.FromArgb(70, Theme.Red));
                g.FillEllipse(halo, c.X - s * 2, c.Y - s * 2, s * 4, s * 4);
            }
            using var b = new SolidBrush(color);
            if (m.Metin)
            {
                PointF[] stone = [new(c.X, c.Y - s), new(c.X + s, c.Y), new(c.X, c.Y + s), new(c.X - s, c.Y)];
                g.FillPolygon(b, stone);
                g.DrawPolygon(mobEdge, stone);
            }
            else
            {
                g.FillEllipse(b, c.X - s, c.Y - s, 2 * s, 2 * s);
                g.DrawEllipse(mobEdge, c.X - s, c.Y - s, 2 * s, 2 * s);
            }
            if (m.Target)
            {
                float r = s + 5 * u;
                using var ring = new Pen(Color.White, 1.8f * u);
                g.DrawEllipse(ring, c.X - r, c.Y - r, 2 * r, 2 * r);
                g.DrawLine(ring, c.X - r - 3 * u, c.Y, c.X - r + 3 * u, c.Y);
                g.DrawLine(ring, c.X + r - 3 * u, c.Y, c.X + r + 3 * u, c.Y);
                g.DrawLine(ring, c.X, c.Y - r - 3 * u, c.X, c.Y - r + 3 * u);
                g.DrawLine(ring, c.X, c.Y + r - 3 * u, c.X, c.Y + r + 3 * u);
            }
        }

        // Other players: blue; red when of another kingdom or out to fight; violet a GM. Their names when close.
        foreach (var pl in scene.Players)
        {
            var c = At(pl.X, pl.Y);
            var color = pl.Gm ? Theme.Violet : pl.Enemy ? Theme.Red : Theme.Blue;
            float s = 6f * u;
            PointF[] tri = [new(c.X, c.Y - s), new(c.X + s * 0.9f, c.Y + s * 0.7f), new(c.X - s * 0.9f, c.Y + s * 0.7f)];
            using (var b = new SolidBrush(color))
                g.FillPolygon(b, tri);
            g.DrawPolygon(mobEdge, tri);
            if (near && pl.Name.Length > 0)
                Tag(pl.Gm ? "GM " + pl.Name : pl.Name, c, color, s + 3 * u);
        }

        // The character: where the camera looks (a soft cone), a white arrow with a blue glow (none on a saved map).
        if (!scene.Saved)
        {
            var c = At(me.X, me.Y);
            double yaw = (scene.Yaw ?? -90) * Math.PI / 180;
            float s = 9f * u;
            PointF Turn(double fx, double fy) => new((float)(c.X + fx * Math.Cos(yaw) - fy * Math.Sin(yaw)), (float)(c.Y + fx * Math.Sin(yaw) + fy * Math.Cos(yaw)));
            if (scene.Yaw != null)
            {
                using var cone = new GraphicsPath();
                float r = s * 5;
                cone.AddPie(c.X - r, c.Y - r, 2 * r, 2 * r, (float)(yaw * 180 / Math.PI) - 30, 60);
                using var fill = new PathGradientBrush(cone) { CenterPoint = c, CenterColor = Color.FromArgb(70, 255, 255, 255), SurroundColors = [Color.FromArgb(0, 255, 255, 255)] };
                g.FillPath(fill, cone);
            }
            using (var glow = new SolidBrush(Color.FromArgb(70, Theme.Blue)))
                g.FillEllipse(glow, c.X - s * 1.6f, c.Y - s * 1.6f, s * 3.2f, s * 3.2f);
            PointF[] arrowHead = [Turn(s * 1.2, 0), Turn(-s * 0.8, s * 0.75), Turn(-s * 0.35, 0), Turn(-s * 0.8, -s * 0.75)];
            using (var b = new SolidBrush(Color.White))
                g.FillPolygon(b, arrowHead);
            using (var edge = new Pen(Color.FromArgb(30, 60, 110), 1.4f * u) { LineJoin = LineJoin.Round })
                g.DrawPolygon(edge, arrowHead);
        }

        DrawEvents(g, scene, At, scale, u);
        foreach (var draw in labels)
            draw();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Inset);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float u = Math.Max(1f, Font.Height / 15f);
        var (scene, empty) = _scene();
        // The bot not playing (GÖRÜNTÜ): the saved map, picked by hand (the last live picture would stand still).
        if (_saved?.Invoke() is { } saved)
            scene = saved;
        if (scene == null)
        {
            using var big = Sized(1.2f, FontStyle.Bold);
            // What will be here, under the reason (an empty dark box said nothing).
            var top = ClientRectangle with { Height = Height / 2 + big.Height / 2 };
            TextRenderer.DrawText(g, empty, big, top, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.Bottom | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, "Oyun açılınca harita, karakter ve moblar burada görünür.", Font,
                new Rectangle(8, top.Bottom + 4, Width - 16, Font.Height * 3), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak);
            Counts = "";
            return;
        }
        _editMap = scene.Screen ? scene.Map : "";
        _routeMap = scene.Map;
        var ground = Ground(scene);
        var me = (scene.X, scene.Y);
        // World → screen: the character in the middle (or where it was dragged to, or the whole map); Y downwards.
        if (_whole && _area is { } extent)
        {
            double mw = extent.Width, mh = extent.Height;
            _scale = Math.Min((Width - 24 * u) / mw, (Height - 24 * u) / mh);
            (_cx, _cy) = (extent.X + mw / 2, extent.Y + mh / 2);
        }
        else
        {
            _scale = Math.Min(Width, Height) / 2.0 / (_radius * 100);
            if (_pan is { } pan)
                _pan = KeepOnMap(pan, _area?.Box,
                    (me.X, me.Y), 300 * 100);
            (_cx, _cy) = _pan ?? (me.X, me.Y);
        }
        double scale = _scale;
        if (ThreeNow(scene))
            PaintThree(g, scene, ground, u);
        else
            PaintFlat(g, scene, ground, u);

        // ── On top: where (top left), the compass (top right), the legend (bottom left), the scale (bottom right) ──
        void Glass(RectangleF r)
        {
            using var path = Theme.RoundRect(r, 8 * u);
            using var back = new SolidBrush(Color.FromArgb(210, 10, 13, 19));
            g.FillPath(back, path);
            using var pen = new Pen(Color.FromArgb(150, Theme.BorderStrong), 1f);
            g.DrawPath(pen, path);
        }
        using var title = Sized(1.05f, FontStyle.Bold);
        using var small = Sized(0.82f);
        {
            string head = scene.Head;
            string sub = scene.Sub + (Following ? "" : "   ·   serbest bakış (Ortala ile geri dön)") + (_threeShown ? "   ·   sol tuş kaydır, sağ tuş döndür, tekerlek yakınlaştır" : "");
            int tw = Math.Max(TextRenderer.MeasureText(head, title).Width, TextRenderer.MeasureText(sub, small).Width) + (int)(22 * u);
            var box = new RectangleF(10 * u, 10 * u, tw, title.Height + small.Height + 14 * u);
            Glass(box);
            TextRenderer.DrawText(g, head, title, new Point((int)(box.X + 11 * u), (int)(box.Y + 6 * u)), Theme.Text, TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, sub, small, new Point((int)(box.X + 11 * u), (int)(box.Y + 8 * u + title.Height)), Theme.Muted, TextFormatFlags.NoPrefix);
            // A saved map: another one picked under the title (the maps whose roads are kept).
            _pickButton = RectangleF.Empty;
            if (scene.Saved)
            {
                using var bold = Sized(0.85f, FontStyle.Bold);
                string text = "🗺  Harita seç  ▾";
                var b = new RectangleF(box.X, box.Bottom + 6 * u, TextRenderer.MeasureText(text, bold).Width + 22 * u, 26 * u);
                Glass(b);
                using (var path = Theme.RoundRect(b, 8 * u))
                using (var pen = new Pen(Color.FromArgb(150, Theme.Gold)))
                    g.DrawPath(pen, path);
                TextRenderer.DrawText(g, text, bold, Rectangle.Round(b), Theme.GoldLight,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                _pickButton = b;
            }
        }
        {
            float r = 18 * u;
            var c = new PointF(Width - 12 * u - r, 12 * u + r);
            Glass(new RectangleF(c.X - r, c.Y - r, 2 * r, 2 * r));
            using var north = new SolidBrush(Theme.Red);
            using var south = new SolidBrush(Theme.Muted);
            double turn = _threeShown ? -_yaw * Math.PI / 180 : 0;
            PointF Needle(float x, float y) => new((float)(c.X + x * Math.Cos(turn) - y * Math.Sin(turn)), (float)(c.Y + x * Math.Sin(turn) + y * Math.Cos(turn)));
            g.FillPolygon(north, [Needle(0, -r * 0.72f), Needle(r * 0.22f, 0), Needle(-r * 0.22f, 0)]);
            g.FillPolygon(south, [Needle(0, r * 0.72f), Needle(r * 0.22f, 0), Needle(-r * 0.22f, 0)]);
            TextRenderer.DrawText(g, "K", small, new Rectangle((int)(c.X - r), (int)(c.Y + r + 2 * u), (int)(2 * r), small.Height), Theme.Muted, TextFormatFlags.HorizontalCenter);
        }
        _centerButton = RectangleF.Empty;
        _obstacleButton = RectangleF.Empty;
        float buttonTop = 12 * u + 36 * u + small.Height + 10 * u;
        if (ShowCenterButton && scene.Screen)
        {
            // Obstacles put / taken away (under the compass): amber while editing.
            using var bold = Sized(0.85f, FontStyle.Bold);
            string text = _editObstacles ? "✓ Bitir" : "Engel koy";
            float w = Math.Max(84 * u, TextRenderer.MeasureText(text, bold).Width + 18 * u);
            var b = new RectangleF(Width - 12 * u - w, buttonTop, w, 26 * u);
            if (_editObstacles)
            {
                using var path = Theme.RoundRect(b, 8 * u);
                using var back = new SolidBrush(Color.FromArgb(230, Theme.Gold));
                g.FillPath(back, path);
            }
            else
                Glass(b);
            TextRenderer.DrawText(g, text, bold, Rectangle.Round(b), _editObstacles ? Accent.Tint(20, 16, 8) : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            _obstacleButton = b;
            buttonTop = b.Bottom + 6 * u;
        }
        _heatButton = RectangleF.Empty;
        if (scene.Screen)
        {
            // The heat map on / off (under "Engel koy"): gold while shown.
            using var bold = Sized(0.85f, FontStyle.Bold);
            string text = _heat ? "✓ Isı haritası" : "Isı haritası";
            float w = Math.Max(84 * u, TextRenderer.MeasureText(text, bold).Width + 18 * u);
            var b = new RectangleF(Width - 12 * u - w, buttonTop, w, 26 * u);
            if (_heat)
            {
                using var path = Theme.RoundRect(b, 8 * u);
                using var back = new SolidBrush(Color.FromArgb(230, Theme.Gold));
                g.FillPath(back, path);
            }
            else
                Glass(b);
            TextRenderer.DrawText(g, text, bold, Rectangle.Round(b), _heat ? Accent.Tint(20, 16, 8) : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            _heatButton = b;
            buttonTop = b.Bottom + 6 * u;
            if (_heat)
            {
                // What the colours are, under it.
                using var note = Sized(0.78f);
                const string legend = "sarı/kırmızı = yolda · mavi = farmda\nkoyu = çok kalındı · kırmızı nokta = takıldı";
                var sz = TextRenderer.MeasureText(legend, note);
                var nb = new RectangleF(Width - 12 * u - sz.Width - 12 * u, buttonTop, sz.Width + 12 * u, sz.Height + 8 * u);
                Glass(nb);
                TextRenderer.DrawText(g, legend, note, Rectangle.Round(nb), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                buttonTop = nb.Bottom + 6 * u;
            }
        }
        _routesButton = RectangleF.Empty;
        _heatClearButton = RectangleF.Empty;
        if (scene.Map.Length > 0 || scene.Screen)
        {
            using var bold = Sized(0.85f, FontStyle.Bold);
            // The heat map emptied (beside its button, while shown).
            if (_heat && !_heatButton.IsEmpty)
            {
                const string clear = "Sıfırla";
                float cw = TextRenderer.MeasureText(clear, bold).Width + 18 * u;
                var cb = new RectangleF(_heatButton.X - 6 * u - cw, _heatButton.Y, cw, _heatButton.Height);
                Glass(cb);
                TextRenderer.DrawText(g, clear, bold, Rectangle.Round(cb), Theme.Red,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                _heatClearButton = cb;
            }
            // The routes taught: shown, drawn, walked, taken away (under the heat map's button): gold while editing.
            string text = _routes ? "✓ Rotalar" : "Rotalar";
            float w = Math.Max(84 * u, TextRenderer.MeasureText(text, bold).Width + 18 * u);
            var b = new RectangleF(Width - 12 * u - w, buttonTop, w, 26 * u);
            if (_routes)
            {
                using var path = Theme.RoundRect(b, 8 * u);
                using var back = new SolidBrush(Color.FromArgb(230, Theme.Gold));
                g.FillPath(back, path);
            }
            else
                Glass(b);
            TextRenderer.DrawText(g, text, bold, Rectangle.Round(b), _routes ? Accent.Tint(20, 16, 8) : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            _routesButton = b;
            buttonTop = b.Bottom + 6 * u;
        }
        buttonTop = DrawEventsButton(g, scene, Glass, u, buttonTop);
        buttonTop = DrawLayersButton(g, scene, Glass, u, buttonTop);
        buttonTop = DrawThreeButton(g, scene, Glass, u, buttonTop);
        if (ShowCenterButton && !Following)
        {
            // Back to the character (under the compass).
            using var bold = Sized(0.85f, FontStyle.Bold);
            var b = new RectangleF(Width - 12 * u - 84 * u, buttonTop, 84 * u, 26 * u);
            Glass(b);
            TextRenderer.DrawText(g, "◎ Ortala", bold, Rectangle.Round(b), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            _centerButton = b;
            buttonTop = b.Bottom + 6 * u;
        }
        // The players around, under the buttons on the right.
        if (!scene.Screen && !scene.Saved)
            DrawPlayerList(g, scene, small, u, Glass, Width - 12 * u, buttonTop + 4 * u);
        if (_editObstacles)
        {
            // What a click does, over the map's top middle.
            using var bold = Sized(0.9f, FontStyle.Bold);
            string text = !scene.Screen ? "Engeller sadece görüntü modunda kullanılır."
                : _editMap.Length == 0 ? "Haritanın yeri henüz bilinmiyor: bot M haritasına bakınca engel koyabilirsin."
                : (scene.Saved ? "" : "Bot duraklatıldı.  ")
                  + (_tool == ObstacleShape.Circle ? "Tıkla ya da sürükle → daire" : _tool == ObstacleShape.Line ? "Sürükle → çizgi" : "Sürükle → kare alan")
                  + "  ·  engele tıkla → sil  ·  engelin üstünde tekerlek → büyüt / küçült  ·  sağ tuşla sürükle → haritayı kaydır";
            // Broken into lines on a narrow map (the side panel's).
            int most = Math.Max(120, (int)(Width - 40 * u));
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
            var sz = TextRenderer.MeasureText(text, bold, new Size(most, int.MaxValue), flags);
            float top = 30 * u + title.Height + small.Height;
            if (!_obstacleButton.IsEmpty)
                top = Math.Max(top, _obstacleButton.Bottom + 8 * u);
            var b = new RectangleF((Width - sz.Width) / 2f - 14 * u, top, sz.Width + 28 * u, sz.Height + 14 * u);
            Glass(b);
            TextRenderer.DrawText(g, text, bold, Rectangle.Round(b), _editMap.Length > 0 ? Theme.GoldLight : Theme.Yellow, flags);
            // The shapes to draw, a row under it: the chosen one gold.
            Array.Clear(_toolButtons);
            if (_editMap.Length > 0)
            {
                string[] names = ["◯  Daire", "╱  Çizgi", "▭  Kare"];
                float bw = Math.Min(86 * u, (Width - 24 * u - 2 * 6 * u) / 3), bh = 26 * u, x0 = (Width - 3 * bw - 2 * 6 * u) / 2;
                for (int i = 0; i < 3; i++)
                {
                    var r = new RectangleF(x0 + i * (bw + 6 * u), b.Bottom + 6 * u, bw, bh);
                    bool on = (int)_tool == i;
                    if (on)
                    {
                        using var path = Theme.RoundRect(r, 8 * u);
                        using var back = new SolidBrush(Color.FromArgb(230, Theme.Gold));
                        g.FillPath(back, path);
                    }
                    else
                        Glass(r);
                    TextRenderer.DrawText(g, names[i], bold, Rectangle.Round(r), on ? Accent.Tint(20, 16, 8) : Theme.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                    _toolButtons[i] = r;
                }
            }
        }
        else
            Array.Clear(_toolButtons);
        Array.Clear(_routeButtons);
        if (_routes && !_editObstacles)
        {
            // What a click does, over the map's top middle, the route tools under it.
            using var bold = Sized(0.9f, FontStyle.Bold);
            var rec = _engine?.Invoke();
            bool recording = rec is { RecordingRoute: true };
            string text = recording ? "🚶 " + rec!.RouteRecordText
                : _routeMap.Length == 0 ? "Haritanın yeri henüz bilinmiyor: bot M haritasına bakınca rota çizebilirsin."
                : _routeTool == 1 ? "Silmek istediğin rotaya (yeşil çizgi) tıkla."
                : "Haritaya tıklayarak rotanın köşelerini koy (satıcı ile farm alanı arası), sonra ✓ Kaydet.  ·  "
                  + "Ya da botu durdur, \"Yürüyerek kaydet\"e bas ve yolu oyunda kendin yürü.  ·  Bot satışa giderken ve dönerken bu rotaları izler.";
            if (!recording && scene.Planned is { } p)
                text += $"\nŞu an satıcıya giden yol: {p.Source}.";
            int most = Math.Max(120, (int)(Width - 40 * u));
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
            var sz = TextRenderer.MeasureText(text, bold, new Size(most, int.MaxValue), flags);
            float top = 30 * u + title.Height + small.Height;
            if (!_routesButton.IsEmpty)
                top = Math.Max(top, _routesButton.Bottom + 8 * u);
            if (!_centerButton.IsEmpty)
                top = Math.Max(top, _centerButton.Bottom + 8 * u);
            var box = new RectangleF((Width - sz.Width) / 2f - 14 * u, top, sz.Width + 28 * u, sz.Height + 14 * u);
            Glass(box);
            TextRenderer.DrawText(g, text, bold, Rectangle.Round(box), recording ? Color.FromArgb(255, 190, 110) : Theme.GoldLight, flags);
            {
                string[] names = ["✎  Çiz", recording ? "■  Kaydı bitir" : "🚶  Yürüyerek kaydet", "🗑  Sil", "✓  Kaydet", "✕  İptal"];
                bool[] shown = [!recording && _routeMap.Length > 0, true, !recording && _routeMap.Length > 0, !recording && _drawing.Count >= 2, recording || _drawing.Count > 0];
                bool[] on = [_routeTool == 0 && !recording, recording, _routeTool == 1 && !recording, false, false];
                var widths = names.Select((n, k) => shown[k] ? TextRenderer.MeasureText(n, bold).Width + 20 * u : 0).ToArray();
                // In rows as wide as the map lets (the side panel's map is narrow).
                float gap = 6 * u, bh = 26 * u, room = Width - 16 * u;
                var rows = new List<List<int>> { new() };
                float used = 0;
                for (int k = 0; k < names.Length; k++)
                {
                    if (!shown[k])
                        continue;
                    if (rows[^1].Count > 0 && used + gap + widths[k] > room)
                    {
                        rows.Add([]);
                        used = 0;
                    }
                    used += (rows[^1].Count > 0 ? gap : 0) + widths[k];
                    rows[^1].Add(k);
                }
                var place = new Dictionary<int, RectangleF>();
                for (int row = 0; row < rows.Count; row++)
                {
                    float total = rows[row].Sum(k => widths[k]) + gap * (rows[row].Count - 1), x0 = (Width - total) / 2;
                    foreach (int k in rows[row])
                    {
                        place[k] = new RectangleF(x0, box.Bottom + 6 * u + row * (bh + gap), widths[k], bh);
                        x0 += widths[k] + gap;
                    }
                }
                for (int k = 0; k < names.Length; k++)
                {
                    if (!place.TryGetValue(k, out var r))
                        continue;
                    if (on[k])
                    {
                        using var path = Theme.RoundRect(r, 8 * u);
                        using var back = new SolidBrush(Color.FromArgb(230, recording && k == 1 ? Color.FromArgb(230, 120, 40) : Theme.Gold));
                        g.FillPath(back, path);
                    }
                    else
                        Glass(r);
                    TextRenderer.DrawText(g, names[k], bold, Rectangle.Round(r), on[k] ? Accent.Tint(20, 16, 8) : k == 3 ? Theme.Green : Theme.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                    _routeButtons[k] = r;
                }
            }
        }
        DrawLegend(g, small, u, Glass, scene.Screen);
        if (!_threeShown)
        {
            double metres = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, 80 * u / (scale * 100)))));
            foreach (double k in new[] { 5, 2, 1 })
                if (k * metres * 100 * scale <= 140 * u) { metres *= k; break; }
            float len = (float)(metres * 100 * scale);
            var box = new RectangleF(Width - len - 34 * u, Height - 44 * u, len + 24 * u, 34 * u);
            Glass(box);
            float sx = box.X + 12 * u, sy = box.Bottom - 10 * u;
            using (var line = new Pen(Theme.Text, 2f * u))
            {
                g.DrawLine(line, sx, sy, sx + len, sy);
                g.DrawLine(line, sx, sy - 5 * u, sx, sy + 1);
                g.DrawLine(line, sx + len, sy - 5 * u, sx + len, sy + 1);
            }
            TextRenderer.DrawText(g, $"{metres:0} m", small, new Rectangle((int)sx, (int)(box.Y + 3 * u), (int)len, small.Height), Theme.Text, TextFormatFlags.HorizontalCenter);
        }
        DrawEventTip(g, Glass, u);
        Counts = scene.Counts;
    }

    /// <summary>
    /// BELLEK: the players around, nearest first (top right, under the buttons): name, level, class, guild, kingdom,
    /// how far; a dangerous one red with why, a GM violet.
    /// </summary>
    private void DrawPlayerList(Graphics g, MapScene scene, Font small, float u, Action<RectangleF> glass, float right, float top)
    {
        if (scene.Players.Count == 0)
            return;
        const int most = 8;
        var near = scene.Players.OrderByDescending(p => p.Gm).ThenByDescending(p => p.Enemy)
            .ThenBy(p => Math.Pow(p.X - scene.X, 2) + Math.Pow(p.Y - scene.Y, 2)).Take(most).ToList();
        using var bold = new Font(small, FontStyle.Bold);
        var lines = near.Select(p =>
        {
            double m = Math.Sqrt(Math.Pow(p.X - scene.X, 2) + Math.Pow(p.Y - scene.Y, 2)) / 100;
            var bits = new List<string>();
            if (p.Level > 0) bits.Add($"Sv {p.Level}");
            if (PlayerClass(p.Class) is { Length: > 0 } cls) bits.Add(cls);
            if (p.Empire is >= 1 and <= 3) bits.Add(EmpireName(p.Empire));
            if (p.Guild.Length > 0) bits.Add($"[{p.Guild}]");
            bits.Add($"{m:0} m");
            if (p.Why.Length > 0) bits.Add(p.Why);
            return (Name: (p.Gm ? "GM " : "") + p.Name, Info: string.Join(" · ", bits), Color: p.Gm ? Theme.Violet : p.Enemy ? Theme.Red : Theme.Blue);
        }).ToList();
        string head = $"YAKINDAKİ OYUNCULAR ({scene.Players.Count})";
        float row = small.Height + 4 * u, w = TextRenderer.MeasureText(head, bold).Width;
        foreach (var l in lines)
            w = Math.Max(w, TextRenderer.MeasureText(l.Name, bold).Width + 20 * u + TextRenderer.MeasureText(l.Info, small).Width);
        w = Math.Min(w + 24 * u, Math.Max(160 * u, Width * 0.62f));
        float h = row * (lines.Count + 1) + 12 * u + (scene.Players.Count > most ? row : 0);
        if (w < 160 * u || top + h > Height * 0.62f)
            return;
        var box = new RectangleF(right - w, top, w, h);
        glass(box);
        float x = box.X + 12 * u, y = box.Y + 6 * u;
        TextRenderer.DrawText(g, head, bold, new Point((int)x, (int)y), Theme.GoldLight, TextFormatFlags.NoPrefix);
        foreach (var l in lines)
        {
            y += row;
            using (var b = new SolidBrush(l.Color))
                g.FillEllipse(b, x, y + row / 2 - 4 * u, 7 * u, 7 * u);
            int nameW = TextRenderer.MeasureText(l.Name, bold).Width;
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, l.Name, bold, new Rectangle((int)(x + 12 * u), (int)y, (int)(box.Right - x - 22 * u), small.Height), l.Color == Theme.Blue ? Theme.Text : l.Color, flags);
            TextRenderer.DrawText(g, l.Info, small, new Rectangle((int)(x + 12 * u + nameW + 4 * u), (int)y, (int)Math.Max(0, box.Right - x - 26 * u - nameW), small.Height), Theme.Muted, flags);
        }
        if (scene.Players.Count > most)
            TextRenderer.DrawText(g, $"… {scene.Players.Count - most} oyuncu daha", small, new Point((int)(x + 12 * u), (int)(y + row)), Theme.Muted, TextFormatFlags.NoPrefix);
    }

    internal static string PlayerClass(string cls) => cls switch
    {
        "warrior" => "Savaşçı", "ninja" => "Ninja", "sura" => "Sura", "shaman" => "Şaman", _ => "",
    };

    /// <summary>The kingdom's name ("ırk"); the game's numbers 1, 2, 3.</summary>
    internal static string EmpireName(int empire) => empire switch { 1 => "Kırmızı", 2 => "Sarı", 3 => "Mavi", _ => "" };

    /// <summary>The legend in the bottom left corner: each mark drawn as on the map, two columns.</summary>
    /// <summary>
    /// The heat map: each 2 m cell the bot was in, its colour by where (on the way: gold to red as the time grows; farming:
    /// blue), its strength by how long (log scale, against the most); the cells it was caught in a red dot.
    /// </summary>
    private static void DrawHeat(Graphics g, string map, Func<double, double, PointF> at, double scale, float u)
    {
        var cells = SekoBot.Bot.VisionHeat.Shared.Cells(map);
        if (cells.Count == 0)
            return;
        double most = Math.Max(1, cells.Max(c => c.Trip + c.Farm));
        float side = Math.Max(1.5f, (float)(SekoBot.Bot.VisionHeat.CellSize * scale));
        var smooth = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        foreach (var c in cells)
        {
            double time = c.Trip + c.Farm;
            if (time <= 0)
                continue;
            double k = Math.Clamp(Math.Log(1 + time) / Math.Log(1 + most), 0, 1);
            var p = at(c.X, c.Y);
            Color color = c.Trip >= c.Farm
                ? Color.FromArgb((int)(70 + 170 * k), 255, (int)(220 - 180 * k), 40)
                : Color.FromArgb((int)(60 + 160 * k), 60, (int)(170 + 60 * k), 255);
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, p.X - side / 2, p.Y - side / 2, side, side);
        }
        g.SmoothingMode = smooth;
        using var red = new SolidBrush(Color.FromArgb(230, 235, 40, 40));
        using var ring = new Pen(Color.FromArgb(220, 10, 10, 10), 1f);
        foreach (var c in cells.Where(c => c.Stuck > 0))
        {
            var p = at(c.X, c.Y);
            float r = Math.Max(2.5f * u, Math.Min(7 * u, (2 + c.Stuck) * u));
            g.FillEllipse(red, p.X - r, p.Y - r, 2 * r, 2 * r);
            g.DrawEllipse(ring, p.X - r, p.Y - r, 2 * r, 2 * r);
        }
    }

    private void DrawLegend(Graphics g, Font small, float u, Action<RectangleF> glass, bool screen)
    {
        (string Text, Action<PointF> Mark)[] all =
        [
            ("Sen", at => { using var b = new SolidBrush(Color.White); g.FillPolygon(b, [new PointF(at.X + 6 * u, at.Y), new PointF(at.X - 4 * u, at.Y + 4 * u), new PointF(at.X - 2 * u, at.Y), new PointF(at.X - 4 * u, at.Y - 4 * u)]); }),
            ("Mob", at => { using var b = new SolidBrush(Theme.Yellow); g.FillEllipse(b, at.X - 4 * u, at.Y - 4 * u, 8 * u, 8 * u); }),
            ("Sana vuran mob", at => { using var b = new SolidBrush(Theme.Red); g.FillEllipse(b, at.X - 4 * u, at.Y - 4 * u, 8 * u, 8 * u); }),
            ("Metin taşı", at => { using var b = new SolidBrush(Theme.Violet); g.FillPolygon(b, [new PointF(at.X, at.Y - 5 * u), new PointF(at.X + 5 * u, at.Y), new PointF(at.X, at.Y + 5 * u), new PointF(at.X - 5 * u, at.Y)]); }),
            ("Oyuncu / düşman", at => { using var b = new SolidBrush(Theme.Blue); using var r = new SolidBrush(Theme.Red); g.FillPolygon(b, [new PointF(at.X - 4 * u, at.Y - 5 * u), new PointF(at.X, at.Y + 4 * u), new PointF(at.X - 8 * u, at.Y + 4 * u)]); g.FillPolygon(r, [new PointF(at.X + 5 * u, at.Y - 5 * u), new PointF(at.X + 9 * u, at.Y + 4 * u), new PointF(at.X + 1 * u, at.Y + 4 * u)]); }),
            ("Yerdeki eşya", at => { using var b = new SolidBrush(Theme.GoldLight); g.FillPolygon(b, [new PointF(at.X, at.Y - 4 * u), new PointF(at.X + 4 * u, at.Y), new PointF(at.X, at.Y + 4 * u), new PointF(at.X - 4 * u, at.Y)]); }),
            ("Satıcı", at => { using var ring = new Pen(Theme.Green, 1.6f * u); g.DrawEllipse(ring, at.X - 5 * u, at.Y - 5 * u, 10 * u, 10 * u); }),
            ("Öğretilen rota", at => { using var l = new Pen(Color.FromArgb(235, 70, 215, 190), 2.6f * u); g.DrawLine(l, at.X - 7 * u, at.Y, at.X + 7 * u, at.Y); }),
            ("Satıcıya gideceği yol", at => { using var l = new Pen(Color.FromArgb(220, 120, 230, 120), 2f * u) { DashStyle = DashStyle.Dash }; g.DrawLine(l, at.X - 7 * u, at.Y, at.X + 7 * u, at.Y); }),
            ("Gidilen yol", at => { using var l = new Pen(Color.FromArgb(235, 130, 190, 255), 2.2f * u); g.DrawLine(l, at.X - 7 * u, at.Y, at.X + 7 * u, at.Y); }),
            ("Yol", at => { using var b = new SolidBrush(Color.FromArgb(176, 150, 104)); g.FillRectangle(b, at.X - 7 * u, at.Y - 3 * u, 14 * u, 6 * u); }),
            ("Dağ / su (girilmez)", at => { using var b = new SolidBrush(Color.FromArgb(120, 70, 150)); g.FillRectangle(b, at.X - 7 * u, at.Y - 4 * u, 14 * u, 8 * u); }),
            ("Engel", at => { using var b = new SolidBrush(Color.FromArgb(150, Theme.Red)); g.FillEllipse(b, at.X - 5 * u, at.Y - 5 * u, 10 * u, 10 * u); }),
            ("Dik yamaç (girilmez)", at => { using var b = new HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(214, 96, 58), Color.FromArgb(92, 40, 30)); g.FillRectangle(b, at.X - 7 * u, at.Y - 4 * u, 14 * u, 8 * u); }),
            ("Duvar / yapı", at => { using var b = new SolidBrush(Look(Stands.Wall).Fill); using var h = new SolidBrush(Look(Stands.House).Fill); g.FillRectangle(b, at.X - 7 * u, at.Y - 4 * u, 7 * u, 8 * u); g.FillRectangle(h, at.X, at.Y - 4 * u, 7 * u, 8 * u); }),
            ("Kaya", at => { using var b = new SolidBrush(Look(Stands.Rock).Edge); g.FillPolygon(b, [new PointF(at.X - 6 * u, at.Y + 4 * u), new PointF(at.X - 2 * u, at.Y - 4 * u), new PointF(at.X + 3 * u, at.Y - 2 * u), new PointF(at.X + 6 * u, at.Y + 4 * u)]); }),
            ("Ağaç", at => { using var b = new SolidBrush(Color.FromArgb(120, 62, 138, 74)); using var t = new SolidBrush(Color.FromArgb(96, 150, 84)); g.FillEllipse(b, at.X - 6 * u, at.Y - 6 * u, 12 * u, 12 * u); g.FillEllipse(t, at.X - 2 * u, at.Y - 2 * u, 4 * u, 4 * u); }),
            ("Uzaktaki mob", at => { using var b = new SolidBrush(Color.FromArgb(165, 226, 160, 62)); g.FillEllipse(b, at.X - 2 * u, at.Y - 2 * u, 4 * u, 4 * u); }),
        ];
        // GÖRÜNTÜ: the screen tells no one hitting, no Metin, no players apart; the caught spots only there.
        string[] ground = ["Dik yamaç (girilmez)", "Duvar / yapı", "Kaya", "Ağaç", "Uzaktaki mob"];
        string[] memoryOnly = ["Sana vuran mob", "Metin taşı", "Oyuncu / düşman", .. ground];
        var keys = screen ? all.Where(k => !memoryOnly.Contains(k.Text)).ToArray() : all.Where(k => k.Text is not ("Öğretilen rota" or "Satıcıya gideceği yol")).ToArray();
        float row = small.Height + 5 * u, colW = 0;
        foreach (var k in keys)
            colW = Math.Max(colW, TextRenderer.MeasureText(k.Text, small).Width);
        // Three columns where there is room; a small map leaves the ground's marks out before it drops the whole legend.
        int cols = Width >= (3 * (26 * u + colW) + 20 * u) * 1.6f ? 3 : 2;
        if (!screen && cols == 2)
            keys = [.. keys.Where(k => !ground.Contains(k.Text))];
        int perCol = (int)Math.Ceiling(keys.Length / (double)cols);
        float itemW = 26 * u + colW, boxW = cols * itemW + 20 * u, boxH = perCol * row + 14 * u;
        if (Width < boxW * 1.6f || Height < boxH * 2.2f)
            return;
        var box = new RectangleF(10 * u, Height - boxH - 10 * u, boxW, boxH);
        glass(box);
        for (int i = 0; i < keys.Length; i++)
        {
            float x = box.X + 10 * u + i / perCol * itemW, y = box.Y + 7 * u + i % perCol * row;
            keys[i].Mark(new PointF(x + 8 * u, y + row / 2));
            TextRenderer.DrawText(g, keys[i].Text, small, new Point((int)(x + 22 * u), (int)(y + (row - small.Height) / 2)), Theme.Muted, TextFormatFlags.NoPrefix);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DropBuilding();
            DropThree();
            _ground?.Dispose();
        }
        base.Dispose(disposing);
    }
}

// <summary>A window of its own for the live map / the game view / the computer's details (dark, resizable).</summary>
internal sealed class SideWindow : Form
{
    public SideWindow(string title, Size size)
    {
        Text = "PARDUS · " + title;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = size;
        BackColor = Theme.Background;
        Load += (_, _) => Fx.Polish(this);
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        AppIcon.Use(this);
        MinimumSize = new Size(360, 260);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // The dark title bar of Windows 10/11.
        // Dark title bar: Windows before 10 20H1 has no such setting (cosmetic only).
        try { int on = 1; Native.Win32.DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Background.Quiet("Koyu başlık çubuğu ayarlanamadı", ex); }
    }

    /// <summary>Closing only hides it (opened again as it was).</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }
}
