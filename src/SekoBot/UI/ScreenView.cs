using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// The bots' game pictures (<see cref="ScreenAsk"/>): one of them, or all side by side. Over the local network or the message server the picture
/// comes about once a second as long as this window is open; through the pool one at each asking. A tile clicked fills the
/// window, clicked again: all of them.
/// </summary>
internal sealed class ScreenView : Form
{
    private sealed class Tile
    {
        public required string Name;
        public Bitmap? Picture;
        public DateTime CameUtc, AskedUtc;
        public bool Pool;
        public string Now = "";
        public RectangleF Box, Again, Save;
    }

    private readonly string _folder, _root;
    private readonly Func<IReadOnlyList<(string Name, bool Pool, string Now)>> _bots;
    private readonly List<Tile> _tiles = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly Canvas _canvas;
    private string? _only;
    private DateTime _askedAt = DateTime.MinValue;

    private sealed class Canvas : Control
    {
        public Canvas() => SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    private static ScreenView? _open;

    /// <summary>One window: another bot asked for, it turns to that one.</summary>
    public static void Open(Form owner, string folder, string root, Func<IReadOnlyList<(string, bool, string)>> bots, string? only)
    {
        if (_open is not { IsDisposed: false })
        {
            _open = new ScreenView(folder, root, bots);
            var screen = Screen.FromControl(owner).WorkingArea;
            _open.ClientSize = new Size(Math.Min(1180, screen.Width - 80), Math.Min(760, screen.Height - 100));
            _open.Location = new Point(screen.X + (screen.Width - _open.Width) / 2, screen.Y + (screen.Height - _open.Height) / 2);
            _open._only = only;
            _open.Show(owner);
        }
        _open._only = only;
        if (_open.WindowState == FormWindowState.Minimized)
            _open.WindowState = FormWindowState.Normal;
        _open.Look();
        _open.Activate();
    }

    internal ScreenView(string folder, string root, Func<IReadOnlyList<(string, bool, string)>> bots)
    {
        (_folder, _root, _bots) = (folder, root, bots);
        Text = "Botların ekranı";
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(480, 340);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        AppIcon.Use(this);
        Load += (_, _) => Fx.Polish(this);
        _canvas = new Canvas { Dock = DockStyle.Fill, BackColor = Theme.Background };
        _canvas.Paint += (_, e) => Draw(e.Graphics);
        _canvas.MouseMove += (_, e) => _canvas.Cursor = _tiles.Any(t => t.Box.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
        _canvas.MouseClick += (_, e) => Press(e.Location);
        Controls.Add(_canvas);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape)
                return;
            if (_only != null && _bots().Count > 1)
                (_only, _askedAt) = (null, DateTime.MinValue);
            else
                Close();
        };
        _timer.Tick += (_, _) => Background.Step("Ekranlar penceresi", Look);
        Shown += (_, _) => { Look(); _timer.Start(); };
        FormClosed += (_, _) =>
        {
            _timer.Dispose();
            foreach (var t in _tiles)
            {
                if (!t.Pool)
                    ScreenAsk.Stop(_folder, t.Name);
                t.Picture?.Dispose();
            }
        };
    }

    /// <summary>Asks for the pictures looked at, takes the ones that came.</summary>
    internal void Look()
    {
        var bots = _bots();
        if (_only != null && bots.Count > 0 && bots.All(b => b.Name != _only))
            _only = null;
        var wanted = bots.Where(b => _only == null || b.Name == _only).ToList();
        foreach (var gone in _tiles.Where(t => wanted.All(w => w.Name != t.Name)).ToList())
        {
            _tiles.Remove(gone);
            gone.Picture?.Dispose();
        }
        bool due = DateTime.UtcNow - _askedAt > TimeSpan.FromSeconds(2);
        if (due)
            _askedAt = DateTime.UtcNow;
        foreach (var (name, pool, now) in wanted)
        {
            var tile = _tiles.FirstOrDefault(t => t.Name == name);
            bool fresh = tile == null;
            if (tile == null)
                _tiles.Add(tile = new Tile { Name = name, AskedUtc = DateTime.UtcNow });
            fresh |= tile.Pool != pool;
            (tile.Pool, tile.Now) = (pool, now);
            if (!pool && (due || fresh))
                ScreenAsk.Ask(_folder, name);
            else if (pool && fresh)
                AskAgain(tile);
            Take(tile);
        }
        _tiles.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        Text = _only is { } one ? $"{one} · ekran" : "Botların ekranı";
        _canvas.Invalidate();
    }

