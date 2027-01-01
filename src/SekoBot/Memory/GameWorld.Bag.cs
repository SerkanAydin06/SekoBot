using System.Text;

namespace SekoBot.Memory;

/// <summary>The inventory window (where its slots and buttons are drawn), for throwing items away and selling.</summary>
internal sealed partial class GameWorldReader
{
    // ── The inventory window, for throwing items away ──

    /// <summary>UWidget → its Slate widget (TSharedPtr; not reflected, found in the game: 0xE0).</summary>
    private const int SlateWidget = 0xE0;
    /// <summary>The Slate widget's last geometry in the window: size (2 floats), scale, top-left (2 floats).</summary>
    private const int SlateGeometry = 0xA8;
    private const int SlotsPerPage = 48;

    /// <summary>
    /// Where a widget was last drawn, in the game window's client pixels (Unreal keeps this on its
    /// Slate widget: seen matching the window exactly). Null when it can't be read or looks wrong.
    /// </summary>
    private Rectangle? DrawnAt(long widget)
    {
        long slate = Pointer(widget + SlateWidget);
        if (!MemoryReads.IsPointer(slate))
            return null;
        var bytes = new byte[20];
        if (!_memory.Read(slate + SlateGeometry, bytes, bytes.Length))
            return null;
        float w = BitConverter.ToSingle(bytes, 0), h = BitConverter.ToSingle(bytes, 4), scale = BitConverter.ToSingle(bytes, 8);
        float x = BitConverter.ToSingle(bytes, 12), y = BitConverter.ToSingle(bytes, 16);
        if (!(scale is > 0.05f and < 10) || !(w is > 1 and < 20000) || !(h is > 1 and < 20000) ||
            !(x is > -100 and < 20000) || !(y is > -100 and < 20000))
            return null;
        return new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w * scale), (int)Math.Round(h * scale));
    }

    /// <summary>
    /// A button of the item menu (its middle), when drawn: since the game's update of 2026-11-20 an icon in
    /// the box <paramref name="box"/> (atBB: throw away, satBB: sell; 33×33, in a row over the item), the
    /// old text button <paramref name="old"/> kept but drawn nowhere (0×0) — so the old one only when it is drawn.
    /// </summary>
    private Point? MenuButton(long menu, long menuClass, string box, string old, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        foreach (string name in new[] { box, old })
        {
            long widget = Pointer(menu + Offset(menuClass, "pop_equp_C", name));
            if (Showing(widget) && DrawnAt(widget) is { Width: > 4, Height: > 4 } r)
            {
                bounds = r;
                return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            }
        }
        return null;
    }

    private bool Showing(long widget) =>
        MemoryReads.IsPointer(widget) && Byte(widget + Offset(Pointer(widget + ObjClass), "Widget", "Visibility")) is byte v && v is not (1 or 2);

    /// <summary>
    /// The inventory window as it is drawn now (read on demand, while throwing items away): the
    /// page showing, the page buttons, each item with its slot, and the "Evet" of the drop question.
    /// </summary>
    /// <summary>The character's name (read every few seconds); empty until known.</summary>
    public string CharacterName { get; private set; } = "";
    private DateTime _nameReadAt = DateTime.MinValue, _nameMapAt = DateTime.MinValue;
    private string _nameMap = "";

    public BagLayout? ReadBagLayout()
    {
        try
        {
            if (!_located)
                return null;
            long instance = Pointer(_moduleBase + _gameInstance);
            long instanceClass = Pointer(instance + ObjClass);
            if (ClassName(instanceClass) != "m2data_C")
                return null;
            long ui = Pointer(instance + Offset(instanceClass, "m2data_C", "uiMain"));
            if (!MemoryReads.IsPointer(ui))
                return null;
            long inventory = Pointer(ui + Offset(Pointer(ui + ObjClass), "UI_C", "inventory"));
            long inventoryClass = Pointer(inventory + ObjClass);
            if (!MemoryReads.IsPointer(inventory) || ClassName(inventoryClass) != "inventory_C")
                return null;

            bool open = Showing(inventory);
            var window = open ? DrawnAt(inventory) ?? Rectangle.Empty : Rectangle.Empty;
            var items = new List<BagSlotView>();
            int showing = -1;
            for (int page = 0; page < 4; page++)
            {
                long box = Pointer(inventory + Offset(inventoryClass, "inventory_C", $"invitems{page + 1}"));
                if (!MemoryReads.IsPointer(box))
                    continue;
                // A page that isn't showing keeps its old geometry (seen): only the showing page counts.
                bool shown = open && Showing(box);
                if (shown)
                    showing = page;
                long slots = box + Offset(Pointer(box + ObjClass), "PanelWidget", "Slots");
                long data = Pointer(slots);
                int count = Int32(slots + 8) ?? 0;
                if (!MemoryReads.IsPointer(data) || count is <= 0 or > 256)
                    continue;
                for (int i = 0; i < count; i++)
                {
                    long panelSlot = Pointer(data + i * 8L);
                    if (!MemoryReads.IsPointer(panelSlot))
                        continue;
                    long widget = Pointer(panelSlot + Offset(Pointer(panelSlot + ObjClass), "PanelSlot", "Content"));
                    long cls = Pointer(widget + ObjClass);
                    if (!MemoryReads.IsPointer(widget) || ClassName(cls) != "slot_C")
                        continue;
                    int slot = Int32(widget + Offset(cls, "slot_C", "slotid")) ?? 0;
                    int itemAt = Offset(cls, "slot_C", "slotItem");
                    int vnum = Int32(widget + itemAt) ?? 0, amount = Int32(widget + itemAt + 4) ?? 0;
                    if (slot < CharacterProgress.FirstBagSlot || vnum <= 0 || amount <= 0)
                        continue;
                    var rect = shown ? DrawnAt(widget) ?? Rectangle.Empty : Rectangle.Empty;
                    items.Add(new BagSlotView(slot, vnum, amount, (slot - CharacterProgress.FirstBagSlot) / SlotsPerPage, rect));
                }
            }

            // The page buttons are four "invButton" fields; their order in memory isn't the order on
            // screen (seen), so they are sorted left to right.
            var pageBounds = new List<Rectangle>();
            if (!_widgetFields.TryGetValue(inventoryClass, out var inventoryFields))
                _widgetFields[inventoryClass] = inventoryFields = ObjectFields(inventoryClass);
            if (open)
                foreach (var (name, offset) in inventoryFields)
                {
                    if (!name.StartsWith("invButton", StringComparison.Ordinal))
                        continue;
                    long button = Pointer(inventory + offset);
                    if (Showing(button) && DrawnAt(button) is { } r)
                        pageBounds.Add(r);
                }
            pageBounds.Sort((a, b) => (a.X + a.Width / 2).CompareTo(b.X + b.Width / 2));
            var buttons = pageBounds.Select(r => new Point(r.X + r.Width / 2, r.Y + r.Height / 2)).ToArray();

            // "Throw this item away?": m2data.dropWindow (a msgbox_C) with its "evet" button.
            Point? confirm = null;
            Rectangle confirmBounds = Rectangle.Empty, dropBounds = Rectangle.Empty;
            long question = Pointer(instance + Offset(instanceClass, "m2data_C", "dropWindow"));
            if (Showing(question) && ClassName(Pointer(question + ObjClass)) == "msgbox_C")
            {
                long yes = Pointer(question + Offset(Pointer(question + ObjClass), "msgbox_C", "evet"));
                if (Showing(yes) && DrawnAt(yes) is { } r)
                {
                    confirmBounds = r;
                    confirm = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                }
            }
            // Any other question showing (m2data.MsgBoxShowing, msgbox_C each: "Sell this item?" after "Sat",
            // seen in the game): the newest one's "evet".
            Point? otherConfirm = null;
            Rectangle otherConfirmBounds = Rectangle.Empty, sellBounds = Rectangle.Empty;
            long boxes = instance + Offset(instanceClass, "m2data_C", "MsgBoxShowing");
            long boxData = Pointer(boxes);
            int boxCount = Int32(boxes + 8) ?? 0;
            for (int i = Math.Min(boxCount, 8) - 1; i >= 0 && otherConfirm == null && MemoryReads.IsPointer(boxData); i--)
            {
                long box = Pointer(boxData + i * 8L);
                if (!Showing(box) || ClassName(Pointer(box + ObjClass)) != "msgbox_C")
                    continue;
                long yes = Pointer(box + Offset(Pointer(box + ObjClass), "msgbox_C", "evet"));
                if (Showing(yes) && DrawnAt(yes) is { } r)
                {
                    otherConfirmBounds = r;
                    otherConfirm = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                }
            }
            // One click on an item opens its menu (UI_C.pop_weaponArmor, a pop_equp_C, for every item
            // seen): "Yere at" there asks the same question as dragging the item out.
            long menu = Pointer(ui + Offset(Pointer(ui + ObjClass), "UI_C", "pop_weaponArmor"));
            long menuClass = Pointer(menu + ObjClass);
            bool menuKnown = MemoryReads.IsPointer(menu) && ClassName(menuClass) == "pop_equp_C";
            Point? dropButton = null, sellButton = null;
            int menuSlot = -1;
            if (menuKnown && open && Showing(menu))
            {
                dropButton = MenuButton(menu, menuClass, "atBB", "yeret", out dropBounds);
                // "Sat" shows only next to a market NPC (seen in the game).
                sellButton = MenuButton(menu, menuClass, "satBB", "sat", out sellBounds);
                menuSlot = Int32(menu + Offset(menuClass, "pop_equp_C", "slotid")) ?? -1;
            }
            // A market NPC's shop window (m2data.shopWindow, seen: shopId 9001 with "Al" / "Sat").
            int npcShop = 0;
            long shopWindow = Pointer(instance + Offset(instanceClass, "m2data_C", "shopWindow"));
            long shopClass = Pointer(shopWindow + ObjClass);
            if (MemoryReads.IsPointer(shopWindow) && ClassName(shopClass) == "shopWindow_C" && Showing(shopWindow))
                npcShop = Int32(shopWindow + Offset(shopClass, "shopWindow_C", "shopId")) ?? 0;
            return new BagLayout(open, window, showing, buttons, items, confirm, menuKnown, dropButton, menuSlot, sellButton, npcShop, otherConfirm, dropBounds, confirmBounds, sellBounds, otherConfirmBounds, pageBounds);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private bool IsWidget(long cls)
    {
        if (_isWidget.TryGetValue(cls, out bool widget))
            return widget;
        long c = cls;
        for (int depth = 0; depth < 12 && MemoryReads.IsPointer(c) && !widget; depth++, c = Pointer(c + StructSuper))
            widget = ClassName(c) == "Widget";
        _isWidget[cls] = widget;
        return widget;
    }

    /// <summary>
    /// The death window ("reSpawn"): after it opens, "wait" counts down (the window appearing),
    /// then "Timer" counts down from 12; at 0 "Burada yeniden başla" can be clicked (seen in the game).
    /// </summary>
    private double? ReviveIn(long ui)
    {
        if (!MemoryReads.IsPointer(ui))
            return null;
        long window = Pointer(ui + Offset(Pointer(ui + ObjClass), "UI_C", "reSpawn"));
        if (!MemoryReads.IsPointer(window))
            return null;
        long cls = Pointer(window + ObjClass);
        if (Byte(window + Offset(cls, "Widget", "Visibility")) is not byte visibility || visibility is 1 or 2)
            return null;
        if (Float(window + Offset(cls, "reSpawn_C", "Timer")) is not double timer ||
            Float(window + Offset(cls, "reSpawn_C", "wait")) is not double wait)
            return null;
        return Math.Max(0, wait) + timer;
    }
}
