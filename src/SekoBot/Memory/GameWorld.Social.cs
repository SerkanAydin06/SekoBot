using System.Text;

namespace SekoBot.Memory;

/// <summary>Messages, requests and events, and the private message (DM) window.</summary>
internal sealed partial class GameWorldReader
{
    // ── Messages, requests, events (read about once a second while the bot runs) ──

    // Element sizes of the game's structs (from their fields, seen in the game).
    private const int DmThreadSize = 0x60, DmMessageSize = 0x60, ProfileSize = 0x48, AskSize = 0x68, ChatSize = 0x68, EventSize = 0x30;
    private int _chatSeen = -1;

    /// <summary>
    /// Private messages, trade / party / friend requests, the game's yes-no questions, chat lines that
    /// came since the last call, the drop events and unspent points. Null when memory can't be read.
    /// </summary>
    public SocialSnapshot? ReadSocial()
    {
        try
        {
            if (!_located)
                return null;
            long instance = Pointer(_moduleBase + _gameInstance);
            long instanceClass = Pointer(instance + ObjClass);
            if (ClassName(instanceClass) != "m2data_C")
                return null;
            long loader = Pointer(instance + Offset(instanceClass, "m2data_C", "loader"));
            if (!MemoryReads.IsPointer(loader))
                return null;
            long cls = Pointer(loader + ObjClass);
            (long Data, int Count) Array(string field, int limit)
            {
                long at = loader + Offset(cls, "loader", field);
                long data = Pointer(at);
                int count = Int32(at + 8) ?? 0;
                return MemoryReads.IsPointer(data) && count > 0 && count <= limit ? (data, count) : (0, 0);
            }

            string me = ReadFString(loader + Offset(cls, "loader", "charData.playerid"), 64);

            var threads = new List<WhisperThread>();
            var (dms, dmCount) = Array("dmDatas", 200);
            for (int i = 0; i < dmCount; i++)
            {
                long thread = dms + (long)i * DmThreadSize;
                string with = ReadFString(thread + 0x10, 64);
                long messages = Pointer(thread + 0x20);
                int count = Int32(thread + 0x28) ?? 0;
                if (with.Length == 0 || !MemoryReads.IsPointer(messages) || count is < 0 or > 100_000)
                    continue;
                var last = new List<Whisper>();
                for (int k = Math.Max(0, count - 5); k < count; k++)
                {
                    long message = messages + (long)k * DmMessageSize;
                    last.Add(new Whisper(ReadFString(message + 0x10, 64), Int32(message + 0x8) ?? 0, Said(ReadFString(message + 0x20, 512))));
                }
                threads.Add(new WhisperThread(with, count, last));
            }

            // The DM window keeps the conversations (the list above is only where new ones pass through).
            long uiMain = Pointer(instance + Offset(instanceClass, "m2data_C", "uiMain"));
            if (MemoryReads.IsPointer(uiMain))
                foreach (var thread in ReadDmThreads(uiMain))
                {
                    int known = threads.FindIndex(t => string.Equals(t.With, thread.With, StringComparison.OrdinalIgnoreCase));
                    if (known < 0)
                        threads.Add(thread);
                    else if (thread.Count > threads[known].Count)
                        threads[known] = threads[known] with
                        {
                            Count = thread.Count, Level = thread.Level,
                            // The window's messages have the texts (the loader's list may not).
                            Last = thread.Last.Any(m => m.Message.Length > 0) ? thread.Last : threads[known].Last,
                        };
                }

            var requests = new List<PlayerRequest>();
            foreach (var (field, kind) in new[] { ("tradeDatas", RequestKind.Trade), ("groupWant", RequestKind.Party), ("friendRequests", RequestKind.Friend) })
            {
                var (data, count) = Array(field, 100);
                for (int i = 0; i < count; i++)
                {
                    long profile = data + (long)i * ProfileSize;
                    string name = ReadFString(profile + 0x8, 64);
                    if (name.Length > 0)
                        requests.Add(new PlayerRequest(kind, name, Int32(profile + 0x18) ?? 0));
                }
            }

            var questions = new List<GameQuestion>();
            var (asks, askCount) = Array("askBoxes", 50);
            for (int i = 0; i < askCount; i++)
            {
                long ask = asks + (long)i * AskSize;
                string text = ReadFString(ask + 0x8, 512);
                if (text.Length > 0)
                    questions.Add(new GameQuestion(Int32(ask) ?? 0, text));
            }

            // Chat: only the lines that came since the last read (the list only grows; when it
            // shrinks, it was cleared: start over from there).
            var chat = new List<ChatLine>();
            var (lines, lineCount) = Array("waitingChats", 1_000_000);
            if (_chatSeen < 0 || lineCount < _chatSeen)
                _chatSeen = lineCount;
            for (int i = Math.Max(_chatSeen, lineCount - 50); i < lineCount; i++)
            {
                long line = lines + (long)i * ChatSize;
                chat.Add(new ChatLine(Int32(line) ?? 0, ReadFString(line + 0x8, 64), Int32(line + 0x18) ?? 0, ReadFString(line + 0x20, 512)));
            }
            _chatSeen = lineCount;

            var events = new List<GameEvent>();
            var (eventData, eventCount) = Array("eventDatas", 100);
            var eventBytes = new byte[EventSize];
            for (int i = 0; i < eventCount; i++)
            {
                if (!_memory.Read(eventData + (long)i * EventSize, eventBytes, EventSize))
                    continue;
                long start = BitConverter.ToInt64(eventBytes, 0x18), end = BitConverter.ToInt64(eventBytes, 0x20);
                // Read while the game fills the list: anything.
                if (!EventTimes(start, end, DateTime.Now))
                    continue;
                events.Add(new GameEvent(BitConverter.ToInt32(eventBytes, 0), BitConverter.ToInt32(eventBytes, 8), BitConverter.ToInt32(eventBytes, 0xC),
                    BitConverter.ToInt32(eventBytes, 0x10), eventBytes[0x14] != 0, new DateTime(start), new DateTime(end)));
            }

            // The server's announcement box (UI_C.duyuruText): the last text shown there stays in it.
            // TextBlock.Text is an FText; its text data keeps the string at +0x28 (seen in the game).
            string announcement = "";
            if (MemoryReads.IsPointer(uiMain))
            {
                long box = Pointer(uiMain + Offset(Pointer(uiMain + ObjClass), "UI_C", "duyuruText"));
                if (MemoryReads.IsPointer(box))
                {
                    long text = Pointer(box + Offset(Pointer(box + ObjClass), "TextBlock", "Text"));
                    if (MemoryReads.IsPointer(text))
                        announcement = ReadFString(text + 0x28, 1000).Trim();
                }
            }

            int stat = Int32(loader + Offset(cls, "loader", "charData.waitstat")) ?? 0;
            int skill = Int32(loader + Offset(cls, "loader", "charData.waitskillstat")) ?? 0;
            return new SocialSnapshot(me, threads, requests, questions, chat, events,
                stat is >= 0 and < 10_000 ? stat : 0, skill is >= 0 and < 10_000 ? skill : 0, announcement);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Times an event can have: within two years of now, no longer than a year.</summary>
    internal static bool EventTimes(long start, long end, DateTime now) => start < end && end - start <= TimeSpan.FromDays(370).Ticks
        && start > now.AddYears(-2).Ticks && end < now.AddYears(2).Ticks;

    // ── The private message (DM) window, for answering from Telegram ──

    /// <summary>The conversations of the DM window (dmBox.dmDatass, a blueprint struct of 0x4C:
    /// its messages TArray&lt;newDm&gt; at +0x8 (count +0x10; each 0x60 like loader.dmDatas: level +0x8,
    /// sender +0x10, text +0x20), name +0x18, level +0x28 — seen in the game: the texts are here even
    /// when the loader's list doesn't have them).</summary>
    private List<WhisperThread> ReadDmThreads(long ui)
    {
        var threads = new List<WhisperThread>();
        long box = Pointer(ui + Offset(Pointer(ui + ObjClass), "UI_C", "dmBox"));
        long cls = Pointer(box + ObjClass);
        if (!MemoryReads.IsPointer(box) || ClassName(cls) != "dmBox_C")
            return threads;
        long at = box + Offset(cls, "dmBox_C", "dmDatass");
        long data = Pointer(at);
        int count = Int32(at + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count is <= 0 or > 200)
            return threads;
        for (int i = 0; i < count; i++)
        {
            long thread = data + i * 0x50L;
            string name = ReadFString(thread + 0x18, 64);
            long list = Pointer(thread + 0x8);
            int messages = Int32(thread + 0x10) ?? 0;
            if (name.Length == 0 || messages is < 0 or >= 100_000)
                continue;
            var last = new List<Whisper>();
            if (MemoryReads.IsPointer(list))
                for (int k = Math.Max(0, messages - 5); k < messages; k++)
                {
                    long message = list + (long)k * DmMessageSize;
                    last.Add(new Whisper(ReadFString(message + 0x10, 64), Int32(message + 0x8) ?? 0, Said(ReadFString(message + 0x20, 512))));
                }
            threads.Add(new WhisperThread(name, messages, last, Int32(thread + 0x28) ?? 0));
        }
        return threads;
    }

    /// <summary>The DM window as drawn now (read on demand, while sending a message).</summary>
    public DmLayout? ReadDmWindow()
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
            long uiClass = Pointer(ui + ObjClass);
            long box = Pointer(ui + Offset(uiClass, "UI_C", "dmBox"));
            long cls = Pointer(box + ObjClass);
            if (!MemoryReads.IsPointer(box) || ClassName(cls) != "dmBox_C")
                return null;
            bool open = Byte(box + Offset(cls, "dmBox_C", "IsOpen")) is byte o && o != 0;

            // The "Mesaj" button: the middle one of the three buttons on the left (Görevler, Mesaj, Etkinlik).
            if (!_widgetFields.TryGetValue(uiClass, out var uiFields))
                _widgetFields[uiClass] = uiFields = ObjectFields(uiClass);
            var left = uiFields.Where(f => f.Name == "gorevButton").Select(f => DrawnAt(Pointer(ui + f.Offset)))
                .OfType<Rectangle>().OrderBy(r => r.Y).ToList();
            Point? opener = left.Count == 3 ? new Point(left[1].X + left[1].Width / 2, left[1].Y + left[1].Height / 2) : null;

            var people = new List<DmPerson>();
            var shown = new List<DmShown>();
            var textBox = Rectangle.Empty;
            var send = Rectangle.Empty;
            if (open)
            {
                foreach (long widget in Children(Pointer(box + Offset(cls, "dmBox_C", "boxData"))))
                {
                    long c = Pointer(widget + ObjClass);
                    if (ClassName(c) == "dmPlayerBox_C" && DrawnAt(widget) is { } r)
                        people.Add(new DmPerson(ReadFString(widget + Offset(c, "dmPlayerBox_C", "nameText"), 64), r));
                }
                foreach (long widget in Children(Pointer(box + Offset(cls, "dmBox_C", "messages"))))
                {
                    long c = Pointer(widget + ObjClass);
                    if (ClassName(c) == "dmText_C")
                        shown.Add(new DmShown(ReadFString(widget + Offset(c, "dmText_C", "Name"), 64),
                            ReadFString(widget + Offset(c, "dmText_C", "message"), 600),
                            Byte(widget + Offset(c, "dmText_C", "isme")) is byte me && me != 0));
                }
                textBox = DrawnAt(Pointer(box + Offset(cls, "dmBox_C", "textbox"))) ?? Rectangle.Empty;
                send = DrawnAt(Pointer(box + Offset(cls, "dmBox_C", "c_Button"))) ?? Rectangle.Empty;
            }
            return new DmLayout(open, opener, people, textBox, send, shown, left.Count == 3 ? left[1] : Rectangle.Empty) { Threads = open ? ReadDmThreads(ui) : [] };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The widgets inside a panel (its slots' content).</summary>
    private IEnumerable<long> Children(long panel)
    {
        if (!MemoryReads.IsPointer(panel))
            yield break;
        long slots = panel + Offset(Pointer(panel + ObjClass), "PanelWidget", "Slots");
        long data = Pointer(slots);
        int count = Int32(slots + 8) ?? 0;
        if (!MemoryReads.IsPointer(data) || count is <= 0 or > 500)
            yield break;
        for (int i = 0; i < count; i++)
        {
            long slot = Pointer(data + i * 8L);
            if (!MemoryReads.IsPointer(slot))
                continue;
            long content = Pointer(slot + Offset(Pointer(slot + ObjClass), "PanelSlot", "Content"));
            if (MemoryReads.IsPointer(content))
                yield return content;
        }
    }
}
