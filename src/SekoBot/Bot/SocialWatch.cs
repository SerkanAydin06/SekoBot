using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>Something to tell the user. <paramref name="Urgent"/>: also an alert sound (a person may be checking on the bot).</summary>
/// <param name="Send">Also sent to Telegram (else only written in the log).</param>
internal readonly record struct SocialNotice(string Text, bool Urgent, bool Send = true);

/// <summary>
/// Turns what the game shows around the fight into messages for the user: a private message, a
/// trade / party / friend request, a question of the game, our name (or a GM) in the chat, a drop
/// event starting, points left to spend. What was already there when watching started isn't told
/// (old messages); everything is told once. Pure logic.
/// </summary>
internal sealed class SocialWatch
{
    private readonly Dictionary<string, int> _threads = [];
    /// <summary>The messages already seen in each conversation: the game loads the list anew now and then (2026-12-20, at the
    /// vendor), its old messages then came to Telegram again, some of them half read.</summary>
    private readonly Dictionary<string, HashSet<string>> _known = [];
    /// <summary>How many reads a conversation's new messages could not be read.</summary>
    private readonly Dictionary<string, int> _unread = [];
    /// <summary>A message not readable yet is read again this many times (a second apart) before it is told without its text.</summary>
    internal const int UnreadMost = 5;

    /// <summary>Whether a text is what someone wrote, not memory the game was just changing.</summary>
    internal static bool Readable(string text) =>
        text.Trim().Length > 0 && !text.Any(c => c == '\uFFFD' || char.IsControl(c) && c is not ('\n' or '\r' or '\t')
            || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.OtherNotAssigned or System.Globalization.UnicodeCategory.PrivateUse);

    /// <summary>The game's own message put into words: a bare text number ("100510") is a half read one.</summary>
    private static bool ReadableOf(Whisper m, bool game) => Readable(m.Message) && (!game || !m.Message.All(char.IsDigit));
    private readonly HashSet<(RequestKind, string)> _requests = [];
    private readonly HashSet<int> _questions = [];
    private readonly HashSet<int> _events = [];
    private int _statPoints, _skillPoints;
    /// <summary>What the character has left to spend: "2 beceri, 6 statü puanı" ("" nothing).</summary>
    public string PointsLeft => PointsText(_statPoints, _skillPoints);
    internal static string PointsText(int stat, int skill) => stat <= 0 && skill <= 0 ? "" :
        string.Join(", ", new[] { skill > 0 ? $"{skill} beceri" : "", stat > 0 ? $"{stat} statü" : "" }.Where(t => t.Length > 0)) + " puanı";
    private bool _started;
    private DateTime _lastLook;
    /// <summary>Nothing looked at for this long (the bot stood still, the user played): what came meanwhile is old, as at the
    /// start (2026-12-24 11:57: three messages of an hour before told when the market bot was started again).</summary>
    internal static readonly TimeSpan AwayFor = TimeSpan.FromMinutes(2);
    /// <summary>What was seen before, also by the PARDUS before this one.</summary>
    public ToldMessages Told { get; } = new();

    /// <summary>The game's congratulation for a level: "⭐ Seviye atladın" tells it on Telegram, when chosen.</summary>
    internal static bool IsLevelUp(string text) =>
        text.Contains("Seviye Atla", StringComparison.OrdinalIgnoreCase) || text.Contains("seviyeye ulaştı", StringComparison.OrdinalIgnoreCase);
    /// <summary>Players we just wrote to (from Telegram): our own message isn't told back.</summary>
    private readonly Dictionary<string, DateTime> _ownTo = new(StringComparer.OrdinalIgnoreCase);

    public void ExpectOwn(string to, DateTime now) => _ownTo[to.Trim()] = now;

    /// <summary>The events going on now that the character's level allows (their items are picked up).</summary>
    public IReadOnlyList<GameEvent> ActiveEvents { get; private set; } = [];
    /// <summary>All events the game lists (now and coming).</summary>
    public IReadOnlyList<GameEvent> Events { get; private set; } = [];

    /// <summary>
    /// The reward items of every event seen (going on, coming or just over; whatever the level):
    /// always picked up when they drop.
    /// </summary>
    public IReadOnlySet<int> EventItems => _eventItems;
    private readonly HashSet<int> _eventItems = [];

