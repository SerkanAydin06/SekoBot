using SekoBot.Input;
using SekoBot.Native;
using SekoBot.Vision;

namespace SekoBot.Bot;

internal sealed partial class BotEngine
{
    /// <summary>
    /// The chosen account written into the game's login screen: the name's box clicked, emptied and written, then the
    /// password's (none given: the one the game keeps in that box is left). Null: done; else why not (never with the name or the password in it).
    /// </summary>
    /// <param name="others">The names of the other accounts (null: written whatever stands there).</param>
    /// <returns>Already: the name stood there with a password, nothing written (the user, 2026-12-25: "boşuna tekrar yazmamalı").</returns>
    public async Task<(string? Wrong, bool Already)> SignInAsync(string name, string password, IReadOnlyList<string>? others)
    {
        if (others != null && WithLatestFrame(frame => ScreenLogin.Boxes(frame) is { } b && ScreenLoginText.Filled(frame, b.Password)
                ? ScreenLoginText.Cut(frame, ScreenLoginText.Inside(b.Name)) : null) is { } piece
            && ScreenLoginText.SameName(string.Concat((await ScreenLoginText.Read(piece)).Select(l => l.Text)), name, others))
            return (null, true);
        return (await WriteAccountAsync(name, password), false);
    }

    /// <summary>Which of these accounts' names stands in the login screen's box; null: none of them, or it can't be read.</summary>
    public async Task<string?> AccountInBoxAsync(IReadOnlyList<string> names)
    {
        if (WithLatestFrame(frame => ScreenLogin.Boxes(frame) is { } b ? ScreenLoginText.Cut(frame, ScreenLoginText.Inside(b.Name)) : null) is not { } piece)
            return null;
        string read = string.Concat((await ScreenLoginText.Read(piece)).Select(l => l.Text));
        return names.FirstOrDefault(n => ScreenLoginText.SameName(read, n, names));
    }

    /// <summary>The login screen isn't whole: still being drawn, or a message over it.</summary>
    internal const string NoChannelBox = "kanal kutusu bulunamadı";

