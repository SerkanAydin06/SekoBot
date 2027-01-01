using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>
/// GÖRÜNTÜ mode: the items the bot has learnt by their pictures, each with the picture kept, for the user to check
/// (the user: "kaydedilen eşyaları görebileceğim bi yer var mı? hangi eşyaları kaydetmiş doğru mu diye bakıcam"). A
/// wrong one is forgotten with "Sil": learnt again the next times its name is read.
/// </summary>
internal sealed class VisionLearntForm : Form
{
    private const string Picture = "Resim", Name_ = "Eşya", State = "Durum", Remove = "Sil";
    private readonly VisionIconBook _book;
    private readonly DataGridView _grid;
    private readonly Label _count;
    private readonly List<Bitmap> _thumbs = [];

    /// <summary>A forgotten item (its name): told in the log.</summary>
    public Action<string>? Forgot { get; init; }

    public VisionLearntForm(VisionIconBook book)
    {
        _book = book;
        Text = "Tanınan eşyalar — resminden bilinenler";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 620);
        MinimumSize = new Size(520, 400);
        BackColor = Theme.Background;
        Load += (_, _) => Fx.Polish(this);
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);

        Theme.Label(this, "Bot bu eşyaları çantadaki resminden tanıyor. Resim ile ad uyuşmuyorsa \"Sil\"e bas: bot onu unutur, " +
            "adını bir sonraki okuyuşlarında yeniden öğrenir.", new Rectangle(12, 10, 616, 38), 9f, Theme.Muted,
            FontStyle.Regular, ContentAlignment.TopLeft).Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _count = Theme.Label(this, "", new Rectangle(12, 50, 616, 18), 8f, Theme.Muted);

        _grid = new DataGridView
        {
            Bounds = new Rectangle(12, 72, 616, 492),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            ReadOnly = true,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Theme.Inset,
            BorderStyle = BorderStyle.None,
            GridColor = Theme.Border,
            EnableHeadersVisualStyles = false,
            RowTemplate = { Height = 52 },
        };
        _grid.DefaultCellStyle.BackColor = Theme.Inset;
        _grid.DefaultCellStyle.ForeColor = Theme.Text;
        _grid.DefaultCellStyle.SelectionBackColor = Theme.Secondary;
        _grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Surface;
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Muted;
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Surface;
        _grid.Columns.Add(new DataGridViewImageColumn
        {
            Name = Picture, HeaderText = Picture, ImageLayout = DataGridViewImageCellLayout.Zoom, FillWeight = 12,
            DefaultCellStyle = { NullValue = null, BackColor = Color.FromArgb(14, 17, 22) },
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = Name_, HeaderText = Name_, FillWeight = 44 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = State, HeaderText = State, FillWeight = 44, DefaultCellStyle = { WrapMode = DataGridViewTriState.True } });
        _grid.Columns.Add(new DataGridViewButtonColumn
        {
            Name = Remove, HeaderText = "", Text = "Sil", UseColumnTextForButtonValue = true, FillWeight = 12,
            FlatStyle = FlatStyle.Flat, DefaultCellStyle = { ForeColor = Theme.Red },
        });
        _grid.CellContentClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != _grid.Columns[Remove]!.Index)
                return;
            if (_grid.Rows[e.RowIndex].Cells[Name_].Value is not string name)
                return;
            if (_book.Forget(name))
                Forgot?.Invoke(name);
            Fill();
        };
        Controls.Add(_grid);

        var close = Theme.Button(this, "Kapat", new Rectangle(508, 576, 120, 30), Theme.Primary, Theme.PrimaryHover);
        close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        close.Click += (_, _) => Close();
        FormClosed += (_, _) => _thumbs.ForEach(t => t.Dispose());
        Fill();
    }

    /// <summary>A picture file's plain name back to the item's name (the saved item data's).</summary>
    private static string? NameOf(string plain)
    {
        if (ItemBook.Count == 0)
            ItemBook.Load(Path.Combine(Config.ProfileStore.Directory, "esya-bilgisi.json"));
        return ItemBook.All().Select(i => VisionIconBook.Base(i.Name)).FirstOrDefault(n => VisionItems.Plain(n) == plain);
    }

    private void Fill()
    {
        int top = _grid.FirstDisplayedScrollingRowIndex;
        _grid.Rows.Clear();
        _thumbs.ForEach(t => t.Dispose());
        _thumbs.Clear();
        var learnt = _book.Learnt(NameOf);
        foreach (var (name, prints, hasPicture, waiting) in learnt)
        {
            Bitmap? thumb = null;
            if (hasPicture && _book.Picture(name) is { } kept)
                _thumbs.Add(thumb = new Bitmap(kept));
            string state = prints > 0 ? "resminden tanınıyor" + (hasPicture ? "" : " (resmi yakında kaydedilir)")
                : waiting ? "adı bir kez okundu; bir kez daha okununca tanınacak"
                : "eski kayıttan resmi var; adı iki kez okununca tanınacak";
            _grid.Rows.Add(thumb!, name, state);
        }
        _count.Text = learnt.Count == 0 ? "Henüz öğrenilen eşya yok: bot çantadaki eşyaların adını okudukça burada görünür."
            : $"{learnt.Count} eşya · resminden tanınan {learnt.Count(l => l.Prints > 0)} · bir kez okunan {learnt.Count(l => l.Waiting)}";
        if (top >= 0 && top < _grid.Rows.Count)
            _grid.FirstDisplayedScrollingRowIndex = top;
    }
}
