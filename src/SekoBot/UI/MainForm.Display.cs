using System.Diagnostics;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Native;
using SekoBot.Recording;
using SekoBot.Update;
using SekoBot.Vision;

namespace SekoBot.UI;

/// <summary>The live picture, full screen (bigger, or wider), the DPI and fitting the window on the screen.</summary>
internal sealed partial class MainForm
{
    // ── Rendering ────────────────────────────────────────────────

    private void RenderPreview()
    {
        if (_engine == null)
            return;
        bool minimized = _engine.GameMinimized;
        // Minimized by mistake while the bot runs: opened again (without taking the focus) and the bot
        // carries on. Only when that keeps failing does it stop.
        if (minimized && _engine.BotRunning)
        {
            var now = DateTime.UtcNow;
            if (_restoreSince == DateTime.MinValue)
            {
                _restoreSince = now;
                WriteLog("Oyun simge durumuna alındı; pencere geri açılıyor.");
            }
            if (now >= _nextRestore)
            {
                _nextRestore = now.AddMilliseconds(400);
                WindowService.RestoreQuietly(_engine.Window);
                minimized = _engine.GameMinimized;
            }
            if (minimized && now - _restoreSince >= TimeSpan.FromSeconds(20))
                StopBot("oyun penceresi 20 saniyede geri açılamadı");
        }
        if (!minimized || !_engine.BotRunning)
            _restoreSince = _nextRestore = DateTime.MinValue;
        if (minimized != _gameMinimized)
        {
            _gameMinimized = minimized;
            _preview.Placeholder = minimized
                ? "Oyun simge durumunda\n\nWindows küçültülmüş pencereyi çizmediği için görüntü yok.\nOyunu geri açmak için buraya tıkla."
                : "Oyun penceresi bekleniyor";
            _preview.Image = minimized ? null : _frameBitmap;
            _preview.State = null;
            _preview.Invalidate();
        }
        // The game view's window closed (or the side panel): no picture to draw.
        if (minimized || !GameViewShown)
            return;
        if (_engine.TryCopyLatest(ref _frameBitmap, ref _frameSequence))
        {
            _preview.Image = _frameBitmap;
            _preview.State = _engine.State;
            _preview.Overlay = _engine.IsRecording ? "⏺ KAYIT" : "";
            _preview.Invalidate();
        }
    }

    private Panel _body = null!;
    private Control _header = null!;

    /// <summary>The space round the content (the header starts at the window's edge now: a fixed small margin).</summary>
    private int Gap => (int)(12 * DeviceDpi / 96f * 0.84f * _zoom);

    /// <summary>The window's size that shows all of its content.</summary>
    private Size Need()
    {
        int gap = Gap;
        // Only what shows (a hidden page, the hidden BELLEK / GÖRÜNTÜ chooser, made the window taller than its content:
        // an empty band at the bottom).
        var shown = _body.Controls.Cast<Control>().Where(c => c.Visible).DefaultIfEmpty(_side).ToList();
        int contentBottom = shown.Max(c => c.Bottom) - _body.AutoScrollPosition.Y;
        int contentRight = shown.Max(c => c.Right) - _body.AutoScrollPosition.X;
        return new Size(Math.Max(_header.Right, contentRight) + gap, _body.Top + contentBottom + gap);
    }

    // ── Full screen: everything scaled up to fill the screen (the layout stays the same, only bigger) ──
    private float _zoom = 1f;
    private bool _big;
    private Point _normalAt;
    private readonly Dictionary<Control, float> _baseFont = [];

