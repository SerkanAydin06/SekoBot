using System.Drawing.Drawing2D;

namespace SekoBot.UI;

/// <summary>
/// PARDUS's own yes / no question, in its dark look (Windows' grey MessageBox stood out from everything else): a
/// title with a mark, the question, a smaller line on what follows, and two buttons — the safe one is the default
/// (Enter / Esc both leave things as they are; yes only by its button: a letter key for it would be pressed by
/// someone playing, E being a camera key in the game).
/// </summary>
internal sealed class AskBox : Form
{
    /// <summary>What kind of question: the mark's colour and the yes button's look.</summary>
    internal enum Kind { Question, Danger }

    private readonly Kind _kind;
    private readonly string _title;

    private AskBox(string title, string question, string? detail, string yes, string no, Kind kind)
    {
        _kind = kind;
        _title = title;
        Text = "PARDUS · " + title;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        BackColor = Theme.Surface;
        DoubleBuffered = true;
        Font = new Font("Segoe UI", 9.5f);

        const int width = 440, pad = 24;
        using var questionFont = new Font("Segoe UI", 11f, FontStyle.Bold);
        using var detailFont = new Font("Segoe UI", 9.5f);
        int textWidth = width - pad * 2;
        // Measured as the labels draw (GDI): GDI+ measured narrower, the last line could be cut.
        static int Tall(string text, Font font, int wide) =>
            TextRenderer.MeasureText(text, font, new Size(wide, int.MaxValue), TextFormatFlags.WordBreak).Height + 4;
        int questionHeight = Tall(question, questionFont, textWidth);
        int detailHeight = detail is { Length: > 0 } ? Tall(detail, detailFont, textWidth) : 0;

        int y = 64;
        Theme.Label(this, question, new Rectangle(pad, y, textWidth, questionHeight), 11f, Theme.Text, FontStyle.Bold, ContentAlignment.TopLeft)
            .AutoEllipsis = false;
        y += questionHeight + 6;
        if (detailHeight > 0)
        {
            Theme.Label(this, detail!, new Rectangle(pad, y, textWidth, detailHeight), 9.5f, Theme.Muted, FontStyle.Regular, ContentAlignment.TopLeft)
                .AutoEllipsis = false;
            y += detailHeight + 4;
        }
        y += 18;

        const int buttonWidth = 132, buttonHeight = 38;
        var noButton = Theme.Button(this, no, new Rectangle(width - pad - buttonWidth, y, buttonWidth, buttonHeight), Theme.Secondary, Theme.SecondaryHover);
        var yesButton = kind == Kind.Danger
            ? Theme.Button(this, yes, new Rectangle(width - pad - buttonWidth * 2 - 10, y, buttonWidth, buttonHeight), Theme.Danger, Theme.DangerHover)
            : Theme.Button(this, yes, new Rectangle(width - pad - buttonWidth * 2 - 10, y, buttonWidth, buttonHeight), Theme.Primary, Theme.PrimaryHover);
        if (kind == Kind.Danger)
            yesButton.ForeColor = Theme.Red;
        yesButton.Click += (_, _) => { DialogResult = DialogResult.Yes; Close(); };
        noButton.Click += (_, _) => { DialogResult = DialogResult.No; Close(); };
        AcceptButton = noButton;
        CancelButton = noButton;
        ClientSize = new Size(width, y + buttonHeight + pad);

        // Dragged by any empty spot (there is no title bar).
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left)
                return;
            Native.Win32.ReleaseCapture();
            Native.Win32.SendMessage(Handle, 0xA1, 2, 0);
        };
        Shown += (_, _) => noButton.Focus();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return p;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Color mark = _kind == Kind.Danger ? Theme.Red : Theme.Gold;
        // A thin coloured line on top, a quiet border round the whole window.
        using (var top = new SolidBrush(mark))
            g.FillRectangle(top, 0, 0, Width, 3);
        using (var border = new Pen(Theme.BorderStrong))
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        // The mark: a round badge with "?" or "!".
        var badge = new RectangleF(24, 20, 30, 30);
        using (var fill = new SolidBrush(Color.FromArgb(38, mark)))
            g.FillEllipse(fill, badge);
        using (var ring = new Pen(Color.FromArgb(150, mark), 1.4f))
            g.DrawEllipse(ring, badge);
        using (var markFont = new Font("Segoe UI", 12f, FontStyle.Bold))
        using (var markBrush = new SolidBrush(mark))
        using (var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(_kind == Kind.Danger ? "!" : "?", markFont, markBrush, badge, centre);
        using (var titleFont = new Font("Segoe UI", 9f, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Theme.Muted))
            g.DrawString(_title.ToUpper(new System.Globalization.CultureInfo("tr-TR")), titleFont, titleBrush, 64, 28);
        using (var line = new Pen(Theme.Border))
            g.DrawLine(line, 24, 56, Width - 24, 56);
    }

    /// <summary>Asks; true only when the yes button was chosen.</summary>
    internal static bool Ask(IWin32Window? owner, string title, string question, string? detail = null,
        string yes = "Evet", string no = "Vazgeç", Kind kind = Kind.Question)
    {
        using var box = new AskBox(title, question, detail, yes, no, kind);
        if (owner == null)
        {
            // No window of PARDUS to stand on: over everything, else it could open behind the game unseen.
            box.StartPosition = FormStartPosition.CenterScreen;
            box.TopMost = true;
        }
        return box.ShowDialog(owner) == DialogResult.Yes;
    }
}
