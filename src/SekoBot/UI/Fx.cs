using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// The shared look of the drawn controls: raised surfaces (a soft light from above, a lit top edge), the gold
/// accent, colour blends, and the small animations (a hover fading in, a switch sliding).
/// </summary>
internal static class Fx
{
    /// <summary>A colour between <paramref name="a"/> (t = 0) and <paramref name="b"/> (t = 1).</summary>
    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    /// <summary>A shade lighter (amount 0..1 toward white).</summary>
    public static Color Lift(Color c, float amount) => Mix(c, Color.FromArgb(c.A, 255, 255, 255), amount);

    /// <summary>
    /// A raised surface: filled with a light falling from above, its edge lit at the top and fading toward the
    /// bottom (glass-like); <paramref name="accent"/> tints the top edge (gold: the chosen or main part).
    /// </summary>
    public static void Surface(Graphics g, GraphicsPath path, RectangleF r, Color fill, Color? accent = null, float lift = 0.035f)
    {
        var bounds = new RectangleF(r.X, r.Y - 1, Math.Max(1, r.Width), Math.Max(2, r.Height + 2));
        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);
        // The light only along the top (the parts inside keep the card's own colour: no step where a page starts).
        float band = Math.Max(4f, Math.Min(r.Height * 0.6f, 46f));
        var top = new RectangleF(r.X, r.Y, r.Width, band);
        var clip = g.Clip;
        g.SetClip(path, CombineMode.Intersect);
        using (var light = new LinearGradientBrush(new RectangleF(top.X, top.Y - 1, top.Width, top.Height + 2),
                   Color.FromArgb((int)(255 * lift * 2.2f), 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
            g.FillRectangle(light, top);
        g.Clip = clip;
        var rim = accent is { } a ? Color.FromArgb(120, a) : Color.FromArgb(255, 46, 56, 76);
        var bottom = accent is { } b ? Color.FromArgb(40, b) : Theme.Border;
        using var edge = new LinearGradientBrush(bounds, rim, bottom, 90f);
        using var pen = new Pen(edge, 1f);
        g.DrawPath(pen, path);
    }

    /// <summary>
    /// What is behind a drawn control: on a card its own shaded surface (so no flat box shows round a button or a
    /// text), elsewhere its parent's colour.
    /// </summary>
    public static void Behind(Graphics g, Control c)
    {
        if (c.Parent is Card card)
        {
            var state = g.Save();
            g.TranslateTransform(-c.Left, -c.Top);
            card.DrawSurface(g, caption: false);
            g.Restore(state);
            return;
        }
        g.Clear(c.Parent?.BackColor ?? Theme.Background);
    }

    /// <summary>
    /// The finishing touches on a window, once its controls are made: the texts on the cards see-through (they were
    /// boxes of the card's flat colour on its shaded surface), the lists to choose from dark (they were white), the
    /// title bar dark.
    /// </summary>
    public static void Polish(Control root)
    {
        if (root is Form { FormBorderStyle: not FormBorderStyle.None } form)
        {
            void Dark() { try { int on = 1; Native.Win32.DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int)); } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { } }
            if (form.IsHandleCreated)
                Dark();
            else
                form.HandleCreated += (_, _) => Dark();
        }
        Walk(root);

        static void Walk(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Label && c.Parent is Card card && c.BackColor.ToArgb() == card.BackColor.ToArgb())
                    c.BackColor = Color.Transparent;
                if (c is ComboBox box)
                    DarkList(box);
                // Lists and tables: their columns fixed, fitted to them (nothing the user has to drag wider).
                if (c is ListView list)
                {
                    DarkLists.View(list);
                    FixedColumns.Lock(list);
                }
                if (c is DataGridView grid)
                {
                    DarkLists.Grid(grid);
                    grid.AllowUserToResizeColumns = false;
                    grid.AllowUserToResizeRows = false;
                    grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                    grid.RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing;
                }
                if (c is NumericUpDown spin)
                    DarkArrows(spin);
                if (c is NumericUpDown number && number.BackColor.ToArgb() == SystemColors.Window.ToArgb())
                {
                    number.BackColor = Theme.Inset;
                    number.ForeColor = Theme.Text;
                    number.BorderStyle = BorderStyle.FixedSingle;
                }
                if (c.HasChildren)
                    Walk(c);
            }
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NumericUpDown, object> Spins = [];