    private void ToggleBig()
    {
        if (IsDisposed)
            return;
        var work = Screen.FromControl(this).WorkingArea;
        if (!_big)
        {
            _normalAt = Location;
            var need = Need();
            float k = Math.Min((float)work.Width / need.Width, (float)work.Height / need.Height) * 0.995f;
            if (k < 1.05f)
            {
                WriteLog("Pencere zaten ekranı dolduruyor; daha fazla büyütülemez.");
                return;
            }
            ZoomTo(_zoom * k);
            _big = true;
            // The height fills the screen; the width too: the content right of the menu drawn wider (the user: full
            // screen didn't fill the screen — bands left at the sides).
            Stretch(work.Width - (Width - ClientSize.Width));
        }
        else
        {
            Unstretch();
            ZoomTo(_homeZoom);
            _big = false;
        }
        _bigButton.Icon = _big ? "shrink" : "expand";
        _bigButton.Invalidate();
        FitToScreen();
        Location = _big
            ? new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2)
            : new Point(Math.Clamp(_normalAt.X, work.Left, Math.Max(work.Left, work.Right - Width)), Math.Clamp(_normalAt.Y, work.Top, Math.Max(work.Top, work.Bottom - Height)));
    }

    // ── Full screen across: the parts right of the menu wider (fonts the same), the header's right side moved over ──
    private Dictionary<Control, Rectangle>? _beforeStretch;
    private (Rectangle DashBottom, Rectangle LogCard, Rectangle Log, Rectangle Attack) _rectsBeforeStretch;

    private void Stretch(int clientWidth)
    {
        int extra = clientWidth - Need().Width;
        if (extra < 8)
            return;
        int rail = _side.Right;
        var parts = _body.Controls.Cast<Control>().Where(c => c != _side).ToList();
        int right = parts.Max(c => c.Right) - _body.AutoScrollPosition.X;
        float fx = (float)(right - rail + extra) / Math.Max(1, right - rail);
        // Every place as it was, to go back exactly (no rounding creeping in).
        _beforeStretch = [];
        void Keep(Control c)
        {
            _beforeStretch[c] = c.Bounds;
            foreach (Control child in c.Controls)
                Keep(child);
        }
        foreach (var c in parts)
            Keep(c);
        Keep(_header);
        _rectsBeforeStretch = (_dashBottomFarm, _logCardFarm, _logFarm, _attackInPreview);
        SuspendLayout();
        // Each part widened from its own left edge when it starts left of the menu's edge (the market and fishing pages
        // take the whole width, no menu — seen: they slid sideways in full screen), else from the menu's edge; the right
        // edge always ends at the window's.
        foreach (var c in parts)
        {
            int left = c.Left, origin = Math.Min(left, rail);
            float k = (float)(right - origin + extra) / Math.Max(1, right - origin);
            c.Scale(new SizeF(k, 1f));
            c.Left = (int)Math.Round(origin + (left - origin) * k);
        }
        int headerRight = _connection.Left;
        _header.Width += extra;
        foreach (Control c in _header.Controls)
            if (c.Left >= headerRight)
                c.Left += extra;
        Rectangle Across(Rectangle r, int origin) => new((int)Math.Round(origin + (r.X - origin) * fx), r.Y, (int)Math.Round(r.Width * fx), r.Height);
        _dashBottomFarm = Across(_dashBottomFarm, rail);
        _logCardFarm = Across(_logCardFarm, 0);
        _logFarm = Across(_logFarm, 0);
        _attackInPreview = Across(_attackInPreview, 0);
        ResumeLayout(true);
        RestackHints();
        PlaceLogFilters();
        Invalidate(true);
    }

    private void Unstretch()
    {
        if (_beforeStretch is not { } before)
            return;
        SuspendLayout();
        foreach (var (c, bounds) in before)
            if (!c.IsDisposed)
                c.Bounds = bounds;
        (_dashBottomFarm, _logCardFarm, _logFarm, _attackInPreview) = _rectsBeforeStretch;
        _beforeStretch = null;
        ResumeLayout(true);
        RestackHints();
        PlaceLogFilters();
    }

    /// <summary>The pages' explanations measured again for the new size (scaled, a line could be cut or a gap left).</summary>
    private void RestackHints()
    {
        foreach (var page in _tabPages)
            StackHints(page);
    }

    /// <summary>Everything <paramref name="zoom"/> times its own size: places and sizes, the fonts, the remembered places.</summary>
    private void ZoomTo(float zoom)
    {
        float f = zoom / _zoom;
        if (Math.Abs(f - 1) < 0.001f)
            return;
        SuspendLayout();
        _body.AutoScrollPosition = Point.Empty;
        void Fonts(Control c)
        {
            if (!_baseFont.TryGetValue(c, out float size))
                _baseFont[c] = size = c.Font.Size / _zoom;
            // Not below 5 pt: a smaller window on a small screen (mostly a high-DPI one, where 5 pt is still big) keeps its text in step
            // with its boxes (at 6 pt the text ran out of them).
            c.Font = new Font(c.Font.FontFamily, Math.Max(5f, size * zoom), c.Font.Style);
            foreach (Control child in c.Controls)
                Fonts(child);
        }
        foreach (var part in new[] { _header, _body })
        {
            part.Scale(new SizeF(f, f));
            Fonts(part);
        }
        Rectangle Grow(Rectangle r) => new((int)Math.Round(r.X * f), (int)Math.Round(r.Y * f), (int)Math.Round(r.Width * f), (int)Math.Round(r.Height * f));
        _dashBottomFarm = Grow(_dashBottomFarm);
        _logCardFarm = Grow(_logCardFarm);
        _logFarm = Grow(_logFarm);
        _attackInPreview = Grow(_attackInPreview);
        _zoom = zoom;
        ResumeLayout(true);
        RestackHints();
        PlaceLogFilters();
        Invalidate(true);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        AutoFit();
        // At the plain size too: the pages were laid out before the whole window was drawn smaller.
        RestackHints();
        FitToScreen();
    }

    /// <summary>The size the window has when it isn't in full screen (set by <see cref="AutoFit"/> for the screen).</summary>
    private float _homeZoom = 1f;

    /// <summary>
    /// The window sized for the screen it is on (every resolution): on a big screen it grows so the text is easy to
    /// read (about three quarters of the screen's height), on a small one it shrinks so all of it shows without
    /// scrolling. The layout stays the same, only scaled.
    /// </summary>
    private void AutoFit()
    {
        if (IsDisposed || _body == null || _big || WindowState != FormWindowState.Normal)
            return;
        var work = Screen.FromControl(this).WorkingArea;
        var need = Need();
        float zoom = ComfortZoom(new SizeF(need.Width / _zoom, need.Height / _zoom), work.Size);
        ZoomTo(zoom);
        _homeZoom = zoom;
    }

    /// <summary>
    /// How much the window (<paramref name="need"/> at its normal size) is scaled on a screen of <paramref name="work"/>:
    /// filling about 74% of the height and 70% of the width at most, never past 1.6 times, and shrunk to fit (not below
    /// 0.6) when it is bigger than the screen; a small change is left out (1).
    /// </summary>
    internal static float ComfortZoom(SizeF need, Size work)
    {
        if (need.Width <= 0 || need.Height <= 0 || work.Width <= 0 || work.Height <= 0)
            return 1f;
        float fit = Math.Min(work.Width / need.Width, work.Height / need.Height);
        if (fit < 1f)
            return Math.Max(0.6f, fit * 0.98f);
        float comfort = Math.Min(work.Height * 0.74f / need.Height, work.Width * 0.7f / need.Width);
        comfort = Math.Clamp(comfort, 1f, 1.6f);
        return comfort < 1.08f ? 1f : (float)Math.Round(comfort, 2);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        // Another screen: back to the normal size first (the fonts' own sizes are measured again there).
        if (_big)
        {
            Unstretch();
            ZoomTo(_homeZoom);
            _big = false;
            _bigButton.Icon = "expand";
        }
        ZoomTo(1f);
        _homeZoom = 1f;
        _baseFont.Clear();
        base.OnDpiChanged(e);
        BeginInvoke(() => { AutoFit(); FitToScreen(); });
    }

    /// <summary>
    /// The window as big as it is laid out, but never bigger than the screen it is on: what doesn't fit scrolls
    /// (the header and the control bar always show), and the window is kept on the screen.
    /// </summary>
    private void FitToScreen()
    {
        if (IsDisposed || _body == null || WindowState != FormWindowState.Normal)
            return;
        var work = Screen.FromControl(this).WorkingArea;
        int gap = Gap;
        var need = Need();
        var size = FitSize(need, work.Size, SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi),
            SystemInformation.GetHorizontalScrollBarHeightForDpi(DeviceDpi));
        _body.AutoScrollMargin = new Size(gap, gap);
        if (ClientSize != size)
            ClientSize = size;
        _body.Bounds = new Rectangle(0, _body.Top, ClientSize.Width, ClientSize.Height - _body.Top);
        int x = Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - Width));
        int y = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height));
        if (x != Left || y != Top)
            Location = new Point(x, y);
    }

    /// <summary>
    /// The window's size on a screen of <paramref name="work"/>: <paramref name="need"/> when it fits; else cut to the
    /// screen, a scroll bar's room added the other way (so a cut height doesn't make the width scroll too).
    /// </summary>
    internal static Size FitSize(Size need, Size work, int verticalBar, int horizontalBar)
    {
        if (need.Height > work.Height)
            need.Width += verticalBar;
        if (need.Width > work.Width)
            need.Height += horizontalBar;
        return new Size(Math.Min(need.Width, work.Width), Math.Min(need.Height, work.Height));
    }

    /// <summary>The window is laid out at full size and then shrunk by this much.</summary>
    private const float UiScale = 0.84f;

    private static void Compact(Control root, float k)
    {
        root.Scale(new SizeF(k, k));
        void Fonts(Control c)
        {
            c.Font = new Font(c.Font.FontFamily, Math.Max(7f, c.Font.Size * (k + 0.03f)), c.Font.Style);
            foreach (Control child in c.Controls)
                Fonts(child);
        }
        Fonts(root);
    }
}