    private void AskAgain(Tile tile)
    {
        tile.AskedUtc = DateTime.UtcNow;
        ScreenAsk.AskPool(_folder, tile.Name);
    }

    private void Take(Tile tile)
    {
        var file = new FileInfo(tile.Pool ? ScreenAsk.PoolShot(_root, tile.Name) : ScreenAsk.LocalShot(_folder, tile.Name));
        if (!file.Exists || file.LastWriteTimeUtc == tile.CameUtc)
            return;
        try
        {
            using var from = new MemoryStream(File.ReadAllBytes(file.FullName));
            using var read = new Bitmap(from);
            var picture = new Bitmap(read);
            tile.Picture?.Dispose();
            (tile.Picture, tile.CameUtc) = (picture, file.LastWriteTimeUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { } // being written: the next look
    }

    private void Press(Point at)
    {
        if (_tiles.FirstOrDefault(t => t.Box.Contains(at)) is not { } tile)
            return;
        if (tile.Again.Contains(at))
            AskAgain(tile);
        else if (tile.Save.Contains(at))
            SaveAs(tile);
        else if (_bots().Count > 1)
        {
            _only = _only == null ? tile.Name : null;
            Look();
        }
        _canvas.Invalidate();
    }

    private void SaveAs(Tile tile)
    {
        using var ask = new SaveFileDialog { Filter = "Resim|*.png", FileName = $"{AllLogs.SafeName(tile.Name)}-{DateTime.Now:yyyy-MM-dd-HHmmss}.png" };
        using var picture = tile.Picture == null ? null : new Bitmap(tile.Picture); // the shown one is changed by the next
        if (picture == null || ask.ShowDialog(this) != DialogResult.OK)
            return;
        try { picture.Save(ask.FileName, System.Drawing.Imaging.ImageFormat.Png); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            Background.Quiet("Ekran resmi kaydedilemedi", ex);
            AskBox.Ask(this, "Ekran resmi", "Resim kaydedilemedi.", ex.Message, "Tamam", "Kapat");
        }
    }

    /// <summary>What stands over the picture: how old it is, or what is waited for.</summary>
    internal static (string Text, Tone Tone) State(bool pool, bool has, TimeSpan old, TimeSpan asked, bool waiting)
    {
        string Ago(TimeSpan t) => t.TotalSeconds < 90 ? $"{Math.Max(0, t.TotalSeconds):0} sn önce" : t.TotalMinutes < 90 ? $"{t.TotalMinutes:0} dk önce" : $"{t.TotalHours:0} saat önce";
        if (pool)
            return !waiting ? ($"havuzdan · {Ago(old)}", Tone.Blue)
                : asked.TotalMinutes < 8 ? ($"istendi, havuzdan 2-4 dakikada gelir ({asked.TotalMinutes:0} dk oldu)", Tone.Amber)
                : ("resim gelmedi; makinedeki PARDUS güncel ve açık mı?", Tone.Red);
        return has && old.TotalSeconds < 6 ? ("canlı", Tone.Green)
            : has && old < asked ? ($"son resim {Ago(old)}", Tone.Amber)
            : asked.TotalSeconds < 25 ? ("ekran isteniyor…", Tone.Amber)
            : ("resim gelmedi; makinedeki PARDUS güncel mi?", Tone.Red);
    }

    private void Draw(Graphics g)
    {
        g.Clear(Theme.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float u = Font.Height / 15f, gap = 10 * u;
        int n = _tiles.Count;
        if (n == 0)
        {
            TextRenderer.DrawText(g, "Şu an açık bot yok.", Font, _canvas.ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        // The rows and columns that leave the pictures the biggest (a game picture is about 3:2).
        float W = _canvas.Width - gap, H = _canvas.Height - gap, best = 0, bar = 34 * u;
        int across = 1;
        for (int c = 1; c <= n; c++)
        {
            int rows = (n + c - 1) / c;
            float size = Math.Min(W / c - gap, (H / rows - gap - bar) * 1.5f);
            if (size > best)
                (best, across) = (size, c);
        }
        int down = (n + across - 1) / across;
        using var name = new Font("Segoe UI Semibold", 10.5f);
        using var small = new Font("Segoe UI", 8.25f);
        for (int i = 0; i < n; i++)
        {
            var t = _tiles[i];
            int row = i / across, inRow = row == down - 1 ? n - row * across : across;
            t.Box = new RectangleF(gap + W * (i % across) / inRow, gap + H * row / down, W / inRow - gap, H / down - gap);
            using (var path = Theme.RoundRect(t.Box, 9 * u))
                Fx.Surface(g, path, t.Box, Theme.Surface);
            var head = new RectangleF(t.Box.X + 12 * u, t.Box.Y, t.Box.Width - 24 * u, bar);
            // Buttons at the right: keep the picture; through the pool: another one.
            float right = head.Right;
            t.Save = t.Again = RectangleF.Empty;
            if (t.Picture != null)
                t.Save = Push(g, ref right, head, "Kaydet", "save", small, u);
            var asked = DateTime.UtcNow - t.AskedUtc;
            bool waiting = t.Pool && t.CameUtc < t.AskedUtc;
            if (t.Pool && (!waiting || asked.TotalMinutes > 8))
                t.Again = Push(g, ref right, head, "Yenisini iste", "refresh", small, u);
            int nw = TextRenderer.MeasureText(t.Name, name, Size.Empty, TextFormatFlags.NoPadding).Width + 4;
            const TextFormatFlags Mid = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, t.Name, name, new Rectangle((int)head.X, (int)head.Y, nw, (int)bar), Theme.Text, Mid);
            var (state, tone) = State(t.Pool, t.Picture != null, DateTime.UtcNow - t.CameUtc, asked, waiting);
            float dx = head.X + nw + 9 * u;
            using (var dot = new SolidBrush(Tones.Of(tone)))
                g.FillEllipse(dot, dx, head.Y + bar / 2 - 3.5f * u, 7 * u, 7 * u);
            dx += 12 * u;
            string more = _only != null && t.Now.Length > 0 && state.Length < 30 ? state + "   ·   " + t.Now : state;
            TextRenderer.DrawText(g, more, small, new Rectangle((int)dx, (int)head.Y, (int)Math.Max(0, right - dx - 6 * u), (int)bar), tone == Tone.Green ? Theme.Green : Theme.Muted, Mid);
            var room = new RectangleF(t.Box.X + 6 * u, t.Box.Y + bar, t.Box.Width - 12 * u, t.Box.Height - bar - 6 * u);
            using (var back = new SolidBrush(Theme.Inset))
                g.FillRectangle(back, room);
            if (t.Picture is not { } picture)
            {
                Icons.Draw(g, "screen", new RectangleF(room.X + room.Width / 2 - 24 * u, room.Y + room.Height / 2 - 24 * u, 48 * u, 48 * u), Theme.BorderStrong, 1.4f);
                continue;
            }
            float k = Math.Min(room.Width / picture.Width, room.Height / picture.Height);
            var to = new RectangleF(room.X + (room.Width - picture.Width * k) / 2, room.Y + (room.Height - picture.Height * k) / 2, picture.Width * k, picture.Height * k);
            g.InterpolationMode = k < 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.HighQualityBilinear;
            g.DrawImage(picture, to);
        }
    }

    private static RectangleF Push(Graphics g, ref float right, RectangleF head, string text, string icon, Font font, float u)
    {
        float w = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding).Width + 34 * u, h = 24 * u;
        var box = new RectangleF(right - w, head.Y + (head.Height - h) / 2, w, h);
        right = box.X - 6 * u;
        using (var path = Theme.RoundRect(box, h / 2))
            Fx.Surface(g, path, box, Theme.Secondary);
        Icons.Draw(g, icon, new RectangleF(box.X + 9 * u, box.Y + 6 * u, 12 * u, 12 * u), Theme.GoldLight, 2.2f);
        TextRenderer.DrawText(g, text, font, new Rectangle((int)(box.X + 25 * u), (int)box.Y, (int)w, (int)h), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        return box;
    }
}
