using SekoBot.Capture;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Vision;

namespace SekoBot.Bot;

/// <summary>
/// Logging in again after a maintenance: the game keeps its own name and password ("Oturumu açık tut");
/// SekoBot only presses the login button (never reads or types the password) until the server lets it in.
/// </summary>
internal sealed partial class BotEngine
{
    private InputExecutor? _loginInput;

    public LoginScreen? LoginNow()
    {
        lock (_worldGate)
            return _world?.ReadLogin();
    }

    /// <summary>The character select when it is up (its characters, the one shown, "Başla").</summary>
    public CharSelectScreen? CharSelectNow()
    {
        lock (_worldGate)
            return _world?.ReadCharSelect();
    }

    /// <summary>The game says an update is out (its version is old); null when not readable.</summary>
    public bool? GameOutdated()
    {
        lock (_worldGate)
            return _world?.ReadVersionOld();
    }

    /// <summary>Presses "Başla" on the character select (drawn at <paramref name="button"/>, client pixels).</summary>
    public void PressStart(Rectangle button)
    {
        var at = BagCleaner.ClickPoint(button);
        LoginInput().Enqueue(new ClickAction(at, Slow: true, Fast: true, StillWanted: () => CharSelectNow()?.Start is { } current && current.Contains(at)));
        // Enter too (the user: "hem oraya bassın hem entere"): starts with the character shown when the click didn't take.
        LoginInput().Enqueue(new KeyTapAction(Keys.Enter) { StillWanted = () => CharSelectNow() != null });
    }

    /// <summary>
    /// The game's own small update question at its start ("Başlamadan önce ek kaynak indirmesi gerekiyor. İndirme
    /// Boyutu: 62MB" — Onayla / Çıkış; seen 2026-11-21 after v1.3.0), told from the picture (the game isn't readable
    /// yet then): a dark box in the middle, two lines of text, two buttons with a word each. Where "Onayla" is; null
    /// when the question isn't showing.
    /// </summary>
    public Point? UpdateQuestion() => WithLatestFrame(UpdateQuestionIn);

    internal static Point? UpdateQuestionIn(Frame frame) =>
        UpdateQuestionBounds(frame) is { } bounds ? BagCleaner.ClickPoint(bounds) : null;

    private static Rectangle? UpdateQuestionBounds(Frame frame)
    {
        int w = frame.Width, h = frame.Height;
        if (w < 400 || h < 300)
            return null;
        // The game's screens are drawn for a 480-high picture at the least (bigger with the window).
        double s = Math.Max(1, Math.Min(w, h) / 480.0);
        int cx = w / 2, cy = h / 2;
        int Bright(int x0, int y0, int x1, int y1)
        {
            int n = 0;
            for (int y = cy + (int)(y0 * s); y < cy + (int)(y1 * s); y++)
                for (int x = cx + (int)(x0 * s); x < cx + (int)(x1 * s); x++)
                    if (x >= 0 && y >= 0 && x < w && y < h && frame.Pixel(x, y) is var (b, g, r) && r > 200 && g > 200 && b > 200)
                        n++;
            return n;
        }
        double area = s * s;
        bool shown = Bright(-90, 22, -22, 46) >= 30 * area && Bright(22, 22, 90, 46) >= 20 * area
                     && Bright(-95, -45, 95, -2) >= 300 * area && Bright(-15, 22, 15, 46) <= 3 * area;
        if (!shown)
            return null;
        var bounds = Rectangle.FromLTRB(cx + (int)(-90 * s), cy + (int)(22 * s), cx + (int)(-22 * s), cy + (int)(46 * s));
        return bounds;
    }

    /// <summary>Presses a point of the game (client pixels), e.g. "Onayla" on its update question.</summary>
    /// <summary>A character chosen in the character select's list (its entry clicked).</summary>
    public void PickCharacter(Rectangle entry)
    {
        var at = BagCleaner.ClickPoint(entry);
        LoginInput().Enqueue(new ClickAction(at, Slow: true, Fast: true, StillWanted: () => CharSelectNow() != null));
    }

    public void PressAt(Point at)
    {
        LoginInput().Enqueue(new ClickAction(at, Slow: true, Fast: true,
            StillWanted: () => WithLatestFrame(frame => UpdateQuestionBounds(frame)?.Contains(at) == true)));
    }

