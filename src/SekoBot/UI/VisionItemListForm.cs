using System.Data;
using System.Text.Json;
using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>
/// GÖRÜNTÜ mode's item list (the user: "tüm itemlerin isimlerini zaten bilmiyor muyuz? ordan seçim paneli olsa"):
/// every item of the saved item data, one row per name without its "+N", searched by name and filtered by type; the
/// user ticks "Tut" (kept in the bag: neither thrown nor sold), "Sat" (always sold) or "At" (always thrown), one of them.
/// "Durum" says what the bot does with it now: the tick, else the settings' rule (the user: "şuan botun ayarına göre ne
/// yapılacak o yazsın"). "Sadece botun aldıkları" shows the items the bot has met (sold at the seller, or their picture learnt).
/// </summary>
internal sealed class VisionItemListForm : Form
{
    private const string Stay = "Tut", Sell = "Sat", Throw = "At", State = "Durum", Rule = "Kural";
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
        Text = "Eşya listesi — tut / sat / at";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(860, 620);
        MinimumSize = new Size(680, 420);
        BackColor = Theme.Background;
        Load += (_, _) => Fx.Polish(this);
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
        _table.Columns.Add(State, typeof(string)); // what the bot does with it now: the tick, else the rule
        _table.Columns.Add(Rule, typeof(string)); // hidden: what the settings' rule does with it, unticked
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
            var row = _table.Rows.Add(stay.Contains(key), sell.Contains(key), thrown.Contains(key), group.Key.Name, group.Key.Type, price,
                "", ByRule(items), met.Contains(key));
            ShowState(row);
        }

        Theme.Label(this, "Ara:", new Rectangle(12, 12, 40, 26), 9f, Theme.Muted);
        _search = new TextBox { BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None };
        StayingHint.Give(_search, "Eşya adı");
        _search.TextChanged += (_, _) => Filter();
        Controls.Add(new Field(_search) { Bounds = new Rectangle(52, 11, 220, 28) });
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
        _onlyMet = new Toggle { Text = "Sadece botun aldıkları", Bounds = new Rectangle(442, 12, 160, 26), ForeColor = Theme.Text, BackColor = BackColor, Checked = met.Count > 0 };
        _onlyMet.CheckedChanged += (_, _) => Filter();
        Controls.Add(_onlyMet);
        _onlyTicked = new Toggle { Text = "Sadece işaretliler", Bounds = new Rectangle(606, 12, 130, 26), ForeColor = Theme.Text, BackColor = BackColor };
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
            foreach (var tick in new[] { Stay, Sell, Throw })
            {
                _grid.Columns[tick]!.FillWeight = 8;
                _grid.Columns[tick]!.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                _grid.Columns[tick]!.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }
            _grid.Columns["Ad"]!.FillWeight = 46;
            _grid.Columns["Tür"]!.FillWeight = 22;
            _grid.Columns["Satış"]!.FillWeight = 16;
            _grid.Columns["Satış"]!.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _grid.Columns[State]!.FillWeight = 40;
            _grid.Columns[Rule]!.Visible = false;
            _grid.Columns["Gördü"]!.Visible = false;
        };
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) => Ticked(e.RowIndex, e.ColumnIndex);
        Controls.Add(_grid);

        Theme.Label(this, "Her eşya için biri seçilir. Tut: çantada kalır, ne atılır ne satılır (etkinlik eşyaları için). Sat: değeri ne olursa olsun " +
            "satılır. At: çanta dolunca atılır. Hiçbiri seçili değilse Çanta ayarlarındaki kurala göre. \"Durum\" botun şu an ne yapacağını gösterir. " +
            "Her satır +0, +1, +2… hepsini kapsar. Satış: satıcının verdiği (satıcıda görüldüyse o, yoksa kayıtlı bilgi).", new Rectangle(12, 562, 680, 52), 8.5f, Theme.Muted,
            FontStyle.Regular, ContentAlignment.TopLeft).Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        var close = Theme.Button(this, "Kaydet ve kapat", new Rectangle(708, 572, 140, 30), Theme.Primary, Theme.PrimaryHover);
        close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        close.Click += (_, _) => Close();
        FormClosing += (_, _) => Save();
        Filter();
    }

    private static string Key(string name) => VisionItems.Plain(VisionIconBook.Base(name));

    private static HashSet<string> Keys(IEnumerable<string> names) => [.. names.Select(Key)];

    /// <summary>
    /// What the settings' rule does with the item, unticked (the item list's own ticks left out; the market not asked:
    /// a market price above the shop's can still make it sold). The upgrades of a weapon can differ: the cheap ones thrown.
    /// </summary>
    private string ByRule(List<ItemInfo> items)
    {
        var bare = new BotProfile
        {
            VisionKeepMinValue = _profile.VisionKeepMinValue, VisionKeepMaterials = _profile.VisionKeepMaterials,
            VisionOtherItems = _profile.VisionOtherItems, VisionStayNames = _profile.VisionStayNames,
            VisionKeepNames = _profile.VisionKeepNames, VisionThrowNames = _profile.VisionThrowNames,
        };
        var first = items[0];
        if (VisionItems.IsPotion(first))
            return "içilir";
        var verdicts = items.Select(i => VisionItems.Judge(i.Name, bare)).ToList();
        var v = verdicts[0];
        if (v.Stay)
            return "tutulur";
        string why = first.Type switch
        {
            "ITEM_WEAPON" or "ITEM_ARMOR" => v.Throw ? $"{_profile.VisionKeepMinValue:N0}'den ucuz" : "değerli",
            "ITEM_MATERIAL" or "ITEM_METIN" => v.Throw ? "ucuz malzeme" : "malzeme",
            _ => "diğer eşya",
        };
        // +0 thrown, +7 sold…: from which upgrade it is sold.
        int sold = verdicts.FindIndex(x => !x.Throw);
        if (v.Throw && sold > 0)
        {
            string plus = items[sold].Name.Length > VisionIconBook.Base(items[sold].Name).Length
                ? items[sold].Name[VisionIconBook.Base(items[sold].Name).Length..] : "";
            return plus.Length > 0 ? $"atılır, {plus} ve üstü satılır" : "atılır (ucuzları)";
        }
        return (v.Throw ? "atılır" : "satılır") + $" ({why})";
    }

    /// <summary>"Durum": the tick, else the rule.</summary>
    private static void ShowState(DataRow row) =>
        row[State] = (bool)row[Stay] ? "tutulur (seçimin)" : (bool)row[Sell] ? "satılır (seçimin)" : (bool)row[Throw] ? "atılır (seçimin)" : (string)row[Rule];

    /// <summary>The items the bot has met: sold at the seller, or their picture learnt.</summary>
    private static HashSet<string> Met()
    {
        var met = new HashSet<string>();
        foreach (var name in VisionPriceBook.KnownNames())
            met.Add(Key(name));
        try
        {
            foreach (string file in new[] { "gorunum-esya-resimleri.json", BotEngine.IconBookFile }.Select(f => Path.Combine(ProfileStore.Directory, f)))
            {
                if (!File.Exists(file))
                    continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                foreach (var entry in doc.RootElement.EnumerateArray())
                    if (entry.TryGetProperty("Name", out var name) && name.GetString() is { } n)
                        met.Add(Key(n));
            }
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
        ShowState(row);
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
        _count.Text = $"{_table.DefaultView.Count} / {_table.Rows.Count} eşya gösteriliyor · tut {Count(Stay)} · sat {Count(Sell)} · at {Count(Throw)}";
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