    /// <summary>A number box's up and down buttons in the dark look (Windows draws them light grey): thin arrows, gold
    /// under the mouse.</summary>
    public static void DarkArrows(NumericUpDown number)
    {
        if (number.Controls.Count == 0 || Spins.TryGetValue(number, out _))
            return;
        Spins.Add(number, new object());
        var buttons = number.Controls[0];
        void Again(object? sender, EventArgs e) => buttons.Invalidate();
        buttons.MouseMove += Again;
        buttons.MouseLeave += Again;
        number.EnabledChanged += Again;
        // Raised after Windows' own drawing: painted over it.
        buttons.Paint += (_, e) =>
        {
            var g = e.Graphics;
            int w = buttons.Width, h = buttons.Height, half = h / 2;
            var mouse = buttons.IsHandleCreated && number.Enabled ? buttons.PointToClient(Control.MousePosition) : new Point(-1, -1);
            using (var back = new SolidBrush(number.BackColor))
                g.FillRectangle(back, 0, 0, w, h);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < 2; i++)
            {
                var part = new Rectangle(0, i == 0 ? 0 : half, w, i == 0 ? half : h - half);
                bool over = part.Contains(mouse);
                if (over)
                {
                    using var lit = new SolidBrush(Mix(number.BackColor, Theme.Gold, Control.MouseButtons == MouseButtons.Left ? 0.38f : 0.2f));
                    using var path = Theme.RoundRect(new RectangleF(part.X + 0.5f, part.Y + 0.5f, part.Width - 1.5f, part.Height - 1f), 3);
                    g.FillPath(lit, path);
                }
                float x = part.X + part.Width / 2f - 0.5f, y = part.Y + part.Height / 2f, size = Math.Max(2.5f, Math.Min(part.Width, part.Height) * 0.27f);
                float tip = i == 0 ? -size / 2 : size / 2;
                using var pen = new Pen(!number.Enabled ? Theme.Faint : over ? Theme.GoldLight : Theme.Muted, Math.Max(1.3f, size * 0.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pen, [new PointF(x - size, y - tip), new PointF(x, y + tip), new PointF(x + size, y - tip)]);
            }
        };
        buttons.Invalidate();
    }

