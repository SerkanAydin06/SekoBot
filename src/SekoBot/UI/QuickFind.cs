using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

namespace SekoBot.UI;

/// <summary>
/// The quick search (Ctrl+K, 2026-12-24): a few letters typed find any setting, page, window or thing to do, and Enter goes
/// there. The logic is here, apart from its window.
/// </summary>
internal static class QuickFind
{
    /// <param name="Sub">Where it is, or what it does.</param>
    /// <param name="Kind">The tag at the right ("Ayar", "Pencere"…).</param>
    /// <param name="Words">More words it is found by.</param>
    /// <param name="First">Shown before anything is typed.</param>
    internal sealed record Entry(string Title, string Sub, string Icon, string Kind, Action Run, string Words = "", bool First = false)
    {
        internal string TitlePlain { get; } = Plain(Title);
        internal string AllPlain { get; } = Plain(Title + " " + Sub + " " + Words);
    }

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Small letters without the Turkish signs ("İKSİR" and "iksir", "şimdi" and "simdi" are the same), single spaces.</summary>
    internal static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (char c in text.ToLower(Tr))
        {
            char to = c switch { 'ı' => 'i', 'ş' => 's', 'ç' => 'c', 'ğ' => 'g', 'ö' => 'o', 'ü' => 'u', 'â' => 'a', 'î' => 'i', _ => c };
            if (char.IsLetterOrDigit(to))
                plain.Append(to);
            else if (plain.Length > 0 && plain[^1] != ' ')
                plain.Append(' ');
        }
        return plain.ToString().Trim();
    }

    /// <summary>The entries that hold every typed word, the best first; nothing typed: the ones shown first.</summary>
    internal static List<Entry> Find(IEnumerable<Entry> all, string query, int most = 40)
    {
        string plain = Plain(query);
        if (plain.Length == 0)
            return [.. all.Where(e => e.First).Take(most)];
        string[] words = plain.Split(' ');
        return [.. all.Select((e, i) => (e, i, score: Score(e, plain, words))).Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.i).Take(most).Select(x => x.e)];
    }

    private static int Score(Entry entry, string query, string[] words)
    {
        if (entry.TitlePlain == query) return 1000;
        if (entry.TitlePlain.StartsWith(query, StringComparison.Ordinal)) return 900;
        int score = 0;
        string[] title = entry.TitlePlain.Split(' '), rest = entry.AllPlain.Split(' ');
        foreach (var word in words)
        {
            int one = title.Any(t => t.StartsWith(word, StringComparison.Ordinal)) ? 100
                : rest.Any(t => t.StartsWith(word, StringComparison.Ordinal)) ? 50
                : word.Length >= 3 && entry.AllPlain.Contains(word, StringComparison.Ordinal) ? 30
                : word.Length >= 4 && title.Any(t => Near(t, word)) ? 20
                : word.Length >= 4 && rest.Any(t => Near(t, word)) ? 8 : 0;
            if (one == 0)
                return 0;
            score += one;
        }
        return score / words.Length;
    }

    /// <summary>The word's beginning is the typed one with a single slip (a letter wrong, missing, too many or two swapped).</summary>
    internal static bool Near(string word, string typed)
    {
        for (int length = typed.Length - 1; length <= typed.Length + 1; length++)
            if (length <= word.Length && OneSlip(word.AsSpan(0, length), typed))
                return true;
        return false;
    }

    private static bool OneSlip(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        if (i == a.Length || i == b.Length)
            return Math.Abs(a.Length - b.Length) <= 1;
        if (a.Length == b.Length)
            return a[(i + 1)..].SequenceEqual(b[(i + 1)..])
                || i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a[(i + 2)..].SequenceEqual(b[(i + 2)..]);
        return a.Length > b.Length ? a[(i + 1)..].SequenceEqual(b[i..]) : a[i..].SequenceEqual(b[(i + 1)..]);
    }
}

/// <summary>The quick search's window: a box to type in, under it what was found (↑ ↓ Enter, or the mouse).</summary>
internal sealed class QuickFindForm : Form
{
    private readonly Func<string, IEnumerable<QuickFind.Entry>> _entries;
    private readonly TextBox _box = new()
    {
        BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Text, Font = new Font("Segoe UI", 13f),
    };
    private readonly ProTable _list;
    private List<QuickFind.Entry> _found = [];
    private bool _closing;
    private float K => DeviceDpi / 96f;

