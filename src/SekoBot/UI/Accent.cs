using System.Drawing.Drawing2D;
using System.Reflection;

namespace SekoBot.UI;

/// <summary>
/// The colour of what matters (buttons, the page chosen, captions, sliders): gold, or another the user picks. Every gold
/// of the program is written as gold and turned to the chosen colour by <see cref="Tint(int, int, int)"/>; the colours
/// that mean something (green good, amber warning, red trouble) stay.
/// </summary>
internal static class Accent
{
    /// <param name="Hue">Degrees; gold is <see cref="GoldHue"/>.</param>
    /// <param name="Saturation">Against gold's.</param>
    /// <param name="Value">Against gold's brightness.</param>
    internal sealed record Choice(string Name, float Hue, float Saturation, float Value);

    private const float GoldHue = 40;
    public static readonly Choice[] All =
    [
        new("Altın", GoldHue, 1, 1), new("Bakır", 18, 0.95f, 1), new("Gül", 340, 0.78f, 1.04f), new("Mor", 262, 0.68f, 1.08f),
        new("Safir", 214, 0.82f, 1.08f), new("Turkuaz", 178, 0.88f, 0.95f), new("Gümüş", 215, 0.16f, 0.98f),
    ];

    public static Choice Now { get; private set; } = All[0];

    public static Choice Named(string name) => All.FirstOrDefault(c => c.Name == name) ?? All[0];

    public static Color Tint(int r, int g, int b) => Tint(Color.FromArgb(r, g, b), Now);

    /// <summary>A gold in the colour chosen: as light against the others as it was.</summary>
    internal static Color Tint(Color gold, Choice to)
    {
        if (to.Hue == GoldHue)
            return gold;
        float max = Math.Max(gold.R, Math.Max(gold.G, gold.B)) / 255f, min = Math.Min(gold.R, Math.Min(gold.G, gold.B)) / 255f;
        float s = max <= 0 ? 0 : (max - min) / max;
        float h = (gold.GetHue() + to.Hue - GoldHue + 360) % 360, v = Math.Min(1, max * to.Value);
        s = Math.Min(1, s * to.Saturation);
        float Part(float n)
        {
            float k = (n + h / 60) % 6;
            return v - v * s * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1)));
        }
        return Color.FromArgb(gold.A, (int)MathF.Round(Part(5) * 255), (int)MathF.Round(Part(3) * 255), (int)MathF.Round(Part(1) * 255));
    }

    /// <summary>From now on this colour; the windows open are repainted in it.</summary>
    public static void Use(string name)
    {
        var next = Named(name);
        if (next == Now)
            return;
        Color[] Golds() => [Theme.Gold, Theme.GoldLight, Theme.PrimaryHover, Theme.OnGold];
        var before = Golds();
        Now = next;
        var after = Golds();
        var changed = before.Zip(after).DistinctBy(x => x.First.ToArgb()).ToDictionary(x => x.First.ToArgb(), x => x.Second);
        foreach (Form form in Application.OpenForms.Cast<Form>().ToList())
        {
            Repaint(form, changed);
            form.Invalidate(true);
        }
    }

    /// <summary>The colours a control keeps (its text's, its own fields').</summary>
    private static void Repaint(Control control, Dictionary<int, Color> changed)
    {
        if (changed.TryGetValue(control.ForeColor.ToArgb(), out var fore))
            control.ForeColor = fore;
        if (control.BackColor.A == 255 && changed.TryGetValue(control.BackColor.ToArgb(), out var back))
            control.BackColor = back;
        for (var type = control.GetType(); type != null && type.Assembly == typeof(Accent).Assembly; type = type.BaseType)
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if ((field.FieldType == typeof(Color) || field.FieldType == typeof(Color?)) && field.GetValue(control) is Color c && changed.TryGetValue(c.ToArgb(), out var now))
                    field.SetValue(control, now);
        foreach (Control child in control.Controls)
            Repaint(child, changed);
    }
}

/// <summary>The colours to pick from: a row of round samples, a ring around the one in use.</summary>
internal sealed class AccentPicker : Drawn
{
    private int _over = -1;
    private readonly ToolTip _tip = new ProTip();

    public event Action<string>? Picked;

    public AccentPicker()
    {
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleName = "Renk";
        SetStyle(ControlStyles.Selectable, true);
        Disposed += (_, _) => _tip.Dispose();
    }

    private float Step => (float)Width / Accent.All.Length;

    private int At(Point p) => p.X < 0 || p.X >= Width ? -1 : Math.Min(Accent.All.Length - 1, (int)(p.X / Step));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int at = At(e.Location);
        if (at == _over)
            return;
        _over = at;
        _tip.SetToolTip(this, at >= 0 ? Accent.All[at].Name : "");
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _over = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left && At(e.Location) is >= 0 and var at)
            Pick(at);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int now = Array.IndexOf(Accent.All, Accent.Now), next = now + (e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Left ? -1 : 0);
        if (next != now && next >= 0 && next < Accent.All.Length)
            Pick(next);
    }

    private void Pick(int at)
    {
        if (Accent.All[at] == Accent.Now)
            return;
        Picked?.Invoke(Accent.All[at].Name);
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Clear(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < Accent.All.Length; i++)
        {
            var choice = Accent.All[i];
            bool on = choice == Accent.Now;
            float d = Math.Min(Step - 6 * U, Height - 8 * U) * (i == _over || on ? 1 : 0.88f);
            var dot = new RectangleF(i * Step + (Step - d) / 2, (Height - d) / 2, d, d);
            using (var fill = new LinearGradientBrush(RectangleF.Inflate(dot, 1, 1), Accent.Tint(Color.FromArgb(247, 214, 140), choice), Accent.Tint(Color.FromArgb(212, 152, 46), choice), 60f))
                g.FillEllipse(fill, dot);
            if (!on)
                continue;
            using var ring = new Pen(Focused ? Theme.Text : Accent.Tint(Color.FromArgb(247, 214, 140), choice), 1.6f * U);
            g.DrawEllipse(ring, RectangleF.Inflate(dot, 3 * U, 3 * U));
        }
    }
}
