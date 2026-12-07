using System.Data;
using System.Text.Json;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>
/// GÖRÜNTÜ mode's item list (the user: "tüm itemlerin isimlerini zaten bilmiyor muyuz? ordan seçim paneli olsa"):
/// every item of the saved item data, one row per name without its "+N", searched by name and filtered by type; the
/// user ticks "Bırak" (left in the bag: neither thrown nor sold), "Sat" (always sold) or "At" (always thrown). "Sadece
/// botun aldıkları" shows the items the bot has met (sold at the seller, or their picture learnt).
/// </summary>
internal sealed class VisionItemListForm : Form
{
    private const string Stay = "Bırak", Sell = "Sat", Throw = "At";
    private readonly BotProfile _profile;
    private readonly DataTable _table = new();
    private readonly DataGridView _grid;
    private readonly TextBox _search;
    private readonly ComboBox _type;
    private readonly CheckBox _onlyTicked, _onlyMet;
    private readonly Label _count;

    public VisionItemListForm(BotProfile profile)
    {
        _profile = profile;
        Text = "Eşya listesi — çantada bırak / sat / at";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(860, 620);
        MinimumSize = new Size(680, 420);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);

        if (ItemBook.Count == 0)
            ItemBook.Load(Path.Combine(ProfileStore.Directory, "esya-bilgisi.json"));

        _table.Columns.Add(Stay, typeof(bool));
        _table.Columns.Add(Sell, typeof(bool));
        _table.Columns.Add(Throw, typeof(bool));
        _table.Columns.Add("Ad", typeof(string));
        _table.Columns.Add("Tür", typeof(string));
        _table.Columns.Add("Satış", typeof(string));
        _table.Columns.Add("Kurala göre", typeof(string)); // what the bot does with it by the settings, unticked
        _table.Columns.Add("Gördü", typeof(bool)); // hidden: the bot has met it
        var stay = Keys(profile.VisionStayItems);
        var sell = Keys(profile.VisionSellItems);
        var thrown = Keys(profile.VisionThrowItems);
        var met = Met();
        // Leftovers in the game's data (empty names, text in another code page) are left out.
        foreach (var group in ItemBook.All().Where(i => ItemListForm.Readable(i.Name))
                     .GroupBy(i => (Name: VisionIconBook.Base(i.Name), Type: ItemListForm.TypeName(i)))
                     .OrderBy(g => g.Key.Name, StringComparer.CurrentCulture).ThenBy(g => g.Key.Type))
        {
            var items = group.OrderBy(i => i.Vnum).ToList();
            string key = Key(group.Key.Name);
            // The seller's price seen there, else the saved item data's.
            long? seen = items.Select(i => VisionPriceBook.Price(i.Name)).FirstOrDefault(p => p != null);
            int low = items.Min(i => i.Sell), high = items.Max(i => i.Sell);
            string price = seen is long sure ? $"{sure:N0}" : low == high ? $"{low:N0}" : $"{low:N0}–{high:N0}";
            _table.Rows.Add(stay.Contains(key), sell.Contains(key), thrown.Contains(key), group.Key.Name, group.Key.Type, price,
                Now(items[0]), met.Contains(key));
        }

        Theme.Label(this, "Ara:", new Rectangle(12, 12, 40, 26), 9f, Theme.Muted);
        _search = new TextBox { Bounds = new Rectangle(52, 12, 220, 26), BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
        _search.TextChanged += (_, _) => Filter();
        Controls.Add(_search);
        _type = new ComboBox
        {
            Bounds = new Rectangle(282, 12, 150, 26), DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat,
        };
        _type.Items.Add("Hepsi");
        _type.Items.AddRange(_table.Rows.Cast<DataRow>().Select(r => (string)r["Tür"]).Distinct().Order().Cast<object>().ToArray());
        _type.SelectedIndex = 0;
        _type.SelectedIndexChanged += (_, _) => Filter();
        Controls.Add(_type);
        _onlyMet = new CheckBox { Text = "Sadece botun aldıkları", Bounds = new Rectangle(442, 12, 160, 26), ForeColor = Theme.Text, BackColor = BackColor, Checked = met.Count > 0 };
        _onlyMet.CheckedChanged += (_, _) => Filter();
        Controls.Add(_onlyMet);
        _onlyTicked = new CheckBox { Text = "Sadece işaretliler", Bounds = new Rectangle(606, 12, 130, 26), ForeColor = Theme.Text, BackColor = BackColor };
        _onlyTicked.CheckedChanged += (_, _) => Filter();
        Controls.Add(_onlyTicked);
        _count = Theme.Label(this, "", new Rectangle(12, 40, 836, 18), 8f, Theme.Muted);

        _grid = new DataGridView
        {
            Bounds = new Rectangle(12, 62, 836, 494),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            DataSource = _table,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Theme.Inset,
            BorderStyle = BorderStyle.None,
            GridColor = Theme.Border,
            EnableHeadersVisualStyles = false,
        };
        _grid.DefaultCellStyle.BackColor = Theme.Inset;
        _grid.DefaultCellStyle.ForeColor = Theme.Text;
        _grid.DefaultCellStyle.SelectionBackColor = Theme.Secondary;
        _grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Surface;
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Muted;
        _grid.DataBindingComplete += (_, _) =>
        {
            foreach (DataGridViewColumn column in _grid.Columns)
                column.ReadOnly = column.Name is not (Stay or Sell or Throw);
            _grid.Columns[Stay]!.FillWeight = 11;
            _grid.Columns[Sell]!.FillWeight = 9;
            _grid.Columns[Throw]!.FillWeight = 8;
            _grid.Columns["Ad"]!.FillWeight = 56;
            _grid.Columns["Tür"]!.FillWeight = 24;
            _grid.Columns["Satış"]!.FillWeight = 18;
            _grid.Columns["Kurala göre"]!.FillWeight = 22;
            _grid.Columns["Gördü"]!.Visible = false;
        };
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) => Ticked(e.RowIndex, e.ColumnIndex);
        Controls.Add(_grid);

