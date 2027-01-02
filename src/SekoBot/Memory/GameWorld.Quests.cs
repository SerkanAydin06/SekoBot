namespace SekoBot.Memory;

/// <summary>A quest of the character as the game keeps it: the mob to kill and its two counts, whose meaning the field names
/// don't tell ("defeatCount" and "defeatMob").</summary>
internal sealed record QuestView(int Id, int MobId, string Name, int DefeatCount, int DefeatMob, string Status);

/// <summary>The quests shown in the game's quest list (only ever read; the list doesn't have to be open).</summary>
internal sealed partial class GameWorldReader
{
    /// <summary>TMap&lt;int, Object&gt; element: the key (padded to 8), the pointer, the hash links.</summary>
    private const int ObjectMapStride = 0x18;

    /// <summary>Null: not in the game or not readable; empty: no quest.</summary>
    public List<QuestView>? ReadQuests()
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
            if (!MemoryReads.IsPointer(ui) || FindPath(Pointer(ui + ObjClass), "WBP_QuestingInfoPanel") is not int panelAt)
                return null;
            long panel = Pointer(ui + panelAt), panelClass = Pointer(panel + ObjClass);
            if (!MemoryReads.IsPointer(panel) || ClassName(panelClass) != "WBP_QuestingInfoPanel_C" || FindPath(panelClass, "Boxes") is not int boxesAt)
                return null;
            var quests = new List<QuestView>();
            foreach (long value in SkillValues(panel + boxesAt, ObjectMapStride))
            {
                long box = Pointer(value), boxClass = Pointer(box + ObjClass);
                if (!MemoryReads.IsPointer(box) || ClassName(boxClass) != "gorevBox_C" || FindPath(boxClass, "iq") is not int at)
                    continue;
                int Number(string field) => FindPath(boxClass, "iq." + field) is int o ? Int32(box + o) ?? -1 : -1;
                string Words(string field) => FindPath(boxClass, "iq." + field) is int o ? ReadFString(box + o, 64).Trim() : "";
                if (Int32(box + at) is int id and > 0)
                    quests.Add(new QuestView(id, Number("mob_id"), Words("Name"), Number("defeatCount"), Number("defeatMob"), Words("Status")));
            }
            return quests;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }
}
