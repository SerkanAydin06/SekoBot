using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// A small table drawn by hand (the panel's "BU TUR EŞYALAR"): a header, the first column takes the room left, the
/// number columns as wide as their widest text. Nothing to drag (the user: "orası sabit, küçültüp büyütme çubuğu
/// gereksiz"); scrolls with the wheel when the rows don't fit, a thin bar on the right shows where.
/// </summary>
internal sealed class ItemTable : Drawn
{
    public sealed record Row(string[] Cells, bool Faded = false);

    private string[] _columns = [];
    private IReadOnlyList<Row> _rows = [];
    private int _first;

    public void SetColumns(params string[] columns)
    {
        _columns = columns;
        Invalidate();
    }

    public void SetRows(IReadOnlyList<Row> rows)
    {
        _rows = rows;
        _first = Math.Clamp(_first, 0, Math.Max(0, rows.Count - Fit));
        Invalidate();
    }

    private int RowH => (int)Math.Ceiling(Font.Height * 1.8f);
    private int HeadH => (int)Math.Ceiling(Font.Height * 1.7f);
    private int Fit => Math.Max(1, (Height - HeadH) / RowH);

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (RowAt(e.Y) is >= 0 and var row)
            ItemCard.Open(_rows[row].Cells[0]);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = RowAt(e.Y) >= 0 ? Cursors.Hand : Cursors.Default;
    }

    private int RowAt(int y) => y > HeadH && _first + (y - HeadH - 1) / RowH is var row && row < _rows.Count && y < HeadH + 1 + Fit * RowH ? row : -1;

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int most = Math.Max(0, _rows.Count - Fit);
        int next = Math.Clamp(_first - Math.Sign(e.Delta) * 2, 0, most);
        if (next != _first)
        {
            _first = next;
            Invalidate();
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _first = Math.Clamp(_first, 0, Math.Max(0, _rows.Count - Fit));
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Focus(); // the wheel comes to the control with the focus
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var box = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        float r = 6 * U;
        using (var path = Theme.RoundRect(box, r))
        {
            using var fill = new SolidBrush(Theme.Inset);
            g.FillPath(fill, path);
        }
        if (_columns.Length == 0)
            return;
        using var head = Sized(0.92f, FontStyle.Bold);
        bool bar = _rows.Count > Fit;
        int pad = (int)(10 * U), barW = bar ? (int)(6 * U) : 0;
        int inner = Width - 2 * pad - barW;
        // The number columns: as wide as their header or their widest number, the name gets the rest.
        var widths = new int[_columns.Length];
        for (int c = 1; c < _columns.Length; c++)
        {
            int w = TextRenderer.MeasureText(g, _columns[c], head, Size.Empty, TextFormatFlags.NoPadding).Width;
            foreach (var row in _rows)
                if (c < row.Cells.Length)
                    w = Math.Max(w, TextRenderer.MeasureText(g, row.Cells[c], Font, Size.Empty, TextFormatFlags.NoPadding).Width);
            widths[c] = w + (int)(14 * U);
        }
        widths[0] = Math.Max((int)(40 * U), inner - widths.Skip(1).Sum());
        var xs = new int[_columns.Length];
        xs[0] = pad;
        for (int c = 1; c < _columns.Length; c++)
            xs[c] = xs[c - 1] + widths[c - 1];
        // The header: a strip, its captions where their numbers are.
        var strip = new Rectangle(1, 1, Width - 2, HeadH);
        using (var path = Theme.RoundRect(new RectangleF(strip.X, strip.Y, strip.Width, strip.Height + r), r))
        using (var fill = new SolidBrush(Theme.Surface))
        {
            var clip = g.Clip;
            g.SetClip(strip);
            g.FillPath(fill, path);
            g.Clip = clip;
        }
        using (var line = new Pen(Theme.Border))
            g.DrawLine(line, 1, HeadH, Width - 2, HeadH);
        for (int c = 0; c < _columns.Length; c++)
            TextRenderer.DrawText(g, _columns[c], head, new Rectangle(xs[c], 0, widths[c], HeadH), Theme.Muted, c == 0 ? LeftMid : RightMid);
        if (_rows.Count == 0)
            return;
        int y = HeadH + 1;
        for (int i = _first; i < _rows.Count && y + RowH <= Height; i++, y += RowH)
        {
            var row = _rows[i];
            if ((i - _first) % 2 == 1)
                using (var odd = new SolidBrush(Color.FromArgb(10, 255, 255, 255)))
                    g.FillRectangle(odd, 2, y, Width - 4 - barW, RowH);
            var color = row.Faded ? Theme.Muted : Theme.Text;
            for (int c = 0; c < _columns.Length && c < row.Cells.Length; c++)
            {
                // The item's picture in front of its name.
                int art = c == 0 ? RowH : 0;
                if (c == 0)
                    Cells.Small(g, new RectangleF(xs[0] - 3 * U, y + 2 * U, RowH - 4 * U, RowH - 4 * U), row.Cells[0]);
                TextRenderer.DrawText(g, row.Cells[c], Font, new Rectangle(xs[c] + art, y, widths[c] - art, RowH), color, c == 0 ? LeftMid : RightMid);
            }
        }
        if (bar)
        {
            // Where the rows shown are among all.
            float track = Height - HeadH - 8 * U, top = HeadH + 4 * U;
            float h = Math.Max(16 * U, track * Fit / _rows.Count);
            float at = top + (track - h) * _first / Math.Max(1, _rows.Count - Fit);
            using var thumb = Theme.RoundRect(new RectangleF(Width - pad / 2f - barW / 2f, at, 4 * U, h), 2 * U);
            using var fill = new SolidBrush(Theme.BorderStrong);
            g.FillPath(fill, thumb);
        }
    }
}