    public QuickFindForm(Func<string, IEnumerable<QuickFind.Entry>> entries)
    {
        _entries = entries;
        Text = "PARDUS · Ara";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = Theme.Surface;
        AutoScaleMode = AutoScaleMode.None;
        _list = new ProTable
        {
            Header = false, RowUnits = 46, TabStop = false, Font = new Font("Segoe UI", 9.5f),
            EmptyIcon = "search", EmptyTitle = "Bulunamadı", EmptyText = "Başka bir kelime dene: \"iksir\", \"mola\", \"telegram\"…",
            Cell = DrawCell,
        };
        _list.SetColumns(new("", 46), new("", 300, Flex: true), new("", 96, Right: true));
        _list.Picked += _ => _box.Focus();
        _list.MouseClick += (_, _) => { if (_list.Over.Row is >= 0 and var row) Go(row); };
        Controls.Add(_box);
        Controls.Add(_list);
        _box.TextChanged += (_, _) => Search();
        // The hint stays while the box has the keyboard (PlaceholderText goes away then, and here it always has it).
        _box.HandleCreated += (_, _) =>
        {
            const uint setCueBanner = 0x1501;
            nint hint = System.Runtime.InteropServices.Marshal.StringToHGlobalUni("Ayar, sayfa, pencere, eşya ya da yapılacak iş ara…");
            Native.Win32.SendMessage(_box.Handle, setCueBanner, 1, hint);
            System.Runtime.InteropServices.Marshal.FreeHGlobal(hint);
        };
        Deactivate += (_, _) => Shut();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ClassStyle |= 0x00020000; // a shadow under it
            return p;
        }
    }

    /// <summary>Over the window's upper part, in the middle.</summary>
    public void ShowOver(Form owner)
    {
        float k = owner.DeviceDpi / 96f;
        int w = Math.Min((int)(640 * k), owner.Width - (int)(40 * k)), h = Math.Min((int)(486 * k), Math.Max((int)(260 * k), owner.Height - (int)(120 * k)));
        Bounds = new Rectangle(owner.Left + (owner.Width - w) / 2, owner.Top + (int)(70 * k), w, h);
        Search();
        Show(owner);
        _box.Focus();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_list == null)
            return;
        int head = (int)(56 * K), foot = (int)(30 * K);
        _box.Bounds = new Rectangle((int)(52 * K), (head - _box.PreferredHeight) / 2, Width - (int)(110 * K), _box.PreferredHeight);
        _list.Bounds = new Rectangle((int)(6 * K), head + (int)(6 * K), Width - (int)(12 * K), Height - head - foot - (int)(8 * K));
    }

    private void Search()
    {
        _found = QuickFind.Find(_entries(_box.Text), _box.Text);
        _list.SetCount(_found.Count, _found.Count > 0 ? 0 : -1, toTop: true);
    }

    private void Shut()
    {
        if (_closing)
            return;
        _closing = true;
        Close();
    }

    private void Go(int row)
    {
        if (row < 0 || row >= _found.Count || _closing)
            return;
        var entry = _found[row];
        var owner = Owner;
        Shut();
        // Once this window is gone: what opens next comes in front.
        if (owner is { IsDisposed: false })
            owner.BeginInvoke(() => Background.Step("Hızlı arama", entry.Run));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape or (Keys.Control | Keys.K):
                Shut();
                return true;
            case Keys.Enter:
                Go(_list.Selected);
                return true;
            case Keys.Down or Keys.Up or Keys.PageDown or Keys.PageUp when _found.Count > 0:
                int step = keyData switch { Keys.Down => 1, Keys.Up => -1, Keys.PageDown => 6, _ => -6 };
                int to = _list.Selected + step;
                _list.Choose(Math.Abs(step) == 1 ? (to + _found.Count) % _found.Count : Math.Clamp(to, 0, _found.Count - 1));
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void DrawCell(Graphics g, int row, int column, Rectangle r)
    {
        if (row >= _found.Count)
            return;
        var e = _found[row];
        bool chosen = row == _list.Selected;
        using var small = new Font("Segoe UI", 8.25f);
        switch (column)
        {
            case 0:
                float d = 28 * K;
                var box = new RectangleF(r.X + 6 * K, r.Y + (r.Height - d) / 2, d, d);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Theme.RoundRect(box, 7 * K))
                using (var fill = new SolidBrush(chosen ? Tones.Soft(Theme.Gold, 46) : Color.FromArgb(255, Theme.Secondary)))
                    g.FillPath(fill, path);
                Icons.Draw(g, e.Icon, RectangleF.Inflate(box, -6 * K, -6 * K), chosen ? Theme.GoldLight : Theme.Muted, 1.6f * K);
                break;
            case 1:
                using (var bold = new Font("Segoe UI", 10f, FontStyle.Bold))
                    Cells.Two(g, r, e.Title, bold, chosen ? Theme.GoldLight : Theme.Text, e.Sub, small, Theme.Muted);
                break;
            default:
                Cells.Line(g, e.Kind, small, r, Theme.Faint, right: true);
                break;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int head = (int)(56 * K), foot = (int)(30 * K);
        Icons.Draw(g, "search", new RectangleF(20 * K, (head - 20 * K) / 2, 20 * K, 20 * K), Theme.GoldLight, 1.9f * K);
        using var line = new Pen(Theme.Border);
        g.DrawLine(line, 0, head, Width, head);
        g.DrawLine(line, 0, Height - foot, Width, Height - foot);
        using var small = new Font("Segoe UI", 8.25f);
        TextRenderer.DrawText(g, "Esc", small, new Rectangle(Width - (int)(56 * K), 0, (int)(40 * K), head), Theme.Faint, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, "↑ ↓  gez      Enter  aç      Esc  kapat", small, new Rectangle((int)(18 * K), Height - foot, Width, foot), Theme.Faint, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        using var edge = new Pen(Tones.Soft(Theme.Gold, 110));
        g.SmoothingMode = SmoothingMode.None;
        g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
    }
}