    /// <summary>From the last update: how many times the game said an item on the ground isn't
    /// ours ("Kazanmadığın için bu nesneyi toplayamazsın.").</summary>
    public int NotOurs { get; private set; }

    /// <summary>From the last update: how many times the game said "WAIT!" (a skill pressed before it was ready).</summary>
    public int SkillWaits { get; private set; }

    /// <summary>From the last update: how many times the game said the item doesn't fit the bag ("Envanterde yeterli boşluk yok.").</summary>
    public int NoRooms { get; private set; }
    /// <summary>Someone (not us, not one of ours) wrote "bot" or the like just now: who and what; null when no one did.</summary>
    public (string Name, string Message)? BotTalk { get; private set; }
    /// <summary>Someone (not us, not one of ours) wrote of a video or a recording just now; null when no one did.</summary>
    public (string Name, string Message)? VideoTalk { get; private set; }

    /// <summary>The message speaks of a video or a recording ("video kaydi acik", "KAYIT ALIYORUM"…).</summary>
    internal static bool SaysVideo(string message)
    {
        string text = message.ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR")).Replace('ı', 'i');
        return System.Text.RegularExpressions.Regex.Split(text, @"[^\p{L}0-9]+").Any(w =>
            w.StartsWith("video", StringComparison.Ordinal) || w.StartsWith("kayit", StringComparison.Ordinal)
            || w.StartsWith("kayd", StringComparison.Ordinal) && !w.StartsWith("kaydir", StringComparison.Ordinal));
    }

    private static readonly string[] BotEndings = ["", "u", "un", "a", "ta", "tan", "sun", "musun", "mu", "mı", "mısın", "misin", "çu", "cu",
        "çular", "cular", "lar", "ları", "larla", "la", "lamı", "luyor", "lıyor", "layan", "lu", "suz", "s", "z"];

    /// <summary>The message calls someone a bot (a word "bot", "botsun", "b0t", "botçu"…, "makro", "hile…").</summary>
    /// <summary>A player's line in the chat around us (not the game's, not a shout).</summary>
    internal static bool NearbyChat(ChatLine line) => line.Sender > 0;

