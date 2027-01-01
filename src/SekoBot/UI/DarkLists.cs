using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;

namespace SekoBot.UI;

/// <summary>
/// Windows' own lists and tables in PARDUS' look (they kept a white header, white scroll bars, white tick boxes and a blue
/// chosen line): the lists themselves stay, only what they draw is ours. Put on by <see cref="Fx.Polish"/>.
/// </summary>
internal static class DarkLists
{
    private const TextFormatFlags OneLine = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    private static readonly ConditionalWeakTable<Control, object> Done = [];

    /// <summary>The line chosen in a list.</summary>
    internal static Color Chosen => Fx.Mix(Theme.Inset, Theme.Gold, 0.2f);

    /// <summary>A tick box <paramref name="size"/> wide in the middle of <paramref name="room"/>'s height, from its left edge.</summary>
    public static void Tick(Graphics g, Rectangle room, float size, bool on)
    {
        var was = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var box = new RectangleF(room.X + 0.5f, room.Y + (room.Height - size) / 2f, size, size);
        using (var path = Theme.RoundRect(box, size * 0.24f))
        {
            using var fill = new SolidBrush(on ? Theme.Gold : Theme.Secondary);
            g.FillPath(fill, path);
            using var edge = new Pen(on ? Theme.GoldLight : Theme.Faint);
            g.DrawPath(edge, path);
        }
        if (on)
        {
            using var pen = new Pen(Theme.Inset, Math.Max(1.6f, size * 0.14f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, [new PointF(box.X + size * 0.24f, box.Y + size * 0.52f), new PointF(box.X + size * 0.43f, box.Y + size * 0.71f), new PointF(box.X + size * 0.77f, box.Y + size * 0.31f)]);
        }
        g.SmoothingMode = was;
    }

    /// <summary>A list with columns that Windows draws by itself; one drawn by its page is left alone.</summary>
    public static void View(ListView list)
    {
        if (list.OwnerDraw || list.View != System.Windows.Forms.View.Details || Done.TryGetValue(list, out _))
            return;
        Done.Add(list, new object());
        list.OwnerDraw = true;
        list.BorderStyle = BorderStyle.None;
        // Windows takes a line's height from its pictures: none is shown, only room made.
        if (list.SmallImageList == null)
        {
            var room = new ImageList { ImageSize = new Size(1, (int)(list.Font.Height * 1.65f)) };
            list.SmallImageList = room;
            list.Disposed += (_, _) => room.Dispose();
        }
        Theme.DarkScrollBars(list);
        // Drawn aside first: the lines flickered under the mouse.
        void Smooth() => Native.Win32.SendMessage(list.Handle, 0x1036 /* LVM_SETEXTENDEDLISTVIEWSTYLE */, 0x10000, 0x10000);
        if (list.IsHandleCreated)
            Smooth();
        list.HandleCreated += (_, _) => Smooth();
        list.DrawColumnHeader += (_, e) =>
        {
            using (var back = new SolidBrush(Theme.Surface))
                e.Graphics.FillRectangle(back, e.Bounds);
            using (var line = new Pen(Theme.BorderStrong))
                e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text, list.Font, Rectangle.Inflate(e.Bounds, -6, 0), Theme.Muted, OneLine | Side(e.Header));
        };
        list.DrawItem += (_, _) => { }; // each of its cells below
        list.DrawSubItem += (_, e) =>
        {
            if (e.Item is not { } item || e.SubItem is not { } cell)
                return;
            var r = e.Bounds;
            if (e.ColumnIndex == 0 && list.Columns.Count > 0)
                r.Width = list.Columns[0].Width; // Windows gives the whole line for the first one
            using (var back = new SolidBrush(item.Selected ? Chosen : list.BackColor))
                e.Graphics.FillRectangle(back, r);
            using (var line = new Pen(Theme.Border))
                e.Graphics.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
            var text = Rectangle.Inflate(r, -6, 0);
            if (e.ColumnIndex == 0 && list.CheckBoxes)
            {
                float size = MathF.Round(list.Font.Height * 0.95f);
                Tick(e.Graphics, r with { X = r.X + 4 }, size, item.Checked);
                text = new Rectangle(r.X + (int)size + 12, r.Y, Math.Max(1, r.Width - (int)size - 16), r.Height);
            }
            TextRenderer.DrawText(e.Graphics, cell.Text, list.Font, text, item.Selected ? Theme.GoldLight : item.ForeColor, OneLine | Side(e.Header));
        };
        static TextFormatFlags Side(ColumnHeader? column) => column?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left;
    }

