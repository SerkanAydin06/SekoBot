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

    private const int RailRow = 32;

    /// <summary>The left menu, the same on every page that has it: the panel, the farm's settings, the general ones, the windows.</summary>
    private void LayoutRail()
    {
        // On the layout grid, as big as the window is drawn now.
        float k = _dashButton.Height / (float)RailRow;
        float y = 10;
        // Closer when all of them wouldn't end above the version's card.
        int rows = 1 + FarmTabs.Count(TabUsed) + GeneralTabs.Count(TabUsed) + _windowButtons.Count;
        float row = Math.Clamp((616f - 10 - _railCaptions.Length * 27) / rows, 30, 34);
        void Place(Control c, float step) { c.Top = (int)Math.Round(y * k); c.Visible = true; y += step; }
        foreach (var button in _tabButtons)
            button.Visible = false;
        Place(_dashButton, row);
        int group = 0;
        void Part(IEnumerable<Control> buttons)
        {
            y += 7;
            Place(_railCaptions[group++], 20);
            foreach (var button in buttons)
                Place(button, row);
        }
        Part(FarmTabs.Where(TabUsed).Select(i => _tabButtons[i]));
        Part(GeneralTabs.Where(TabUsed).Select(i => _tabButtons[i]));
        Part(_windowButtons);
    }

    /// <summary>-1: the dashboard (preview, stats); otherwise a settings page.</summary>
    private void SelectTab(int index)
    {
        // A page the GÖRÜNTÜ mode doesn't use: the first one it does.
        if (index >= 0 && !TabUsed(index))
            index = (_inSettings ? GeneralTabs : FarmTabs).FirstOrDefault(TabUsed, -1);
        if (_inSettings && index >= 0)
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
            if (_tabPages[i].Parent == _settingsCard) // (one may be lent to the center)
                _tabPages[i].Visible = i == index;
            Mark(_tabButtons[i], i == index);
        }

        static void Mark(NavButton button, bool on) => button.Selected = on;
        // The computer's details fresh each time the Sistem page opens.
        if (index == SystemTab)
            ShowMachine();
    }
}
