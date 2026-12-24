namespace SekoBot.UI;

/// <summary>The lines of the settings pages (see <see cref="SettingCard"/>): each kind of setting made in one call.</summary>
internal sealed partial class MainForm
{
    /// <summary>A group of settings on a page; <paramref name="column"/>: 0 left, 1 right, 2 across.</summary>
    private static SettingCard Group(Panel page, string title, string icon, int column)
    {
        var card = new SettingCard(title, icon, column);
        page.Controls.Add(card);
        return card;
    }

    private Toggle OnOff(SettingCard card, string title, string note, Func<bool> value, Action<bool> apply, string help = "", Func<bool>? when = null)
    {
        var box = new Toggle { Checked = value(), Font = new Font("Segoe UI", 9f), ForeColor = Theme.Text };
        box.CheckedChanged += (_, _) => { if (_reloading) return; apply(box.Checked); SaveProfile(); };
        _reloads.Add(() => box.Checked = value());
        card.Add(new() { Title = title, Note = note, Help = help, Controls = [box], Width = 30, Tall = 22, When = when });
        return box;
    }

    /// <summary>A number: a slider, or a box to type in when the range is big (yang).</summary>
    private void Number(SettingCard card, string title, string note, decimal min, decimal max, Func<double> value,
        int decimals, decimal step, Action<double> apply, string help = "", Func<bool>? when = null)
    {
        if ((max - min) / step <= 400)
        {
            var slider = new Slider { Minimum = min, Maximum = max, Step = step, Decimals = decimals,
                                      Value = Math.Clamp((decimal)value(), min, max), Font = new Font("Segoe UI", 9f) };
            slider.ValueChanged += (_, _) => { if (_reloading) return; apply((double)slider.Value); SaveProfile(); };
            _reloads.Add(() => slider.Value = Math.Clamp((decimal)value(), min, max));
            card.Add(new() { Title = title, Note = note, Help = help, Controls = [slider], Width = 186, Tall = 26, When = when });
            return;
        }
        var number = Theme.Number(card, Rectangle.Empty, min, max, Math.Clamp((decimal)value(), min, max), decimals, step);
        number.ThousandsSeparator = true;
        number.AccessibleName = title;
        number.ValueChanged += (_, _) => { if (_reloading) return; apply((double)number.Value); SaveProfile(); };
        _reloads.Add(() => number.Value = Math.Clamp((decimal)value(), min, max));
        card.Add(new() { Title = title, Note = note, Help = help, Controls = [number.Parent!], Width = 118, Tall = 28, When = when });
    }

    private TextBox Words(SettingCard card, string title, string note, Func<string> value, Action<string> apply, string placeholder = "",
        string help = "", Func<bool>? when = null, bool secret = false)
    {
        var box = NewText(placeholder);
        box.Text = value();
        // Hidden like a password: seen in a screenshot it could be taken.
        box.UseSystemPasswordChar = secret;
        box.AccessibleName = title;
        box.TextChanged += (_, _) => { if (_reloading) return; apply(box.Text); SaveProfile(); };
        _reloads.Add(() => box.Text = value());
        card.Add(new() { Title = title, Note = note, Help = help, Controls = [new Field(box)], Width = 206, Tall = 28, When = when });
        return box;
    }

    private static TextBox NewText(string placeholder = "") => new()
    {
        BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f), PlaceholderText = placeholder,
    };

    private static ComboBox NewList(params string[] items)
    {
        var box = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Inset, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9f),
        };
        box.Items.AddRange(items);
        return box;
    }

    /// <summary>One of a few choices.</summary>
    private ComboBox Choice(SettingCard card, string title, string note, string[] items, Func<int> value, Action<int> apply, string help = "", Func<bool>? when = null)
    {
        var box = NewList(items);
        int Now() => Math.Clamp(value(), 0, items.Length - 1);
        box.SelectedIndex = Now();
        box.SelectedIndexChanged += (_, _) => { if (_reloading) return; apply(box.SelectedIndex); SaveProfile(); };
        _reloads.Add(() => box.SelectedIndex = Now());
        card.Add(new() { Title = title, Note = note, Help = help, Controls = [box], Width = 172, Tall = 26, When = when });
        return box;
    }

    /// <summary>Buttons side by side; with a title beside it, else across the card.</summary>
    private static Button[] Buttons(SettingCard card, string title, string note, float width, params (string Text, bool Gold, Action Click)[] buttons)
    {
        var made = buttons.Select(b =>
        {
            var button = Theme.Button(card, b.Text, Rectangle.Empty, b.Gold ? Theme.Primary : Theme.Secondary, b.Gold ? Theme.PrimaryHover : Theme.SecondaryHover);
            button.Click += (_, _) => b.Click();
            return button;
        }).ToArray();
        card.Add(new() { Title = title, Note = note, Controls = made, Width = width, Tall = 30 });
        return made;
    }

    /// <summary>A text the program changes (the bag's state, where the character is…), over <paramref name="lines"/> lines.</summary>
    private static Label Live(SettingCard card, string title, int lines, string text = "")
    {
        var label = Theme.Label(card, text, Rectangle.Empty, 8.5f, Theme.Muted, FontStyle.Regular, lines > 1 ? ContentAlignment.TopLeft : ContentAlignment.MiddleLeft);
        label.AutoEllipsis = lines == 1;
        card.Add(new() { Title = title, Controls = [label], Tall = lines * 15 + 4 });
        return label;
    }

    /// <summary>The key a thing is done with in the game.</summary>
    private void KeyRow(SettingCard card, string title, string note, Func<Keys> value, Action<Keys> apply)
    {
        var picker = new KeyPicker { Key = value(), Font = new Font("Segoe UI", 9f) };
        picker.KeyChanged += key => { apply(key); SaveProfile(); WriteLog($"{title} tuşu: {KeyPicker.KeyName(key)}"); };
        card.Add(new() { Title = title, Note = note, Controls = [picker], Width = 104, Tall = 26 });
    }
}
