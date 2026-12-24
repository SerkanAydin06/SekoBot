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

/// <summary>The settings pages' building blocks (rows, checks, hints), the menu on the left, the search over the settings.</summary>
internal sealed partial class MainForm
{
    // ── Layout helpers ───────────────────────────────────────────

    private static Label Tile(Control parent, string caption, int x, int y, bool small = false, int width = 100)
    {
        var tile = new Panel { Bounds = new Rectangle(x, y, width, 60), BackColor = Theme.Inset };
        parent.Controls.Add(tile);
        Theme.Label(tile, caption, new Rectangle(8, 6, width - 10, 16), 7f, Theme.Muted, FontStyle.Bold);
        return Theme.Label(tile, "—", new Rectangle(8, 22, width - 10, 34), small ? 8.5f : 13f, Theme.Text, FontStyle.Bold);
    }

    private static Meter AddMeter(Control parent, string caption, Color fill, int y)
    {
        var meter = new Meter { Bounds = new Rectangle(16, y, 314, 28), Caption = caption, Fill = fill };
        parent.Controls.Add(meter);
        return meter;
    }

    /// <summary>Puts the profile's values back into the setting controls (another character's settings came in).</summary>
    private readonly List<Action> _reloads = [];
    private bool _reloading;

    /// <summary>Attack on or off ("Sadece eşya topla"): for this character, at once (also while the bot runs).</summary>
    private void ToggleAttack()
    {
        _profile.Attack = !_profile.Attack;
        SaveProfile();
        ReloadSettings();
        WriteLog(_profile.Attack
            ? "⚔ Saldırı açıldı: bot yeniden moblara saldırıyor."
            : "✋ Saldırı kapatıldı: bot hiçbir moba vurmuyor, sadece yerdeki eşyaları topluyor.");
    }

    private void ShowAttack()
    {
        if (_mode == MarketMode)
        {
            _attackButton.Text = "Pazar penceresi";
            _attackButton.Icon = "expand";
            _attackButton.Kind = ButtonKind.Ghost;
            return;
        }
        bool on = _profile.Attack;
        _attackButton.Text = on ? "Saldırı açık" : "Sadece topla";
        _attackButton.Icon = on ? "sword" : "bag";
        _attackButton.Kind = on ? ButtonKind.Ghost : ButtonKind.Amber;
    }

    private void ReloadSettings()
    {
        _reloading = true;
        try { foreach (var reload in _reloads) reload(); }
        finally { _reloading = false; }
    }

    private void NumberRow(Control parent, string caption, int x, int y, decimal min, decimal max, Func<double> value,
        int decimals, decimal step, Action<double> apply)
    {
        Theme.Label(parent, caption, new Rectangle(x, y, 190, 26), 9f, Theme.Muted);
        // A slider when the range is a few hundred steps at most; a number box for the big ones (yang).
        if ((max - min) / step <= 400)
        {
            var slider = new Slider { Bounds = new Rectangle(x + 196, y, 164, 26), Minimum = min, Maximum = max, Step = step, Decimals = decimals,
                                      Value = Math.Clamp((decimal)value(), min, max), Font = new Font("Segoe UI", 9f) };
            slider.ValueChanged += (_, _) => { if (_reloading) return; apply((double)slider.Value); SaveProfile(); };
            _reloads.Add(() => slider.Value = Math.Clamp((decimal)value(), min, max));
            parent.Controls.Add(slider);
            return;
        }
        var number = Theme.Number(parent, new Rectangle(x + 196, y, 90, 26), min, max,
            Math.Clamp((decimal)value(), min, max), decimals, step);
        number.ValueChanged += (_, _) => { if (_reloading) return; apply((double)number.Value); SaveProfile(); };
        _reloads.Add(() => number.Value = Math.Clamp((decimal)value(), min, max));
    }

