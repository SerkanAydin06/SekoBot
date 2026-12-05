using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>Playing from the picture alone (the setting "Görüntüden oyna"): memory isn't used for anything the bot does.</summary>
internal sealed partial class BotEngine
{
    private VisionBrain? _visionBrain;
    private VisionBrain Vision => _visionBrain ??= new VisionBrain(() => Profile);

    /// <summary>The ground a second ago, and how far it slid since (the last measure; null: not known).</summary>
    private GroundThumb? _playThumb;
    private TimeSpan _playThumbAt = TimeSpan.FromDays(-1);
    private double? _playSlide;

    /// <summary>The bag-full warning in the chat: last looked for, last seen (null: not seen lately).</summary>
    private TimeSpan _chatLookedAt = TimeSpan.FromDays(-1);
    private TimeSpan? _bagFullSeenAt;

    /// <summary>The chat read as text (Windows' reader, on another thread): what it told this session.</summary>
    private readonly object _chatGate = new();
    private ChatTally _chat = new();
    private Task<List<string>>? _chatReading;
    private TimeSpan _chatReadAt = TimeSpan.FromDays(-1);

    /// <summary>The yang won and the items picked up this session, by the chat.</summary>
    public long VisionYang { get { lock (_chatGate) return _chat.Yang; } }
    public int VisionItems { get { lock (_chatGate) return _chat.ItemCount; } }
    /// <summary>The items picked up most this session (name, how many).</summary>
    public List<(string Name, int Count)> VisionTopItems(int most)
    {
        lock (_chatGate)
            return [.. _chat.Items.OrderByDescending(i => i.Value).Take(most).Select(i => (i.Key, i.Value))];
    }

    /// <summary>
    /// The chat read now and then (once a second, the reading on another thread): the yang won and the items picked
    /// up ("… Kazandın."), counted; each item told.
    /// </summary>
    private void ReadChat(Frame frame, TimeSpan now)
    {
        if (_chatReading is { IsCompleted: true } done)
        {
            _chatReading = null;
            if (done.IsCompletedSuccessfully)
            {
                List<(string Item, int Count)> items;
                lock (_chatGate)
                    items = _chat.Feed(done.Result);
                foreach (var (item, count) in items)
                    _log($"🎒 Toplandı: {item} (bu oturumda {count} tane).");
            }
        }
        if (_chatReading != null || now - _chatReadAt < TimeSpan.FromSeconds(1) || !BotRunning || !ChatText.Available)
            return;
        _chatReadAt = now;
        if (ChatText.Cut(frame) is { } piece)
            _chatReading = Task.Run(() => ChatText.Read(piece));
    }

    /// <summary>A window the game opened over the play: last looked for, its close button (null: none).</summary>
    private TimeSpan _popupLookedAt = TimeSpan.FromDays(-1);
    private Point? _popupClose;
    private int _popupFramesKept;

    /// <summary>Playing from the picture (the GÖRÜNTÜ mode): its numbers for the window and the side panel.</summary>
    public int VisionKills => _visionBrain?.Kills ?? 0;
    public int VisionDeaths => _visionBrain?.Deaths ?? 0;
    /// <summary>The chat said the bag is full lately.</summary>
    public bool VisionBagFull => _bagFullSeenAt != null;
    public string VisionPhaseText => _visionBrain?.Phase.ToTurkish() ?? "Durduruldu";

    /// <summary>The kills so far by the picture (written now and then).</summary>
    private int _visionKillsLogged;

    /// <summary>
    /// One look: the bars, mobs and items read off the screen; the state the input checks clicks with (the target
    /// bar) is the screen's; the vision brain decides.
    /// </summary>
    private void VisionTick(Frame frame, TimeSpan now, BotProfile profile)
    {
        var bars = ScreenBars.Read(frame);
        if (now - _playThumbAt >= TimeSpan.FromSeconds(1))
        {
            var thumb = ScreenMotion.Thumb(frame);
            bool fresh = now - _playThumbAt <= TimeSpan.FromSeconds(2);
            _playSlide = fresh && _playThumb != null && thumb != null ? ScreenMotion.Slide(_playThumb, thumb) : null;
            (_playThumb, _playThumbAt) = (thumb, now);
        }
        if (now - _chatLookedAt >= TimeSpan.FromSeconds(2))
        {
            _chatLookedAt = now;
            if (ScreenChat.BagFull(frame))
            {
                if (_bagFullSeenAt == null)
                {
                    string text = "🎒 Çanta doldu (sohbetteki sarı uyarıdan). Görüntüden oynarken eşya atma ve satma yok; bot eşyalara gitmeden kesmeye devam ediyor (5 dakikada bir yeniden denenir).";
                    _log(text);
                    Notify(text);
                    _framesKept--; // not counted with the wrong readings
                    if (KeepFrame(frame, "canta-dolu") == null)
                        _framesKept++;
                }
                _bagFullSeenAt = now;
            }
            // Not seen for a good while (the bag emptied by hand): told again when it fills.
            else if (_bagFullSeenAt is TimeSpan seen && now - seen > TimeSpan.FromMinutes(5))
                _bagFullSeenAt = null;
        }
        ReadChat(frame, now);
        if (now - _popupLookedAt >= TimeSpan.FromSeconds(1))
        {
            _popupLookedAt = now;
            var found = ScreenPopup.Find(frame);
            if (found is var (close, score) && _popupClose == null && _popupFramesKept < 10)
            {
                // Kept to learn the windows the game opens (each new sighting, a few).
                _framesKept--;
                if (KeepFrame(frame, "acilir-pencere") is { } kept)
                {
                    _popupFramesKept++;
                    _log($"🪟 Ekranda oyunun açtığı bir pencere görüldü (benzerlik {score:0.00}); X ile kapatılacak. (ekran kaydedildi: {kept})");
                }
                else
                    _framesKept++;
            }
            _popupClose = found?.Close;
        }
        var state = new GameState(now, frame.Width, frame.Height, bars.Hp, bars.Mp, bars.Target, 0);
        Volatile.Write(ref _state, state);
        var view = new VisionView(state, ScreenMobs.Find(frame, bars.TargetArea), ScreenItems.Find(frame, bars.TargetArea), _playSlide,
            _bagFullSeenAt != null, ScreenDeath.Read(frame), _popupClose);
        int deaths = Vision.Deaths;
        string? stopReason = null;
        lock (_botGate)
        {
            if (_input == null)
                return;
            foreach (var action in Vision.Tick(view))
            {
                if (action is StopAction stop)
                {
                    stopReason = stop.Reason;
                    break;
                }
                if (action is NoteAction note)
                {
                    if (_notes.ShouldWrite(note.Text, now))
                        _log(note.Text);
                    continue;
                }
                _input.Enqueue(action);
            }
        }
        if (Vision.Deaths > deaths)
            Notify("💀 Karakter öldü (görüntü modu); \"Burada yeniden başla\" açılınca basılıp can dolunca farma devam edilecek.");
        if (Vision.Kills >= _visionKillsLogged + 10)
        {
            _visionKillsLogged = Vision.Kills;
            _log($"👁 Görüntüden oynanıyor: şimdiye kadar {Vision.Kills} mob kesildi.");
        }
        if (stopReason != null)
        {
            StopBot(stopReason);
            BotStopped?.Invoke(stopReason);
            Notify("⏹ Bot durdu: " + stopReason);
        }
    }
}