    /// <summary>A list to choose from in the dark look: a flat dark box, the chosen line gold.</summary>
    public static void DarkList(ComboBox box)
    {
        if (box.DrawMode != DrawMode.Normal)
            return;
        box.FlatStyle = FlatStyle.Flat;
        box.BackColor = Theme.Inset;
        box.ForeColor = Theme.Text;
        box.DrawMode = DrawMode.OwnerDrawFixed;
        box.DrawItem += (_, e) =>
        {
            bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool chosen = !edit && (e.State & DrawItemState.Selected) != 0;
            using (var back = new SolidBrush(chosen ? Mix(Theme.Inset, Theme.Gold, 0.24f) : Theme.Inset))
                e.Graphics.FillRectangle(back, e.Bounds);
            if (e.Index < 0 || e.Index >= box.Items.Count)
                return;
            var text = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), box.Font, text,
                !box.Enabled ? Theme.Faint : chosen ? Theme.GoldLight : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        };
        Theme.DarkScrollBars(box);
        if (box.IsHandleCreated)
            Skins.AddOrUpdate(box, new ListSkin(box));
        else
            box.HandleCreated += (_, _) => Skins.AddOrUpdate(box, new ListSkin(box));
    }

    /// <summary>Each list's painter, kept as long as its list.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ComboBox, ListSkin> Skins = [];

    /// <summary>
    /// Draws over a list box's own edge and arrow after Windows paints it (the flat ones keep a light square edge and
    /// a white arrow box): a rounded dark edge, gold under the mouse, a thin arrow.
    /// </summary>
    private sealed class ListSkin : NativeWindow
    {
        private const int WmPaint = 0x000F, WmMouseMove = 0x0200, WmMouseLeave = 0x02A3;
        private readonly ComboBox _box;
        private bool _over;

        public ListSkin(ComboBox box)
        {
            _box = box;
            AssignHandle(box.Handle);
            box.HandleDestroyed += (_, _) => ReleaseHandle();
            box.MouseEnter += (_, _) => { _over = true; box.Invalidate(); };
            box.MouseLeave += (_, _) => { _over = false; box.Invalidate(); };
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WmPaint)
                Paint();
            else if (m.Msg is WmMouseMove or WmMouseLeave)
                _box.Invalidate();
        }

        private void Paint()
        {
            if (_box.IsDisposed || _box.Width < 8)
                return;
            using var g = Graphics.FromHwnd(_box.Handle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = _box.Width, h = _box.Height;
            int arrowW = Math.Min(w / 3, SystemInformation.VerticalScrollBarWidth + 2);
            var arrow = new Rectangle(w - arrowW - 2, 2, arrowW, h - 4);
            // The arrow's part first, one row more at the top (Windows leaves a light line there); then the ring round
            // the edit part, outside it: the parent's colour, then the rounded edge.
            using (var fill = new SolidBrush(Theme.Inset))
                g.FillRectangle(fill, arrow.X, 0, arrow.Width + 1, h);
            using (var behind = new Pen(_box.Parent?.BackColor ?? Theme.Background, 3f))
                g.DrawRectangle(behind, 0, 0, w - 1, h - 1);
            var edge = new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f);
            using (var path = Theme.RoundRect(edge, Math.Min(6f, h * 0.22f)))
            using (var pen = new Pen(_over || _box.DroppedDown ? Color.FromArgb(170, Theme.Gold) : Theme.BorderStrong))
                g.DrawPath(pen, path);
            // The same arrow in a low and a tall box (it grew with the box, next to each other they looked like two kinds).
            float unit = _box.DeviceDpi / 96f, cx = arrow.X + arrow.Width / 2f, cy = h / 2f, a = 3.2f * unit;
            using var chevron = new Pen(_box.Enabled ? (_over ? Theme.GoldLight : Theme.Muted) : Theme.Faint, 1.4f * unit)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(chevron, [new PointF(cx - a, cy - a / 2), new PointF(cx, cy + a / 2), new PointF(cx + a, cy - a / 2)]);
        }
    }

    /// <summary>A short gold bar in front of a caption (the cards' titles).</summary>
    public static void CaptionMark(Graphics g, float x, float centerY, float height)
    {
        var bar = new RectangleF(x, centerY - height / 2, Math.Max(2.5f, height * 0.22f), height);
        using var path = Theme.RoundRect(bar, bar.Width / 2);
        using var fill = new LinearGradientBrush(new RectangleF(bar.X, bar.Y - 1, bar.Width, bar.Height + 2), Theme.GoldLight, Theme.Gold, 90f);
        g.FillPath(fill, path);
    }

    /// <summary>A soft light at the top of a shape (the gold buttons' shine).</summary>
    public static void Shine(Graphics g, GraphicsPath path, RectangleF r, int alpha)
    {
        var clip = g.Clip;
        g.SetClip(path, CombineMode.Intersect);
        var upper = new RectangleF(r.X, r.Y, r.Width, r.Height * 0.55f);
        using (var brush = new LinearGradientBrush(new RectangleF(upper.X, upper.Y - 1, upper.Width, upper.Height + 2),
                   Color.FromArgb(alpha, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
            g.FillRectangle(brush, upper);
        g.Clip = clip;
    }
}

/// <summary>
/// A value easing toward 0 or 1 (a hover lighting up, a switch sliding over): the control is drawn again on every
/// step until it gets there. One timer for all of them, stopped when nothing moves.
/// </summary>
internal sealed class Fader
{
    private static readonly List<Fader> Moving = [];
    private static System.Windows.Forms.Timer? _timer;
    private readonly Control _control;
    private readonly float _step;
    private float _target;

    public Fader(Control control, float seconds = 0.14f, bool on = false)
    {
        _control = control;
        _step = 0.016f / Math.Max(0.02f, seconds);
        Value = _target = on ? 1 : 0;
    }

    /// <summary>0..1, where it is now.</summary>
    public float Value { get; private set; }

    /// <summary>Eased (slow at both ends), for drawing.</summary>
    public float Eased => Value * Value * (3 - 2 * Value);

    /// <summary>Where it goes; set at once when the control isn't on the screen.</summary>
    public bool On
    {
        set
        {
            float target = value ? 1 : 0;
            if (Math.Abs(target - _target) < 0.001f && Math.Abs(Value - target) < 0.001f)
                return;
            _target = target;
            if (!_control.IsHandleCreated || !_control.Visible)
            {
                Value = target;
                return;
            }
            if (!Moving.Contains(this))
                Moving.Add(this);
            if (_timer == null)
            {
                _timer = new System.Windows.Forms.Timer { Interval = 16 };
                _timer.Tick += (_, _) => StepAll();
            }
            _timer.Start();
        }
    }

    private static void StepAll()
    {
        for (int i = Moving.Count - 1; i >= 0; i--)
        {
            var f = Moving[i];
            if (f._control.IsDisposed)
            {
                Moving.RemoveAt(i);
                continue;
            }
            f.Value = f.Value < f._target ? Math.Min(f._target, f.Value + f._step) : Math.Max(f._target, f.Value - f._step);
            f._control.Invalidate();
            if (Math.Abs(f.Value - f._target) < 0.001f)
                Moving.RemoveAt(i);
        }
        if (Moving.Count == 0)
            _timer?.Stop();
    }
}
