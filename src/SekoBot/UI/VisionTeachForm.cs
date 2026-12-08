using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>
/// GÖRÜNTÜ mode: an item's picture taught by hand (the user: "2. envanter 4. satır 2. sütun diye seçicem bide kapladığı
/// slot sayısı 1 ya da 2 … eşya listesinden o eşyanın ismini seçicem … tanı diye bi buton … onay için de bana bu mu
/// ismi bu olan item diye soracak onay verirsem kaydedecek"). With the bot stopped.
/// </summary>
internal sealed class VisionTeachForm : Form
{
    private readonly Func<BotEngine?> _engine;
    private readonly VisionIconBook _book;
    private readonly ComboBox _page, _slots, _name;
    private readonly NumericUpDown _row, _column;
    private readonly Button _look, _yes, _no;
    private readonly PictureBox _picture;
    private readonly Label _ask, _state;
    private readonly Dictionary<string, bool> _tall = new(StringComparer.CurrentCultureIgnoreCase);
    private BotEngine.TaughtSlot? _seen;
    private string? _seenName;

    /// <summary>An item taught (its name): told in the log.</summary>
    public Action<string>? Taught { get; init; }

    public VisionTeachForm(Func<BotEngine?> engine, VisionIconBook book)
    {
        _engine = engine;
        _book = book;
        Text = "Eşya tanıt — resminden öğret";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ClientSize = new Size(460, 470);
        BackColor = Theme.Background;
        Load += (_, _) => Fx.Polish(this);
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);

        Theme.Label(this, "Bot dururken: eşyanın oyundaki envanterde nerede durduğunu ve adını seç, \"Tanı\"ya bas. Bot oyuna geçip " +
            "envanteri açar, o yuvanın resmini alır ve sana sorar; onaylarsan o eşyayı artık resminden tanır.",
            new Rectangle(14, 10, 432, 52), 9f, Theme.Muted, FontStyle.Regular, ContentAlignment.TopLeft);

        int y = 70;
        Theme.Label(this, "Envanter", new Rectangle(14, y, 110, 26), 9f, Theme.Text);
        _page = Combo(new Rectangle(130, y, 120, 26), ["1. sayfa (I)", "2. sayfa (II)", "3. sayfa (III)", "4. sayfa (IV)"]);
        y += 34;
        Theme.Label(this, "Satır (yukarıdan)", new Rectangle(14, y, 110, 26), 9f, Theme.Text);
        _row = Number(new Rectangle(130, y, 70, 26), Vision.ScreenInventory.Rows);
        Theme.Label(this, "Sütun (soldan)", new Rectangle(232, y, 100, 26), 9f, Theme.Text);
        _column = Number(new Rectangle(336, y, 70, 26), Vision.ScreenInventory.Columns);
        y += 34;
        Theme.Label(this, "Kapladığı yer", new Rectangle(14, y, 110, 26), 9f, Theme.Text);
        _slots = Combo(new Rectangle(130, y, 200, 26), ["1 yer", "2 yer (uzun, alt alta)"]);
        y += 34;
        Theme.Label(this, "Eşya", new Rectangle(14, y, 110, 26), 9f, Theme.Text);
        _name = new ComboBox
        {
            Bounds = new Rectangle(130, y, 316, 26),
            DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            MaxDropDownItems = 20,
        };
        // Every item of the saved data by its name without "+N" (the picture is the same for every upgrade).
        foreach (var info in ItemBook.All().Where(i => ItemListForm.Readable(i.Name)).OrderBy(i => i.Vnum))
        {
            string key = VisionIconBook.Base(info.Name);
            if (!_tall.ContainsKey(key))
                _tall[key] = CharacterProgress.TwoSlots(info.Vnum);
        }
        _name.Items.AddRange([.. _tall.Keys.OrderBy(k => k, StringComparer.CurrentCulture)]);
        // The item's size from the data (the user may still change it).
        _name.SelectedIndexChanged += (_, _) =>
        {
            if (_name.SelectedItem is string picked && _tall.TryGetValue(picked, out bool tall))
                _slots.SelectedIndex = tall ? 1 : 0;
        };
        Controls.Add(_name);
        y += 40;
        _look = Theme.Button(this, "🔍  Tanı", new Rectangle(130, y, 316, 32), Theme.Primary, Theme.PrimaryHover);
        _look.Click += async (_, _) => await Look();
        y += 44;