    internal static bool SaysBot(string message)
    {
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        foreach (var word in System.Text.RegularExpressions.Regex.Split(message.ToLower(tr), @"[^\p{L}0-9]+"))
        {
            string w = word.Replace('0', 'o');
            if (w.StartsWith("bot", StringComparison.Ordinal) && BotEndings.Contains(w[3..])
                || w.StartsWith("makro", StringComparison.Ordinal) || w.StartsWith("macro", StringComparison.Ordinal) || w.StartsWith("hile", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private string _announcement = "";
    private readonly HashSet<string> _toldAnnouncements = [];

    /// <summary>A line written by the game itself (not a player).</summary>
    internal static bool FromGame(ChatLine line) => line.Sender is -1 or 0 && line.Name.Length == 0;

    internal static bool IsNotOurs(ChatLine line) =>
        FromGame(line) && line.Message.Contains("toplayamazsın", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The game's system line about a player put out of the game (a ban) — "[SYSTEM] …" in the chat, written for all.
    /// The chat bans ("[SYSTEM] NAME chat blocked.", seen 34 times in a day) are left out: the user wants the real bans only.
    /// </summary>
    internal static bool IsSystemBan(ChatLine line) =>
        FromGame(line) && line.Message.TrimStart().StartsWith("[SYSTEM]", StringComparison.OrdinalIgnoreCase)
        && !line.Message.Contains("chat blocked", StringComparison.OrdinalIgnoreCase);

    private static readonly System.Text.RegularExpressions.Regex KillLine =
        new(@"^\s*(?<killer>\S+) öldürdü: (?<victim>\S+?)\.?\s*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The game's own line about a kill ("%s öldürdü: %s." — its text, found 2026-11-29): who killed whom.</summary>
    internal static (string Killer, string Victim)? KillOf(ChatLine line) =>
        FromGame(line) && KillLine.Match(line.Message) is { Success: true } m ? (m.Groups["killer"].Value, m.Groups["victim"].Value) : null;

    /// <summary>The kills the game told about lately (killer, victim, when).</summary>
    public List<(string Killer, string Victim, DateTime At)> Kills { get; } = [];

    internal static bool IsSkillWait(ChatLine line) =>
        FromGame(line) && line.Message.Trim().TrimEnd('!').Equals("WAIT", StringComparison.OrdinalIgnoreCase);

    public void Reset()
    {
        _announcement = "";
        _toldAnnouncements.Clear();
        NotOurs = SkillWaits = NoRooms = 0;
        _threads.Clear();
        _known.Clear();
        _unread.Clear();
        _requests.Clear();
        _questions.Clear();
        _events.Clear();
        _statPoints = _skillPoints = 0;
        _started = false;
        _ownTo.Clear();
    }

    /// <summary>What a player next to us in the farm wrote is told, this many lines of one player in <see cref="AroundFor"/>
    /// (2026-12-25 01:16: "KESME" written to a bot at its side; nobody was told).</summary>
    internal const int AroundMost = 3;
    internal static readonly TimeSpan AroundFor = TimeSpan.FromMinutes(10);
    private readonly List<(string Name, DateTime At)> _around = [];

    /// <param name="farming">In the farm, no town or market around: a line in the chat is most likely meant for us.</param>
    public List<SocialNotice> Update(SocialSnapshot social, BotProfile p, int level, DateTime now, bool farming = false)
    {
        var notices = new List<SocialNotice>();
        BotTalk = null;
        VideoTalk = null;
        bool first = !_started || now - _lastLook > AwayFor;
        _started = true;
        _lastLook = now;
        string me = social.OwnName;

        // Private messages: the new ones in each conversation, not our own.
        foreach (var thread in social.Whispers)
        {
            // The conversation's name is at times read half ("SYS", 2026-12-24 04:14): its messages tell who writes too.
            bool game = IsGame(thread.With) || thread.Last.Any(m => IsGame(m.From));
            bool met = _threads.TryGetValue(thread.With, out int seen);
            // The game's own messages come one at a time: several at first sight are old ones, loaded now.
            // (Also when the conversation was there empty before: 2026-12-24 03:22, five old "Seviye Atladın" told at night.)
            int before = met ? seen : first ? thread.Count : 0;
            if (game && thread.Count - before > 2)
                before = thread.Count;
            if (first && met)
                before = thread.Count;
            _threads[thread.With] = thread.Count;
            string with = game ? "SYSTEM" : thread.With;
            if (!_known.TryGetValue(thread.With, out var known))
                _known[thread.With] = known = [];
            if (thread.Count <= before || !p.NotifyWhispers)
            {
                KnowAll();
                continue;
            }
            var came = thread.Last.TakeLast(Math.Min(thread.Count - before, thread.Last.Count)).ToList();
            var fresh = came.Where(m => ReadableOf(m, game)).ToList();
            if (fresh.Count < came.Count || came.Count == 0)
            {
                int tries = _unread.GetValueOrDefault(thread.With) + 1;
                if (tries < UnreadMost)
                {
                    _unread[thread.With] = tries;
                    _threads[thread.With] = before; // read again in a second
                    continue;
                }
            }
            _unread.Remove(thread.With);
            bool nothingReadable = fresh.Count == 0;
            // Several at once with ones already seen among them: the old list loaded again. (Half of a message of the
            // game's counts as seen too.) One alone may well say the same again.
            if (came.Count > 1)
                fresh.RemoveAll(m => known.Contains(m.Message) || game && known.Any(k => k.Contains(m.Message, StringComparison.Ordinal)));
            var again = fresh.Where(m => !SameName(m.From, me) && Told.Again(me, with, m.Message, once: game && IsLevelUp(m.Message), now)).ToList();
            fresh.RemoveAll(again.Contains);
            KnowAll();
            foreach (var message in fresh.Concat(again))
                Told.Note(me, with, message.Message, now);
            foreach (var message in again)
                notices.Add(new($"↩ Eski mesaj yeniden geldi, Telegram'a gönderilmedi — {with}: {message.Message} ({(met ? $"{before} → {thread.Count}" : $"yeni konuşma, {thread.Count}")} mesaj)", false, Send: false));
            foreach (var message in fresh)
                if (!game && !first && !SameName(message.From, me) && !OwnCharacters.Has(message.From.Length > 0 ? message.From : thread.With))
                {
                    var said = (message.From.Length > 0 ? message.From : thread.With, message.Message);
                    if (SaysBot(message.Message))
                        BotTalk = said;
                    if (SaysVideo(message.Message))
                        VideoTalk = said;
                }
            foreach (var message in fresh)
                if (game || IsGame(message.From))
                    notices.Add(new($"🎮 Oyun mesajı: {message.Message}", !IsLevelUp(message.Message) || p.NotifyLevelUp, Send: !IsLevelUp(message.Message))); // the game's own: no one to answer
                else if (message.From.Length > 0 && message.From.Trim().Length == 0) // "X çevrimiçi değil.": the game about the one we wrote to
                    notices.Add(new($"ℹ Mesaj penceresi — {thread.With}: {message.Message}", false, Send: _ownTo.TryGetValue(thread.With, out var wrote) && now - wrote < TimeSpan.FromMinutes(5)));
                else if (!SameName(message.From, me))
                    notices.Add(new($"💬 Fısıltı — {Who(message.From.Length > 0 ? message.From : thread.With, message.Level)}: {message.Message}", true));
            // The message itself isn't always readable (the DM window keeps only how many there are):
            // still told — unless it was our own answer.
            if (nothingReadable && !game)
            {
                if (_ownTo.TryGetValue(thread.With, out var sent) && now - sent < TimeSpan.FromMinutes(2))
                    _ownTo.Remove(thread.With);
                else
                    notices.Add(new($"💬 Fısıltı — {Who(thread.With, thread.Level)}: yeni mesaj yazdı (oyunda mesaj penceresinde).", true));
            }

            void KnowAll()
            {
                foreach (var m in thread.Last)
                    if (ReadableOf(m, game) && known.Add(m.Message))
                        Told.Note(me, with, m.Message, now);
            }
        }

        // Requests: told when they show up; forgotten when they go, so a new one is told again.
        var requests = social.Requests.Select(r => (r.Kind, r.Name)).ToHashSet();
        foreach (var request in social.Requests)
            if (_requests.Add((request.Kind, request.Name)) && !first && p.NotifyRequests)
                notices.Add(new($"{request.Kind switch { RequestKind.Trade => "🤝 Takas isteği", RequestKind.Party => "👥 Grup daveti", _ => "🙋 Arkadaşlık isteği" }}: " +
                                Who(request.Name, request.Level), true));
        _requests.IntersectWith(requests);

        foreach (var question in social.Questions)
            if (_questions.Add(question.Id) && !first && p.NotifyRequests)
                notices.Add(new("❓ Oyun soruyor: " + question.Text, true));
        _questions.IntersectWith(social.Questions.Select(q => q.Id));

        // Someone in the chat around us calling us a bot (not a shout, Sender -5: anyone on the map, the user 2026-12-21).
        if (!first)
            foreach (var line in social.NewChat)
                if (NearbyChat(line) && line.Name.Length > 0 && !SameName(line.Name, me) && !OwnCharacters.Has(line.Name))
                {
                    if (SaysBot(line.Message))
                        BotTalk = (line.Name, line.Message);
                    if (SaysVideo(line.Message))
                        VideoTalk = (line.Name, line.Message);
                }

        // The game's own lines the bot acts on.
        NotOurs = social.NewChat.Count(IsNotOurs);
        SkillWaits = social.NewChat.Count(IsSkillWait);
        // "Envanterin dolu" as well: a book was pressed for 47 times with a bag our count still saw room in (2027-01-01).
        NoRooms = social.NewChat.Count(l => FromGame(l) && (SekoBot.Vision.ChatTally.NoRoom(l.Message) || SekoBot.Vision.ChatTally.BagFull(l.Message)));
        foreach (var line in social.NewChat)
            if (KillOf(line) is var (killer, victim))
                Kills.Add((killer, victim, now));
        Kills.RemoveAll(k => now - k.At > TimeSpan.FromMinutes(2));

        // The game's system lines about bans: always in the log, on Telegram when chosen.
        foreach (var line in social.NewChat)
            if (IsSystemBan(line))
                notices.Add(new("⚖ Sistem: " + line.Message.Trim()[8..].Trim(), false, Send: p.NotifyBans));

        // The server's announcement box: a new text is told (once; the server repeats them).
        string announcement = social.Announcement.Trim();
        if (announcement.Length > 0 && announcement != _announcement)
        {
            if (_toldAnnouncements.Add(announcement) && !first && p.NotifyEvents)
                notices.Add(new("📢 Duyuru: " + announcement, false));
            _announcement = announcement;
        }

        // The chat: our name written by someone else, or a GM writing.
        if (p.NotifyMentions)
            foreach (var line in social.NewChat)
            {
                if (line.Sender == -1 || line.Name.Length == 0 || SameName(line.Name, me))
                    continue;
                if (OtherPlayer.IsGmName(line.Name))
                    notices.Add(new($"⚠ GM sohbette yazdı — {line.Name}: {line.Message}", true));
                else if (Mentions(line.Message, me))
                    notices.Add(new($"📣 Sohbette adın geçti — {Who(line.Name, line.Level)}: {line.Message}", true));
                else if (farming && !first && NearbyChat(line) && line.Message.Trim().Length > 0 && !OwnCharacters.Has(line.Name) && !SaysBot(line.Message) && !SaysVideo(line.Message))
                {
                    _around.RemoveAll(a => now - a.At > AroundFor);
                    if (_around.Count(a => SameName(a.Name, line.Name)) >= AroundMost)
                        continue;
                    _around.Add((line.Name, now));
                    notices.Add(new($"🗣 Yanımızda yazdı — {Who(line.Name, line.Level)}: {line.Message}", true));
                }
            }

        // Drop events: the items of those going on now (level allowing) are picked up.
        Events = social.Events;
        foreach (var e in social.Events)
            if (e.Item > 1)
                _eventItems.Add(e.Item);
        ActiveEvents = [.. social.Events.Where(e => (e.Active || now >= e.Start && now < e.End) && level >= e.MinLevel)];
        foreach (var e in ActiveEvents)
            if (_events.Add(e.Id) && p.NotifyEvents)
                notices.Add(new($"🎉 Etkinlik: {ItemBook.NameOf(e.Item)} düşüyor ({e.End:HH:mm}'e kadar)" +
                                (p.EventLoot ? "; düşerse toplanacak." : "."), false));

        // Points to spend: told when there are more than before.
        if (p.NotifyPoints && (social.StatPoints > _statPoints || social.SkillPoints > _skillPoints) && (social.StatPoints > 0 || social.SkillPoints > 0))
            notices.Add(new("⬆ Dağıtılmamış puan var: " + string.Join(", ",
                new[] { social.StatPoints > 0 ? $"{social.StatPoints} statü" : "", social.SkillPoints > 0 ? $"{social.SkillPoints} beceri" : "" }
                    .Where(t => t.Length > 0)) + " puanı.", false));
        _statPoints = social.StatPoints;
        _skillPoints = social.SkillPoints;
        return notices;
    }

    private static string Who(string name, int level) => level is > 0 and < 1000 ? $"{name} (Sv {level})" : name;

    /// <summary>The game itself writing (a level up's congratulation, a market sale: seen as "SYSTEM").</summary>
    internal static bool IsGame(string from) => string.Equals(from.Trim(), "SYSTEM", StringComparison.OrdinalIgnoreCase);

    private static bool SameName(string a, string b) => b.Length > 0 && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The name in a message, also without its digits ("KAiZER06" → "kaizer"), as a word.</summary>
    internal static bool Mentions(string message, string name)
    {
        if (name.Length < 3)
            return false;
        string bare = name.TrimEnd("0123456789".ToCharArray());
        var culture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        foreach (string key in new[] { name, bare }.Where(k => k.Length >= 4).Distinct())
        {
            int at = culture.CompareInfo.IndexOf(message, key, System.Globalization.CompareOptions.IgnoreCase);
            if (at >= 0 && (at == 0 || !char.IsLetter(message[at - 1])))
                return true;
        }
        return false;
    }
}