        Theme.Label(this, "Bırak: çantada kalır, ne atılır ne satılır (etkinlik eşyaları için). Sat: değeri ne olursa olsun satılır. At: çanta dolunca " +
            "atılır. İşaretsizler ayarlardaki kurala göre (\"Kurala göre\" sütunu). Her satır +0, +1, +2… hepsini kapsar. Satış: satıcının verdiği " +
            "(satıcıda görüldüyse o, yoksa kayıtlı bilgi).", new Rectangle(12, 562, 680, 52), 8.5f, Theme.Muted,
            FontStyle.Regular, ContentAlignment.TopLeft).Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        var close = Theme.Button(this, "Kaydet ve kapat", new Rectangle(708, 572, 140, 30), Theme.Primary, Theme.PrimaryHover);
        close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        close.Click += (_, _) => Close();
        FormClosing += (_, _) => Save();
        Filter();
    }

    private static string Key(string name) => VisionItems.Plain(VisionIconBook.Base(name));

    private static HashSet<string> Keys(IEnumerable<string> names) => [.. names.Select(Key)];

    /// <summary>What the bot does with the item as the settings stand (its lists left out).</summary>
    private string Now(ItemInfo item)
    {
        var bare = new BotProfile
        {
            VisionKeepMinValue = _profile.VisionKeepMinValue, VisionKeepMaterials = _profile.VisionKeepMaterials,
            VisionOtherItems = _profile.VisionOtherItems,
        };
        var v = VisionItems.Judge(item.Name, bare);
        return VisionItems.IsPotion(item) ? "içilir" : v.Stay ? "bırakılır" : v.Throw ? "atılır" : "satılır";
    }

    /// <summary>The items the bot has met: sold at the seller, or their picture learnt.</summary>
    private static HashSet<string> Met()
    {
        var met = new HashSet<string>();
        foreach (var name in VisionPriceBook.KnownNames())
            met.Add(Key(name));
        try
        {
            string file = Path.Combine(ProfileStore.Directory, "gorunum-esya-resimleri.json");
            if (File.Exists(file))
                using (var doc = JsonDocument.Parse(File.ReadAllText(file)))
                    foreach (var entry in doc.RootElement.EnumerateArray())
                        if (entry.TryGetProperty("Name", out var name) && name.GetString() is { } n)
                            met.Add(Key(n));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return met;
    }

    private bool _ticking;

    /// <summary>One choice a row: ticking one clears the others.</summary>
    private void Ticked(int rowIndex, int columnIndex)
    {
        if (_ticking || rowIndex < 0 || columnIndex < 0)
            return;
        string column = _grid.Columns[columnIndex].Name;
        if (column is not (Stay or Sell or Throw))
            return;
        if (_grid.Rows[rowIndex].DataBoundItem is not DataRowView view)
            return;
        var row = view.Row;
        if ((bool)row[column])
        {
            _ticking = true;
            foreach (var other in new[] { Stay, Sell, Throw }.Where(c => c != column))
                row[other] = false;
            _ticking = false;
        }
        UpdateCount();
    }

    private void Filter()
    {
        var parts = new List<string>();
        string text = _search.Text.Trim().Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("*", "[*]");
        if (text.Length > 0)
            parts.Add($"Ad LIKE '%{text}%'");
        if (_type.SelectedIndex > 0)
            parts.Add($"Tür = '{((string)_type.SelectedItem!).Replace("'", "''")}'");
        if (_onlyTicked.Checked)
            parts.Add($"({Stay} = true OR {Sell} = true OR {Throw} = true)");
        if (_onlyMet.Checked)
            parts.Add("Gördü = true");
        _table.DefaultView.RowFilter = string.Join(" AND ", parts.Select(p => "(" + p + ")"));
        UpdateCount();
    }

    private void UpdateCount()
    {
        int Count(string column) => _table.Rows.Cast<DataRow>().Count(r => (bool)r[column]);
        _count.Text = $"{_table.DefaultView.Count} / {_table.Rows.Count} eşya gösteriliyor · bırak {Count(Stay)} · sat {Count(Sell)} · at {Count(Throw)}";
    }

    private void Save()
    {
        _grid.EndEdit();
        List<string> Picked(string column) => [.. _table.Rows.Cast<DataRow>().Where(r => (bool)r[column]).Select(r => (string)r["Ad"]).Distinct()];
        _profile.VisionStayItems = Picked(Stay);
        _profile.VisionSellItems = Picked(Sell);
        _profile.VisionThrowItems = Picked(Throw);
    }
}