    /// <summary>
    /// The channel chosen in the login screen's list (the game always shows the one chosen there last, not the one the
    /// character went to in the game). What came of it, for the log; Done: it stands in the box.
    /// </summary>
    public async Task<(bool Done, string Text)> ChooseLoginChannelAsync(int channel)
    {
        string written = "";
        async Task<int> InBox(Rectangle box)
        {
            // Each look at another size: what the reader can't tell at one it may at the next.
            foreach (int scale in ScreenLoginText.BoxScales)
            {
                if (WithLatestFrame(frame => ScreenLoginText.Cut(frame, ScreenLoginText.Inside(box), scale)) is { } piece)
                {
                    var read = await ScreenLoginText.Read(piece);
                    if (read.Select(l => ScreenLoginText.Channel(l.Text)).FirstOrDefault(n => n > 0) is > 0 and var n)
                        return n;
                    if (read.Count > 0)
                        written = string.Join(" ", read.Select(l => l.Text));
                }
                await Task.Delay(300, _cts.Token);
            }
            return 0;
        }
        var found = WithLatestFrame(ScreenLogin.AllBoxes);
        // The boxes may still be coming in (a machine just turned on).
        for (int i = 0; i < 6 && found == null; i++)
        {
            await Task.Delay(500, _cts.Token);
            found = WithLatestFrame(ScreenLogin.AllBoxes);
        }
        if (found is not { } boxes)
            return (false, NoChannelBox);
        var box = boxes.Channel;
        var input = LoginInput();
        bool Login() => LoginNow() is { Showing: true, Waiting: false, LoggedIn: false };
        // Nothing there to press: right above the name's box.
        var aside = new Point(box.Right - box.Width / 8, Math.Max(4, boxes.Name.Top - box.Height / 2));
        int first = await InBox(box);
        if (first == 0)
        {
            // The game's mouse may stand on the writing.
            await RunAsync(input, new HoverAction(aside), _cts.Token);
            await Task.Delay(300, _cts.Token);
            first = await InBox(box);
        }
        if (first == channel)
            return (true, $"kanal {channel} zaten seçili");
        if (first == 0)
        {
            // (2027-01-02: on channel 6 never read, four of four; 2 and 3 always.) The channel's box alone: no name in it.
            KeepPicture(box, "giris-kanal-kutusu");
            return (false, $"kanal kutusundaki yazı okunamadı (okunan: {(written.Length > 0 ? written : "hiçbir şey")})");
        }
        if (!await RunAsync(input, new ClickAction(BagCleaner.ClickPoint(box), Slow: true, Fast: true, StillWanted: Login), _cts.Token))
            return (false, "kanal kutusuna tıklanamadı");
        // The channels open in a window in the middle of the screen; a list at the box itself is looked for too.
        List<ScreenLoginText.Line> lines = [];
        Rectangle? row = null;
        for (int i = 0; i < 4 && row == null; i++)
        {
            await Task.Delay(500, _cts.Token);
            if (WithLatestFrame(frame => ScreenLoginText.Middle(frame.Width, frame.Height, box) is var middle
                    ? ScreenLoginText.Cut(frame, middle, middle.Width > 800 ? 2 : 3) : null) is { } window)
                row = ScreenLoginText.Row(lines = await ScreenLoginText.Read(window), channel, box);
            if (row == null && WithLatestFrame(frame => ScreenLoginText.Cut(frame, Rectangle.FromLTRB(box.Left - box.Width / 10, boxes.Password.Bottom, box.Right + box.Width / 10, frame.Height))) is { } piece)
                {
                var column = await ScreenLoginText.Read(piece);
                row = ScreenLoginText.Row(column, channel, box);
                lines = [.. lines, .. column];
            }
        }
        if (row is { } at && await RunAsync(input, new ClickAction(BagCleaner.ClickPoint(at), Slow: true, Fast: true, StillWanted: Login), _cts.Token))
        {
            await RunAsync(input, new HoverAction(aside), _cts.Token);
            await Task.Delay(600, _cts.Token);
            int now = await InBox(box);
            if (now == channel)
                return (true, $"kanal {first} seçiliydi, kanal {channel} seçildi");
        }
        // Kept to see how the window looks (left of the boxes: no name in it).
        KeepPicture(Rectangle.FromLTRB(0, 0, box.Left, int.MaxValue), "giris-kanal");
        // A list left open would take the click meant for "Giriş Yap": closed by a click on nothing, above the name's box.
        await RunAsync(input, new ClickAction(aside, Slow: true, Fast: true, StillWanted: Login), _cts.Token);
        await Task.Delay(300, _cts.Token);
        var seen = lines.Where(l => !box.IntersectsWith(l.At)).Select(l => ScreenLoginText.Channel(l.Text)).Where(n => n > 0).Distinct().Order().ToList();
        return (false, row != null ? $"kanal {channel} listeden seçilemedi" : seen.Count > 0 ? $"listede kanal {channel} bulunamadı (okunanlar: {string.Join(", ", seen)})" : "kanal listesi okunamadı");
    }

    private void KeepPicture(Rectangle at, string name)
    {
        try
        {
            WithLatestFrame(frame =>
            {
                RoadMap.SavePicture(frame, Rectangle.Intersect(at, new Rectangle(0, 0, frame.Width, frame.Height)),
                    Path.Combine(Config.ProfileStore.Directory, "pencere-ornek", $"{name}-{DateTime.Now:MMdd-HHmmss}.png"));
                return true;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            Background.Quiet("giriş ekranı resmi", ex);
        }
    }

    private async Task<string?> WriteAccountAsync(string name, string password)
    {
        if (WithLatestFrame(ScreenLogin.Boxes) is not { } boxes)
            return "giriş ekranındaki kutular bulunamadı";
        if (Profile.InterceptionKeys || Profile.UsbBoardKeys)
        {
            nint layout = InterceptionKeyboard.Layout(_window.Handle);
            if ((name + password).Any(c => InterceptionKeyboard.Character(c, layout) is var v && (v < 0 || (v >> 8) > 7)))
                return "hesap adında ya da şifrede klavyeyle yazılamayan bir harf var";
        }
        bool Here() => VisionLoginButton() != null;
        var input = LoginInput();
        foreach (var (box, text, what) in new[] { (boxes.Name, name, "ad"), (boxes.Password, password, "şifre") })
        {
            if (text.Length == 0)
                continue;
            if (!await RunAsync(input, new ClickAction(BagCleaner.ClickPoint(box), Slow: true, Fast: true, StillWanted: Here), _cts.Token))
                return $"{what} kutusuna tıklanamadı";
            await Task.Delay(PressTime.Vary(350), _cts.Token);
            if (!await RunAsync(input, new TypeTextAction(text, ClearFirst: true) { Hidden = true, StillWanted = Here }, _cts.Token))
                return "yazı oyuna gitmedi (oyun penceresi önde olmalı)";
            await Task.Delay(PressTime.Vary(300), _cts.Token);
        }
        return null;
    }
}