    /// <summary>A table: no white lines between its headers, its ticks and scroll bars ours.</summary>
    public static void Grid(DataGridView grid)
    {
        if (Done.TryGetValue(grid, out _))
            return;
        Done.Add(grid, new object());
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.DefaultCellStyle.SelectionBackColor = Chosen;
        grid.DefaultCellStyle.SelectionForeColor = Theme.GoldLight;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = grid.ColumnHeadersDefaultCellStyle.BackColor;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = grid.ColumnHeadersDefaultCellStyle.ForeColor;
        foreach (Control bar in grid.Controls)
            if (bar is ScrollBar)
                Theme.DarkScrollBars(bar);
        grid.CellPainting += (_, e) =>
        {
            if (e.Graphics is not { } g || e.RowIndex < 0 || e.ColumnIndex < 0 || grid.Columns[e.ColumnIndex] is not DataGridViewCheckBoxColumn)
                return;
            e.Paint(e.ClipBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground | DataGridViewPaintParts.Border);
            float size = MathF.Round(grid.Font.Height * 0.95f);
            Tick(g, e.CellBounds with { X = e.CellBounds.X + (int)((e.CellBounds.Width - size) / 2) }, size, e.FormattedValue is true);
            e.Handled = true;
        };
    }

    /// <summary>A plain list of names.</summary>
    public static void Names(ListBox list)
    {
        if (list.DrawMode != DrawMode.Normal)
            return;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.BorderStyle = BorderStyle.None;
        list.IntegralHeight = false;
        list.ItemHeight = (int)(list.Font.Height * 1.65f);
        Theme.DarkScrollBars(list);
        list.DrawItem += (_, e) =>
        {
            if (e.Index >= 0 && e.Index < list.Items.Count)
                Line(e, list, 8);
        };
    }

    internal static void Line(DrawItemEventArgs e, ListBox list, int from)
    {
        bool chosen = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(chosen ? Chosen : list.BackColor))
            e.Graphics.FillRectangle(back, e.Bounds);
        using (var line = new Pen(Theme.Border))
            e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        TextRenderer.DrawText(e.Graphics, list.GetItemText(list.Items[e.Index]), list.Font, e.Bounds with { X = e.Bounds.X + from, Width = Math.Max(1, e.Bounds.Width - from - 4) },
            chosen ? Theme.GoldLight : list.ForeColor, OneLine | TextFormatFlags.Left);
    }
}

/// <summary>A list of names to tick, in PARDUS' look.</summary>
internal sealed class TickList : CheckedListBox
{
    public TickList()
    {
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        BackColor = Theme.Inset;
        ForeColor = Theme.Text;
        Theme.DarkScrollBars(this);
    }

    public override int ItemHeight { get => (int)(Font.Height * 1.65f); set { } }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count)
            return;
        float size = MathF.Round(Font.Height * 0.95f);
        DarkLists.Line(e, this, (int)size + 14);
        DarkLists.Tick(e.Graphics, e.Bounds with { X = e.Bounds.X + 6 }, size, GetItemChecked(e.Index));
    }
}

/// <summary>One of several to choose, in PARDUS' look: a ring, gold and filled when chosen.</summary>
internal sealed class Radio : RadioButton
{
    public Radio()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Fx.Behind(g, this);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float size = MathF.Round(Font.Height * 0.95f), y = (Height - size) / 2f;
        using (var fill = new SolidBrush(Theme.Inset))
            g.FillEllipse(fill, 1, y, size, size);
        using (var ring = new Pen(!Enabled ? Theme.Border : Checked ? Theme.Gold : Theme.Faint, 1.4f))
            g.DrawEllipse(ring, 1, y, size, size);
        if (Checked)
            using (var dot = new SolidBrush(Enabled ? Theme.Gold : Theme.Faint))
                g.FillEllipse(dot, 1 + size * 0.27f, y + size * 0.27f, size * 0.46f, size * 0.46f);
        int from = (int)size + 9;
        TextRenderer.DrawText(g, Text, Font, new Rectangle(from, 0, Width - from, Height), !Enabled ? Theme.Faint : Checked || Focused ? Theme.Text : Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}
