using System.Runtime.CompilerServices;

namespace SekoBot.UI;

/// <summary>
/// The lists' columns fixed (the user: "kullanıcı büyütüp küçültmemeli, oralar sabit olmalı"): each keeps its share of the
/// list's width as it was laid out, together exactly as wide as the list (no blank header to the right, no sideways
/// scroll bar); a column's edge can't be dragged or double-clicked wider, and the header shows no resize cursor.
/// </summary>
internal static class FixedColumns
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hwnd, int index);

    private sealed class State
    {
        public int[] Design = [];
        public bool Fitting, Posted;
        public Header? Header;
    }

    private static readonly ConditionalWeakTable<ListView, State> States = new();

    public static void Lock(ListView list)
    {
        if (list.View != View.Details || list.Columns.Count == 0 || States.TryGetValue(list, out _))
            return;
        var state = new State();
        States.Add(list, state);
        list.ColumnWidthChanging += (_, e) =>
        {
            if (state.Fitting)
                return;
            e.Cancel = true;
            e.NewWidth = list.Columns[e.ColumnIndex].Width;
        };
        // Once now and once after the list's own handling of the new size (it showed a sideways scroll bar for the old,
        // wider columns, and kept it).
        list.ClientSizeChanged += (_, _) =>
        {
            Fit(list, state);
            if (list.IsHandleCreated && !state.Posted)
            {
                state.Posted = true;
                list.BeginInvoke(() => { state.Posted = false; Fit(list, state, force: true); });
            }
        };
        list.HandleCreated += (_, _) => { Attach(list, state); Fit(list, state); };
        list.HandleDestroyed += (_, _) => { state.Header?.ReleaseHandle(); state.Header = null; };
        if (list.IsHandleCreated)
            Attach(list, state);
        Fit(list, state);
    }

    /// <summary>
    /// The columns' widths as shares of <paramref name="room"/>, none narrower than its <paramref name="least"/> (its
    /// caption: "Adet" was cut to "A…" in a small window) while the wide ones can give; the last one takes what rounding left.
    /// </summary>
    internal static int[] Shares(IReadOnlyList<int> design, int room, IReadOnlyList<int>? least = null)
    {
        int n = design.Count;
        var widths = new double[n];
        long total = design.Sum(w => (long)Math.Max(1, w));
        for (int i = 0; i < n; i++)
            widths[i] = Math.Max(1, design[i]) * (double)room / total;
        if (least != null)
        {
            for (int i = 0; i < n; i++)
                widths[i] = Math.Max(widths[i], Math.Min(least[i], design[i]));
            double over = widths.Sum() - room, give = 0;
            for (int i = 0; i < n; i++)
                give += Math.Max(0, widths[i] - Math.Min(least[i], design[i]));
            if (over > 0 && give > 0)
                for (int i = 0; i < n; i++)
                    widths[i] -= over * Math.Max(0, widths[i] - Math.Min(least[i], design[i])) / give;
        }
        var result = new int[n];
        int used = 0;
        for (int i = 0; i < n - 1; i++)
            used += result[i] = Math.Max(1, (int)widths[i]);
        if (n > 0)
            result[^1] = Math.Max(1, room - used);
        return result;
    }

    private static void Fit(ListView list, State state, bool force = false)
    {
        if (list.Columns.Count == 0 || list.ClientSize.Width <= 0)
            return;
        if (state.Design.Length != list.Columns.Count)
            state.Design = [.. list.Columns.Cast<ColumnHeader>().Select(c => Math.Max(1, c.Width))];
        var least = list.Columns.Cast<ColumnHeader>().Select(c => TextRenderer.MeasureText(c.Text, list.Font).Width + 14).ToArray();
        var widths = Shares(state.Design, list.ClientSize.Width, least);
        state.Fitting = true;
        try
        {
            for (int i = 0; i < widths.Length; i++)
                if (list.Columns[i].Width != widths[i])
                    list.Columns[i].Width = widths[i];
            // The sideways bar left from the old, wider columns: a change the list sees makes it measure its bars again.
            if (force && widths.Length > 0 && list.IsHandleCreated && (GetWindowLong(list.Handle, -16) & 0x00100000) != 0)
            {
                list.Columns[^1].Width = widths[^1] - 1;
                list.Columns[^1].Width = widths[^1];
            }
        }
        finally { state.Fitting = false; }
    }

    private static void Attach(ListView list, State state)
    {
        if (state.Header != null)
            return;
        nint header = Native.Win32.SendMessage(list.Handle, 0x101F /* LVM_GETHEADER */, 0, 0);
        if (header == 0)
            return;
        Theme.DarkHeader(header);
        state.Header = new Header();
        state.Header.AssignHandle(header);
    }

    /// <summary>The header: the plain arrow over the columns' edges, a double click there does nothing.</summary>
    private sealed class Header : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            const int SetCursor = 0x20, DoubleClick = 0x203;
            if (m.Msg == SetCursor)
            {
                Cursor.Current = Cursors.Default;
                m.Result = 1;
                return;
            }
            if (m.Msg == DoubleClick)
                return;
            base.WndProc(ref m);
        }
    }
}