    /// <summary>The game menu's "Oturumu kapat" (back to the login screen).</summary>
    internal const string LogoutKey = "SYSTEM_LOGOUT";

    /// <summary>The game menu's button with this text key when the menu shows.</summary>
    public Rectangle? GameMenuButton(string key)
    {
        lock (_worldGate)
            return _world?.ReadMenuButton(key);
    }

    /// <summary>Opens the game menu (the close-window key, Esc, with nothing else open).</summary>
    public void OpenGameMenu()
    {
        LoginInput().Enqueue(new KeyTapAction(Profile.Keys.CloseWindow) { StillWanted = () => GameMenuButton(LogoutKey) == null });
    }

    /// <summary>Presses the game menu's button with this text key (drawn at <paramref name="button"/>).</summary>
    public void PressMenuButton(Rectangle button, string key)
    {
        var at = BagCleaner.ClickPoint(button);
        LoginInput().Enqueue(new ClickAction(at, Slow: true, Fast: true, StillWanted: () => GameMenuButton(key)?.Contains(at) == true));
    }

    /// <summary>GÖRÜNTÜ mode: the login screen's "Giriş Yap" by the picture (no HP bar on screen); null when not there.</summary>
    /// <summary>The input for the login: the game brought to the front for it as for the farm ("Oyunu önde tut"; with the
    /// keyboard driver it waits for it: 2026-12-11 10:54, "Giriş Yap" never pressed, the game behind another window 20+ min).</summary>
    private InputExecutor LoginInput()
    {
        _loginInput ??= new InputExecutor(_window, false, _log, () => null, () => null, _ => { }, _ => { }, background: true);
        _loginInput.KeepFront = Profile.KeepGameInFront;
        return _loginInput;
    }

    // Not only with no HP bar seen: the login picture's red banners were read as one (2026-12-11 10:36, the server's
    // upkeep: the login screen never told, the bot pressed on 6+ minutes). Its gold-lined boxes are told on their own.
    public Rectangle? VisionLoginButton() => WithLatestFrame(LoginButtonIn);

    /// <summary>What the game says on its login screen, to be read (<see cref="ScreenLoginSays"/>); null: nothing.</summary>
    internal ScreenNotice.Piece? LoginSays() => WithLatestFrame(frame => ScreenLoginSays.Cut(frame));

    internal static Rectangle? LoginButtonIn(Frame frame) => ScreenLogin.Button(frame);

    /// <summary>GÖRÜNTÜ mode: in the game (the character's HP bar on screen).</summary>
    public bool VisionInGame() => WithLatestFrame(frame => ScreenBars.Read(frame).Hp != null);

    /// <summary>GÖRÜNTÜ mode: "Giriş Yap" pressed (the game's saved name and password; never read or typed).</summary>
    public void PressVisionLogin(Rectangle button)
    {
        var at = BagCleaner.ClickPoint(button);
        LoginInput().Enqueue(new ClickAction(at, Slow: true, Fast: true, StillWanted: () => VisionLoginButton()?.Contains(at) == true));
    }

    /// <summary>GÖRÜNTÜ mode, on the character select: Enter (starts with the character shown).</summary>
    public void PressVisionEnter()
    {
        LoginInput().Enqueue(new KeyTapAction(Keys.Enter) { StillWanted = () => !VisionInGame() && VisionLoginButton() == null });
    }

    /// <summary>Esc once (in the game: the chat box a late Enter opened closed; the Esc menu it may open instead is closed
    /// by the start's window check).</summary>
    public void PressVisionEsc()
    {
        LoginInput().Enqueue(new KeyTapAction(Keys.Escape) { StillWanted = () => VisionInGame() });
    }

    /// <summary>Presses the login button (drawn at <paramref name="button"/>, client pixels): the game in front a moment.</summary>
    public void PressLogin(Rectangle button)
    {
        var at = BagCleaner.ClickPoint(button);
        LoginInput().Enqueue(new ClickAction(at, Slow: true, Fast: true,
            StillWanted: () => LoginNow() is { Showing: true, Waiting: false, LoggedIn: false }));
    }
}