    private void Check(Control parent, string text, int x, int y, int width, Func<bool> value, Action<bool> apply)
    {
        var box = new Toggle
        {
            Text = text,
            Checked = value(),
            Bounds = new Rectangle(x, y, width, 26),
            ForeColor = Theme.Text,
            BackColor = parent.BackColor,
            Font = new Font("Segoe UI", 9f)
        };
        box.CheckedChanged += (_, _) => { if (_reloading) return; apply(box.Checked); SaveProfile(); };
        _reloads.Add(() => box.Checked = value());
        parent.Controls.Add(box);
    }

    private TextBox TextRow(Control parent, string caption, int x, int y, Func<string> value, Action<string> apply, int width = 220)
    {
        Theme.Label(parent, caption, new Rectangle(x, y, 130, 26), 9f, Theme.Muted);
        var box = new TextBox
        {
            Text = value(),
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 9f),
        };
        box.TextChanged += (_, _) => { if (_reloading) return; apply(box.Text); SaveProfile(); };
        _reloads.Add(() => box.Text = value());
        parent.Controls.Add(new Field(box) { Bounds = new Rectangle(x + 134, y - 1, width, 28) });
        return box;
    }

    private static void Hint(Control parent, string text, int y) =>
        parent.Controls.Add(new HintBox(text) { Bounds = new Rectangle(0, y, 918, 120) });

    private static readonly ToolTip Tips = new() { InitialDelay = 350, AutoPopDelay = 30000, ReshowDelay = 100 };

    /// <summary>
    /// Each setting (its switch or its caption) shows its own point of the page's explanation when the mouse is over it
    /// (2026-12-18: the explanation was only at the page's bottom). Only where the point names the setting.
    /// </summary>
    private static void TipSettings(Panel page)
    {
        var points = page.Controls.OfType<HintBox>().SelectMany(h => h.Points).ToList();
        static string Key(string text) => new string([.. text.ToLower(Turkish).Where(c => char.IsLetterOrDigit(c) || c == ' ')]).Trim();
        foreach (Control c in page.Controls)
        {
            if (c is HintBox || c.Text.Length < 3 || c is not (Toggle or Label))
                continue;
            string key = Key(c.Text);
            if (key.Length < 3)
                continue;
            var point = points.FirstOrDefault(p =>
            {
                int colon = p.IndexOf(':');
                if (colon < 2) return false;
                string head = Key(p[..colon]);
                return head.Length >= 3 && (key.StartsWith(head, StringComparison.Ordinal) || head.StartsWith(key, StringComparison.Ordinal));
            });
            if (point != null)
            {
                Tips.SetToolTip(c, point);
                c.Cursor = c is Toggle ? Cursors.Hand : Cursors.Help;
            }
        }
    }

    /// <summary>Where each control of a settings page is, as a share of its page's height (before it was moved closer).</summary>
    private static readonly Dictionary<Control, float> NaturalTop = [];

    /// <summary>A page's explanations under all its settings (they sat over the last settings on some pages), each as tall as its text.</summary>
    private static void StackHints(Panel page)
    {
        var hints = page.Controls.OfType<HintBox>().OrderBy(l => l.Top).ToList();
        var others = page.Controls.Cast<Control>().Where(c => !hints.Contains(c)).ToList();
        // Room kept for a scroll bar: a long page's bar mustn't make the page scroll sideways too. Measured a little
        // narrower than drawn, and a little taller (a word wrapping differently left the last line cut at some sizes).
        // Without a scroll bar (nearly always) as wide as the page: its edge ended short of the buttons over it.
        int width = Math.Max(40, page.Width - 2);
        var heights = hints.Select(h => h.HeightFor(width)).ToList();
        int line = (hints.FirstOrDefault() ?? others.FirstOrDefault() ?? page).Font.Height;
        int hintsH = heights.Sum() + (int)(line * 0.6f) * Math.Max(0, hints.Count - 1);
        // A page a little taller than its card (a low screen): its rows a little closer instead of a scroll bar for a few
        // pixels (the user: "çok az aşağı taştığı için scroll çubuğu çıkmış"). The rows' own places are kept as a share of
        // the page's height (the same at every zoom), at most 16% closer: the boxes don't touch.
        float pageH = Math.Max(1, page.Height);
        foreach (var c in others)
            if (!NaturalTop.ContainsKey(c))
                NaturalTop[c] = c.Top / pageH;
        int BottomAt(float k) => others.Count == 0 ? 0 : others.Max(c => (int)Math.Round(NaturalTop[c] * pageH * k) + c.Height);
        float close = 1f;
        int space = (int)(18 * line / 15f);
        while (close > 0.84f && BottomAt(close) + space + hintsH > page.Height - 6)
            close -= 0.02f;
        if (BottomAt(close) + (int)(8 * line / 15f) + hintsH > page.Height)
        {
            width = Math.Max(40, page.Width - SystemInformation.VerticalScrollBarWidth - 2);
            heights = [.. hints.Select(h => h.HeightFor(width))];
            hintsH = heights.Sum() + (int)(line * 0.6f) * Math.Max(0, hints.Count - 1);
        }
        // Room to spare: the rows a little further apart (half a page stood empty under cramped rows).
        while (close is >= 1f and < 1.3f && BottomAt(close + 0.02f) + space + hintsH <= page.Height - 6)
            close += 0.02f;
        if (BottomAt(close) + space + hintsH > page.Height - 6)
            space = (int)(8 * line / 15f);
        foreach (var c in others)
        {
            c.Top = (int)Math.Round(NaturalTop[c] * pageH * close);
            // Scaled, a button at the page's edge ended on its last pixel: its right side was cut off.
            if (c.Right > page.Width - 2 && c.Right < page.Width + line)
                c.Width = page.Width - 2 - c.Left;
        }
        int y = BottomAt(close) + space;
        for (int i = 0; i < hints.Count; i++)
        {
            hints[i].Bounds = new Rectangle(0, y, width, heights[i]);
            y += heights[i] + (int)(line * 0.6f);
        }
        // A page taller than its card scrolls up and down only (a side bar showed up under the long pages).
        if (page.AutoScroll)
        {
            page.AutoScroll = false;
            page.HorizontalScroll.Maximum = 0;
            page.HorizontalScroll.Visible = false;
            page.AutoScroll = true;
        }
    }

    /// <summary>A menu entry on the left: text on the left, the selected one coloured.</summary>
    private static Button SideButton(Control parent, string text, int y)
    {
        var button = Theme.Button(parent, text, new Rectangle(10, y, 160, 36), Theme.Surface, Theme.Secondary);
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Padding = new Padding(8, 0, 0, 0);
        button.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        return button;
    }

    /// <summary>
    /// The left menu's pages: the farm's (with "Panel"), or the Ayarlar page's (with the search box). <paramref name="only"/>:
    /// the pages a search found (any page, a farm one too), in their order.
    /// </summary>
    private void LayoutRail(IReadOnlyList<int>? only)
    {
        var order = (only ?? (_inSettings ? GeneralTabs : FarmTabs)).Where(TabUsed).ToList();
        foreach (var button in _tabButtons)
            button.Visible = false;
        for (int k = 0; k < order.Count; k++)
        {
            var button = _tabButtons[order[k]];
            // On the layout grid (a "Panel" button is 40 high there), as big as the window is drawn now (seen: in full
            // screen the buttons were bigger but as close as before, over each other and over the caption).
            button.Top = (int)Math.Round((90 + k * 44) * (_dashButton.Height / 40f));
            button.Visible = true;
        }
        _dashButton.Visible = !_inSettings;
        _searchField.Visible = _inSettings;
        if (!_inSettings && _search.Text.Length > 0)
            _search.Text = "";
        _railCaption.Text = only != null ? (only.Count == 0 ? "SONUÇ  YOK" : "BULUNANLAR") : _inSettings ? "GENEL  AYARLAR" : "FARM  AYARLARI";
    }

    /// <summary>Every word on a page (its captions, choices and hints), for the search.</summary>
    private static string WordsOf(Control control)
    {
        var words = new System.Text.StringBuilder(control is TextBoxBase ? "" : control.Text);
        foreach (Control child in control.Controls)
            words.Append(' ').Append(WordsOf(child));
        return words.ToString();
    }

    private static readonly System.Globalization.CultureInfo Turkish = new("tr-TR");

    /// <summary>"telegram", "mola", "tuş"… typed on the Ayarlar page: the pages that have it, the first opened at it.</summary>
    private void SearchSettings()
    {
        string query = string.Join(' ', _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLower(Turkish);
        if (query.Length < 2)
        {
            LayoutRail(null);
            SelectTab(_settingsTab);
            return;
        }
        static string Plain(string text) => string.Join(' ', text.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)).ToLower(Turkish);
        bool Has(int i) => Plain(_tabButtons[i].Text + " " + PageInfo[i] + " " + WordsOf(_tabPages[i])).Contains(query, StringComparison.Ordinal);
        var found = GeneralTabs.Concat(FarmTabs).Where(TabUsed).Where(Has).ToList();
        LayoutRail(found);
        if (found.Count == 0)
            return;
        int first = found[0];
        SelectTab(first);
        // The setting itself scrolled into view.
        var hit = _tabPages[first].Controls.Cast<Control>().FirstOrDefault(c => Plain(WordsOf(c)).Contains(query, StringComparison.Ordinal));
        if (hit != null)
        {
            _tabPages[first].ScrollControlIntoView(hit);
            Flash(hit);
        }
    }

    private readonly List<Control> _flash = [];
    private System.Windows.Forms.Timer? _flashTimer;

    /// <summary>The setting the search found framed in gold for two seconds (it was only scrolled to, easy to miss).</summary>
    private void Flash(Control hit)
    {
        foreach (var old in _flash) old.Dispose();
        _flash.Clear();
        if (hit.Parent is not { } page)
            return;
        var r = Rectangle.Inflate(hit.Bounds, 4, 3);
        int t = Math.Max(2, hit.Height / 12);
        foreach (var side in new[] { new Rectangle(r.X, r.Y, r.Width, t), new Rectangle(r.X, r.Bottom - t, r.Width, t),
                                     new Rectangle(r.X, r.Y, t, r.Height), new Rectangle(r.Right - t, r.Y, t, r.Height) })
        {
            var bar = new Panel { Bounds = side, BackColor = Theme.Gold };
            page.Controls.Add(bar);
            bar.BringToFront();
            _flash.Add(bar);
        }
        _flashTimer?.Dispose();
        _flashTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _flashTimer.Tick += (_, _) =>
        {
            _flashTimer?.Stop();
            foreach (var old in _flash) old.Dispose();
            _flash.Clear();
        };
        _flashTimer.Start();
    }

    /// <summary>-1: the dashboard (preview, stats); otherwise a settings page.</summary>
    private void SelectTab(int index)
    {
        // A page the GÖRÜNTÜ mode doesn't use: the first one it does.
        if (index >= 0 && !TabUsed(index))
            index = (_inSettings ? GeneralTabs : FarmTabs).FirstOrDefault(TabUsed, -1);
        if (_inSettings && index >= 0 && _search.Text.Trim().Length < 2)
            _settingsTab = index;
        // The card at the top stays (start / stop); under it the panel or the settings page.
        _dashBottom.Visible = index < 0;
        _dashboard.Visible = index < 0;
        _settingsCard.Visible = index >= 0;
        if (index >= 0)
        {
            _pageTitle.Text = _tabButtons[index].Text.Split("   ", 2)[^1];
            _pageInfo.Text = PageInfo[index];
        }
        Mark(_dashButton, index < 0);
        for (int i = 0; i < _tabPages.Length; i++)
        {
            _tabPages[i].Visible = i == index;
            Mark(_tabButtons[i], i == index);
        }

        static void Mark(NavButton button, bool on) => button.Selected = on;
        // The computer's details fresh each time the Sistem page opens.
        if (index == SystemTab)
            ShowMachine();
    }
}
