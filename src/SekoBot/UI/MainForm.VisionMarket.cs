using SekoBot.Bot;
using SekoBot.Vision;

namespace SekoBot.UI;

/// <summary>
/// GÖRÜNTÜ mode's PAZAR page (2026-12-12): the shops read from the screen (<see cref="StallBook"/>), every item with its
/// price, searchable; "Dükkânı oku" (the start key too) reads the shop open in the game.
/// </summary>
internal sealed partial class MainForm
{
    private Panel _visionMarketDash = null!;
    private Label _vmState = null!, _vmCounts = null!;
    private TextBox _vmSearch = null!;
    private ListView _vmItems = null!;
    private ListBox _vmLast = null!;
    private DateTime _vmShownAt = DateTime.MinValue;
    private int _vmShownCount = -1;

    /// <summary>The market page shown: GÖRÜNTÜ's own or the memory market watch.</summary>
    private Panel MarketDash => Vision ? _visionMarketDash : _marketDash;

    private void BuildVisionMarket(Rectangle bounds)
    {
        _visionMarketDash = new Panel { Bounds = bounds, BackColor = Theme.Background, Visible = false };
        Controls.Add(_visionMarketDash);
        var card = new Card { Bounds = new Rectangle(0, 0, 760, 480), Caption = "PAZAR · DÜKKÂN FİYATLARI" };
        _visionMarketDash.Controls.Add(card);
        _vmState = Theme.Label(card, "", new Rectangle(18, 36, 724, 40), 9.5f, Theme.Text, FontStyle.Bold);
        _vmCounts = Theme.Label(card, "", new Rectangle(18, 76, 724, 18), 8.5f, Theme.Muted);
        Theme.Label(card, "Ara:", new Rectangle(18, 96, 40, 24), 9f, Theme.Muted);
        // In a rounded dark box like every other text box (the plain one had a white frame).
        _vmSearch = new TextBox { BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f) };
        _vmSearch.TextChanged += (_, _) => ShowVisionMarket(force: true);
        card.Controls.Add(new Field(_vmSearch) { Bounds = new Rectangle(60, 93, 250, 28) });
        var excel = Theme.Button(card, "📄  Excel", new Rectangle(386, 92, 172, 30), Theme.Secondary, Theme.SecondaryHover);
        excel.Click += (_, _) =>
        {
            string csv = Path.ChangeExtension(StallBook.DefaultFile, ".csv");
            if (File.Exists(csv)) OpenFile(csv); else WriteLog("Henüz okunan dükkân yok.");
        };
        var folder = Theme.Button(card, "📂  Klasör", new Rectangle(570, 92, 172, 30), Theme.Secondary, Theme.SecondaryHover);
        folder.Click += (_, _) => { Directory.CreateDirectory(Path.GetDirectoryName(StallBook.DefaultFile)!); OpenFile(Path.GetDirectoryName(StallBook.DefaultFile)!); };
        _vmItems = new ListView
        {
            Bounds = new Rectangle(14, 132, 732, 334),
            View = View.Details,
            FullRowSelect = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            Font = new Font("Segoe UI", 8.5f),
            OwnerDraw = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        _vmItems.DrawColumnHeader += (_, e) =>
        {
            using var back = new SolidBrush(Theme.Surface);
            e.Graphics.FillRectangle(back, e.Bounds);
            var flags = (e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left) |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            using var font = new Font("Segoe UI", _vmItems.Font.Size * 0.94f, FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text, font, e.Bounds with { X = e.Bounds.X + 4, Width = e.Bounds.Width - 8 }, Theme.Muted, flags);
        };
        _vmItems.DrawItem += (_, e) => e.DrawDefault = true;
        _vmItems.DrawSubItem += (_, e) => e.DrawDefault = true;
        _vmItems.Columns.Add("Eşya", 190);
        _vmItems.Columns.Add("Fiyat (Yang)", 110, HorizontalAlignment.Right);
        _vmItems.Columns.Add("Satıcı", 110);
        _vmItems.Columns.Add("Efsunlar", 250);
        _vmItems.Columns.Add("Okundu", 60);
        card.Controls.Add(_vmItems);
        // The bonuses' column to the list's right edge (past the last column the header is drawn white).
        void Fit()
        {
            int others = 0;
            for (int i = 0; i < _vmItems.Columns.Count; i++)
                if (i != 3)
                    others += _vmItems.Columns[i].Width;
            _vmItems.Columns[3].Width = Math.Max(80, _vmItems.ClientSize.Width - others);
        }
        _vmItems.ClientSizeChanged += (_, _) => Fit();
        _vmItems.HandleCreated += (_, _) => Fit();
        Theme.DarkScrollBars(_vmItems);

        var lastCard = new Card { Bounds = new Rectangle(770, 0, 386, 480), Caption = "SON OKUNAN DÜKKÂN", Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
        _visionMarketDash.Controls.Add(lastCard);
        _vmLast = new ListBox
        {
            Bounds = new Rectangle(14, 42, 358, 424), BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 9f), IntegralHeight = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        Rows.Style(_vmLast);
        lastCard.Controls.Add(_vmLast);
        Theme.DarkScrollBars(_vmLast);
    }

    /// <summary>The page's numbers and list (the list only when the book changed or the search did).</summary>
    private void ShowVisionMarket(bool force = false)
    {
        var e = _engine;
        var book = StallBook.Shared;
        _vmState.Text = e?.ReadingStall == true ? e.StallStatus
            : e?.StallStatus is { Length: > 0 } said ? said
            : $"Oyunda sinematik modu aç (Esc menüsü), pazarda dur, \"Pazarı oku\"ya ({StartKey}) bas: ekrandaki tezgâhlar en yakından başlayarak açılıp her eşyanın fiyatı okunur. Açık bir dükkân varsa yalnız o okunur.";
        _vmState.ForeColor = e?.ReadingStall == true ? Theme.Green : Theme.Text;
        _vmCounts.Text = $"{book.Shops} dükkân · {book.Items} eşya okundu" +
                         (book.Last is { } last ? $" · son: {(last.Owner.Length > 0 ? last.Owner : "?")} {last.Seen:HH:mm}" : "");
        if (!force && book.Items == _vmShownCount && DateTime.Now - _vmShownAt < TimeSpan.FromMinutes(1))
            return;
        _vmShownCount = book.Items;
        _vmShownAt = DateTime.Now;
        var list = book.Find(_vmSearch.Text);
        _vmItems.BeginUpdate();
        _vmItems.Items.Clear();
        foreach (var l in list.Take(2000))
            _vmItems.Items.Add(new ListViewItem([l.Name + (l.Count > 1 ? $" ×{l.Count}" : ""), l.Price.ToString("N0"), l.Owner, l.Bonuses,
                l.Seen.Date == DateTime.Today ? l.Seen.ToString("HH:mm") : l.Seen.ToString("dd.MM")]));
        _vmItems.EndUpdate();
        _vmLast.BeginUpdate();
        _vmLast.Items.Clear();
        if (book.Last is { } shop)
        {
            _vmLast.Items.Add($"{(shop.Owner.Length > 0 ? shop.Owner : "Satıcı okunamadı")}{(shop.Level > 0 ? $" (Lv.{shop.Level})" : "")} · {shop.Seen:HH:mm}");
            foreach (var i in shop.Items.OrderByDescending(i => i.Price))
                _vmLast.Items.Add($"{i.Name}{(i.Count > 1 ? $" ×{i.Count}" : "")} — {i.Price:N0}");
        }
        else
            _vmLast.Items.Add("Henüz dükkân okunmadı (Pazarı oku · F10).");
        _vmLast.EndUpdate();
    }

    /// <summary>The start key / button on GÖRÜNTÜ's market page: reads the open shop (or stops the reading).</summary>
    private void ToggleStallRead()
    {
        if (_engine == null)
        {
            WriteLog("Önce oyun açık olmalı.");
            return;
        }
        if (_engine.ReadingStall)
            _engine.StopStallRead();
        else if (!_engine.StartStallRead(out string error))
            WriteLog("🛒 " + error);
        UpdateControls();
        UpdateStats();
    }
}