        _picture = new PictureBox
        {
            Bounds = new Rectangle(14, y, 100, 150),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(14, 17, 22),
            BorderStyle = BorderStyle.FixedSingle,
        };
        Controls.Add(_picture);
        _ask = Theme.Label(this, "", new Rectangle(130, y, 316, 64), 10f, Theme.Text, FontStyle.Bold, ContentAlignment.TopLeft);
        _state = Theme.Label(this, "", new Rectangle(130, y + 66, 316, 40), 8.5f, Theme.Muted, FontStyle.Regular, ContentAlignment.TopLeft);
        _yes = Theme.Button(this, "✔  Evet, kaydet", new Rectangle(130, y + 112, 150, 32), Theme.Primary, Theme.PrimaryHover);
        _no = Theme.Button(this, "✖  Hayır", new Rectangle(296, y + 112, 150, 32), Theme.Secondary, Theme.SecondaryHover);
        _yes.Click += (_, _) => Save();
        _no.Click += (_, _) => Clear("Kaydedilmedi. Yeri ya da adı düzeltip yeniden \"Tanı\"ya basabilirsin.");
        Clear("");
    }

    private ComboBox Combo(Rectangle bounds, string[] items)
    {
        var box = new ComboBox
        {
            Bounds = bounds,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
        };
        box.Items.AddRange(items);
        box.SelectedIndex = 0;
        Controls.Add(box);
        return box;
    }

    private NumericUpDown Number(Rectangle bounds, int most)
    {
        var box = new NumericUpDown { Bounds = bounds, Minimum = 1, Maximum = most, Value = 1, BackColor = Theme.Inset, ForeColor = Theme.Text };
        Controls.Add(box);
        return box;
    }

    /// <summary>The name picked: one of the list (typed in full, any case), else null.</summary>
    private string? PickedName()
    {
        string typed = _name.Text.Trim();
        return _tall.Keys.FirstOrDefault(k => string.Equals(k, typed, StringComparison.CurrentCultureIgnoreCase));
    }

    private async Task Look()
    {
        if (PickedName() is not { } name)
        {
            Clear("Önce eşyayı listeden seç (adını yazınca liste açılır).");
            return;
        }
        if (_engine() is not { } engine)
        {
            Clear("Önce oyuna bağlan.");
            return;
        }
        Clear("Oyuna geçiliyor, envanter açılıyor…");
        _look.Enabled = false;
        try
        {
            var (slot, why) = await engine.LookAtSlot(_page.SelectedIndex, (int)_row.Value - 1, (int)_column.Value - 1, _slots.SelectedIndex == 1);
            Activate();
            if (slot == null)
            {
                Clear(why ?? "Bakılamadı.");
                return;
            }
            (_seen, _seenName) = (slot, name);
            _picture.Image = slot.Picture;
            _ask.Text = $"Bu eşya \"{name}\" mi?";
            string? known = _book.Find(slot.Prints);
            _state.Text = slot.Empty ? "⚠ Bu yuva boş görünüyor; yeri kontrol et."
                : known == null ? "Bot bu resmi şu an tanımıyor."
                : string.Equals(known, name, StringComparison.CurrentCultureIgnoreCase) ? "Bot bu resmi zaten bu adla tanıyor."
                : $"Bot bu resmi şu an \"{known}\" sanıyor; onaylarsan düzeltilir.";
            _state.ForeColor = slot.Empty || known != null && !string.Equals(known, name, StringComparison.CurrentCultureIgnoreCase) ? Theme.Yellow : Theme.Muted;
            _yes.Visible = _no.Visible = true;
        }
        finally
        {
            _look.Enabled = true;
        }
    }

    private void Save()
    {
        if (_seen is not { } slot || _seenName is not { } name)
            return;
        _book.Teach(name, slot.Prints, slot.Picture);
        Taught?.Invoke(name);
        Clear($"✔ Kaydedildi: bot \"{name}\" eşyasını artık resminden tanıyor.");
        _state.ForeColor = Theme.Green;
    }

    private void Clear(string text)
    {
        (_seen, _seenName) = (null, null);
        _picture.Image = null;
        _ask.Text = "";
        _state.Text = text;
        _state.ForeColor = Theme.Muted;
        _yes.Visible = _no.Visible = false;
    }
}
