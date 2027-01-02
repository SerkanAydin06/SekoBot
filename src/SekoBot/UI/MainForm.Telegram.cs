using System.Diagnostics;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Native;
using SekoBot.Recording;
using SekoBot.Update;
using SekoBot.Vision;

namespace SekoBot.UI;

/// <summary>Commands written to the Telegram bot and their answers (status, screenshot, whispers, update), the shared status file.</summary>
internal sealed partial class MainForm
{
    // ── Telegram commands ──

    private readonly CancellationTokenSource _telegramCts = new();

    /// <summary>
    /// The next Telegram update to read; -1: none read yet, the ones waiting are skipped (written while PARDUS was
    /// closed or the commands were off). Kept here, not in the loop, so a restart after an error goes on from where it
    /// was and the commands written meanwhile are still answered.
    /// </summary>
    private long _telegramOffset = -1;

    /// <summary>The bot key whose "/" command menu was set (setMyCommands); a new key gets it again.</summary>
    private string? _telegramMenuFor;

    /// <summary>
    /// Reads what the user writes to their Telegram bot and answers (runs on the UI thread between waits): "durum" the
    /// numbers, "dur" stops, "başla" starts. Only the saved chat counts. Kept going by <see cref="Background"/>: an
    /// unexpected error is logged and the loop started again (it used to end silently, commands then went unanswered).
    /// </summary>
    private Task TelegramCommandsAsync(CancellationToken cancel) =>
        Background.SuperviseAsync(TelegramCommandLoopAsync, "Telegram komut dinleyicisi", cancel);

    /// <summary>Other chats that wrote to the bot (told of once).</summary>
    private readonly HashSet<string> _strangers = [];

    private async Task TelegramCommandLoopAsync(CancellationToken cancel)
    {
        string? lastError = null;
        while (!cancel.IsCancellationRequested)
        {
            string token = _profile.TelegramToken, chat = _profile.TelegramChatId.Trim();
            if (!_profile.TelegramEnabled || !_profile.TelegramCommands || token.Length == 0 || chat.Length == 0)
            {
                _telegramOffset = -1;
                await Task.Delay(5000, cancel);
                continue;
            }
            // The "/" menu set once for each bot key (a new key gets it too).
            if (_telegramMenuFor != token && await TelegramNotifier.SetMenuAsync(token, TelegramText.Menu, cancel) == null)
                _telegramMenuFor = token;
            bool skipOld = _telegramOffset < 0;
            var (messages, error) = await TelegramNotifier.ReadAsync(token, Math.Max(0, _telegramOffset), skipOld ? 0 : 25, cancel);
            if (error != null)
            {
                if (error != lastError)
                    WriteLog(error);
                lastError = error;
                await Task.Delay(15000, cancel);
                continue;
            }
            lastError = null;
            if (skipOld)
                _telegramOffset = 0;
            foreach (var said in messages)
            {
                var (id, from, text, replyTo, press, message) = said;
                // Moved past first: a command that fails is not read (and failed) again and again.
                _telegramOffset = Math.Max(_telegramOffset, id + 1);
                if (!skipOld && from.Length > 0 && from != chat && text.Length > 0 && _strangers.Count < 50 && _strangers.Add(from))
                {
                    // Somebody found the bot: never answered, never obeyed; the owner is told once.
                    string what = text.Length > 60 ? text[..60] + "…" : text;
                    WriteLog($"🔒 Telegram botuna başka biri yazdı (sohbet {from}): \"{what}\". Komutu yapılmadı.");
                    await TelegramNotifier.SendAsync(token, chat, $"🔒 Telegram botuna başka biri yazdı: \"{what}\"\nKomutu yapılmadı, cevap verilmedi. Tanımıyorsan ve tekrarlanıyorsa BotFather'dan yeni anahtar alabilirsin.");
                }
                if (skipOld || from != chat || text.Length == 0)
                    continue;
                if (press.Length > 0)
                    await TelegramNotifier.PressedAsync(token, press, "", cancel);
                await TelegramCommandAsync(token, chat, text, replyTo, cancel, message);
            }
        }
    }

    /// <summary>One command answered. Its error is logged and answered; the next commands are still read.</summary>
    private async Task TelegramCommandAsync(string token, string chat, string text, string replyTo, CancellationToken cancel, long under = 0)
    {
        string? reply;
        try
        {
            if (await TelegramHubAsync(token, chat, text, replyTo, under, cancel))
                return;
            if (TelegramNotifier.IsUpdateCommand(text, replyTo))
            {
                if (!TelegramUpdateAllowed(token, chat))
                    return;
                if (_updating || _updatingAll || _checkingUpdate)
                    reply = "⬆ Güncelleme zaten denetleniyor ya da kuruluyor; biraz bekle.";
                else
                {
                    WindowLayout.TellAll(WindowLayout.AllUpdate, Handle);
                    await UpdateAndResumeAsync(chat);
                    reply = null;
                }
            }
            else if (TelegramNotifier.Command(text) == "ekran" && (text.TrimStart().StartsWith('/') || WhisperSender.WhisperFrom(replyTo) == null))
                reply = await TelegramScreenshotAsync(token, chat, cancel);
            else if (TelegramNotifier.Command(text) == "rapor" && (text.TrimStart().StartsWith('/') || WhisperSender.WhisperFrom(replyTo) == null))
                reply = await TelegramReportAsync(token, chat, string.Join(' ', text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)), cancel);
            else if (TelegramNotifier.Command(text) is "ara" or "fiyat" && (text.TrimStart().StartsWith('/') || WhisperSender.WhisperFrom(replyTo) == null))
                reply = await TelegramMarketAsync(token, chat, TelegramNotifier.Command(text) == "fiyat", MarketAnswers.Words(text), cancel);
            else
                reply = TelegramMessage(text, replyTo);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            string command = TelegramNotifier.Command(text);
            Background.Fault($"Telegram komutu \"{command}\"", ex);
            reply = $"⚠ \"{command}\" komutu yerine getirilemedi; ayrıntı PARDUS günlüğünde.";
        }
        if (reply == null)
            return;
        if (await TelegramNotifier.SendAsync(token, chat, reply) is string sendError)
            WriteLog(sendError);
    }

    // ── Every bot from this chat (TelegramHub) ──

    /// <summary>The bots whose news come here, the ones not heard of for long left out; empty on a computer that keeps no logs.</summary>
    private static List<TelegramHub.Bot> HubBots() => !AllLogs.Listening ? []
        : [.. BotWatch.Read(AllLogs.HostFolder).Select(l => new TelegramHub.Bot(l.Name, l.Card, DateTime.UtcNow - l.Seen)).Where(b => b.Age < TelegramHub.Gone).OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The list of the bots, and commands for one of them (or all). False: nothing of that; answered the way it was.</summary>
    /// <param name="under">The message whose button was pressed: written anew in its place where that reads better.</param>
    private async Task<bool> TelegramHubAsync(string token, string chat, string text, string replyTo, long under, CancellationToken cancel)
    {
        // An answer to a whisper is no command, whatever its first word is.
        if (under == 0 && !text.TrimStart().StartsWith('/') && replyTo.Length > 0 && WhisperSender.WhisperFrom(replyTo) != null)
            return false;
        return await HubAsync(text, new(
            async (words, buttons, here) =>
            {
                string? wrong = here && under > 0 ? await TelegramNotifier.EditAsync(token, chat, under, words, buttons, cancel) : "";
                if (wrong != null && await TelegramNotifier.SendAsync(token, chat, words, buttons) is string error)
                    WriteLog(error);
            },
            (picture, words, buttons) => TelegramNotifier.SendScreenshotAsync(token, chat, picture, cancel, words, buttons)), cancel);
    }

    /// <summary>Where the answers go: the chat, or the center's own page.</summary>
    /// <param name="Say">Words with buttons; the last: in the place of what was pressed.</param>
    private sealed record HubTalk(Func<string, TelegramButton[][]?, bool, Task> Say, Func<byte[], string, TelegramButton[][]?, Task<string?>> Picture);

    /// <summary>What was written done and answered. False: nothing of that.</summary>
    private async Task<bool> HubAsync(string text, HubTalk talk, CancellationToken cancel)
    {
        Task Say(string words, TelegramButton[][]? buttons, bool here) => talk.Say(words, buttons, here);
        if (TelegramHub.Question(text) is var (ask, yesNo))
        {
            await Say(ask, yesNo, true);
            return true;
        }
        string command = TelegramNotifier.Command(text);
        if (TelegramAnswers.Commands.Contains(TelegramAnswers.Meant(command)))
        {
            string about = TelegramAnswers.Meant(command);
            await Say(await TelegramAnswerAsync(about, cancel), [[new("🔄 Yenile", about), new("🤖 Botlar", "botlar")]], true);
            return true;
        }
        if (command is "planlar" or "plan" or "plansil" && AllLogs.Listening)
        {
            var (words, buttons) = await TelegramPlansAsync(command, MarketAnswers.Words(text));
            await Say(words, buttons, command != "plan");
            return true;
        }
        if (command is "izle" or "arananlar" or "birak")
        {
            var (words, buttons) = await TelegramWantsAsync(command, MarketAnswers.Words(text), cancel);
            await Say(words, buttons, command != "izle");
            return true;
        }
        if (command is "makineler" or "makineac" or "makinekapat" && Native.Machines.Here)
        {
            var rows = await Care.LookAsync();
            var meant = MachineCare.Meant(MarketAnswers.Words(text), rows).Where(r => r.Machine.On == (command == "makinekapat")).ToList();
            if (command == "makineler" || meant.Count == 0)
            {
                var (words, buttons) = MachineCare.List(rows);
                await Say((command == "makineler" ? "" : command == "makineac" ? "Açılacak kapalı makine bulunamadı.\n\n" : "Kapatılacak açık makine bulunamadı.\n\n") + words, buttons, true);
                return true;
            }
            string which = string.Join(", ", meant.Select(r => r.Machine.Name));
            await Say(command == "makineac" ? $"▶ Açılıyor: {which}…" : $"⏹ Kapatılıyor: {which}… Birkaç dakika sürebilir; bitince yazarım.", null, true);
            Background.Forget(MachinesDoneAsync(), "Makineler");
            return true;

            async Task MachinesDoneAsync()
            {
                var told = new List<string>();
                if (command == "makineac")
                    foreach (var r in meant)
                        told.Add(await Care.OpenAsync(r.Machine));
                else
                    told.AddRange((await Task.WhenAll(meant.Select(r => Care.CloseAsync(r, cut: true)))).Select(t => t.Text));
                await Say(string.Join("\n", told), [[new("🖥 Makineler", "makineler"), new("🤖 Botlar", "botlar")]], false);
            }
        }
        if (command is "pano" or "kart" or "kartlar")
        {
            byte[]? board = await Task.Run(() => BoardPicture.Make(HubBots(), Growth.All(AllLogs.HostFolder), DateTime.Now), cancel);
            if (board == null)
                await Say(TelegramHub.List([], DateTime.Now), null, false);
            else if (await talk.Picture(board, "", [[new("🔄 Yenile", "pano"), new("📸 Ekranlar", "ekran hepsi"), new("🤖 Botlar", "botlar")]]) is string wrong)
                WriteLog(wrong);
            return true;
        }
        bool alone = !text.Trim().Contains(' ');
        if (command is not ("botlar" or "bot" or "hepsi") && !TelegramHub.Passed.Contains(command) && command is not ("d" or "status" or "stop" or "start" or "yenidenbaslat"))
            return false;
        if (command == "start" && alone)
            return false; // Telegram's own first word
        var bots = await Task.Run(HubBots, cancel);
        string mine = _engine?.CharacterName ?? "";
        // "durum" with several bots, or none on this computer: the list of them all.
        bool list = command is "botlar" or "bot" or "hepsi" || alone && command is "durum" or "d" or "status" && bots.Any(b => !b.Name.Equals(mine, StringComparison.OrdinalIgnoreCase));
        if (list)
        {
            await Say(TelegramHub.List(bots, DateTime.Now), TelegramHub.ListButtons(bots), true);
            return true;
        }
        List<string> names = [.. bots.Select(b => b.Name)];
        if (mine.Length > 0 && !names.Contains(mine, StringComparer.OrdinalIgnoreCase))
            names.Add(mine);
        // No game here: which of them is asked.
        if (alone && _engine == null && names.Count > 0 && command is "ekran" or "dur" or "basla" or "restart" or "kapat" or "sat" or "kanal")
        {
            await Say(command switch { "ekran" => "📸 Hangi botun ekranı?", "dur" => "⏹ Hangisi durdurulsun?", "basla" => "▶ Hangisi başlatılsın?", "restart" => "♻ Hangisinin oyunu yeniden açılsın?", "sat" => "💰 Hangisi satıcıya gitsin?", "kanal" => "🔀 Hangisi kanal değiştirsin?", _ => "Hangisinin oyunu kapatılsın?" },
                [.. names.Select(n => new TelegramButton(n, command + " " + n)).Append(new TelegramButton("Hepsi", command + " hepsi")).Chunk(2)], false);
            return true;
        }
        // The center alone: nothing here to start or stop, and no bot is heard of.
        if (alone && CenterOnly && names.Count == 0)
        {
            await Say(TelegramHub.List([], DateTime.Now), null, true);
            return true;
        }
        // The game closed: its last character still means this computer.
        string here = mine.Length > 0 ? mine : _lastCharacter.Length > 0 ? _lastCharacter : _profile.LastCharacter;
        var meantBots = TelegramHub.Parse(text, names) ?? (here.Length > 0 ? TelegramHub.Parse(text, [here]) : null);
        if (meantBots == null && names.Count > 0 && TelegramHub.Unknown(text) is { } unknown)
        {
            await Say($"⚠ \"{unknown}\" adlı bottan şu an haber yok; hiçbir şey yapılmadı.", TelegramHub.ListButtons(bots), false);
            return true;
        }
        if (meantBots is not var (what, whom))
            return false;
        // Asked together: one that doesn't answer holds nobody.
        var answers = await Task.WhenAll(whom.Select(async n => (Name: n, Answer: await HubOrderAsync(n, what, here))));
        // The screens of several as one picture.
        if (answers.Count(a => a.Answer.Picture != null) > 1
            && ScreenGrid.Make([.. answers.Where(a => a.Answer.Picture != null).Select(a => (a.Name, bots.Find(b => b.Name == a.Name) is { } of ? TelegramHub.Brief(of) : "", a.Answer.Picture!))]) is { } together)
        {
            if (await talk.Picture(together, $"📸 {DateTime.Now:HH:mm}", [[new("🔄 Yenile", "ekran hepsi"), new("🤖 Botlar", "botlar")]]) is string error)
                WriteLog(error);
            answers = [.. answers.Where(a => a.Answer.Picture == null)];
        }
        foreach (var (name, (words, picture)) in answers)
        {
            bool running = what switch { "dur" or "kapat" => false, "basla" or "restart" or "guncelle" => true, _ => bots.Find(b => b.Name == name)?.Card.Running ?? true };
            var buttons = TelegramHub.BotButtons(name, running);
            if (picture != null)
            {
                if (await talk.Picture(picture, $"📸 {name}" + (words.Length > 0 ? " · " + words : ""), whom.Length == 1 ? buttons : null) is string error)
                    WriteLog(error);
            }
            else if (whom.Length == 1)
                await Say(what == "durum" ? words : $"👤 {name}\n{words}", buttons, what == "durum");
        }
        if (whom.Length > 1 && answers.Where(a => a.Answer.Picture == null).ToList() is { Count: > 0 } said)
            await Say(string.Join("\n\n", said.Select(a => $"👤 {a.Name}\n{a.Answer.Text}")), [[new("🤖 Botlar", "botlar")]], false);
        return true;
    }

    /// <summary>The market's wanted list, read and changed from Telegram. On the window's thread.</summary>
    private async Task<(string Text, TelegramButton[][]? Buttons)> TelegramWantsAsync(string command, string words, CancellationToken cancel)
    {
        if (command == "izle" && words.Length == 0)
            return (TelegramWants.Use, null);
        var source = await Task.Run(ItemSearchSource, cancel);
        List<MarketListing> sales = source.Book?.AllListings().ToList() ?? [];
        string head = "";
        if (command == "izle")
        {
            var (item, most) = TelegramWants.Read(words);
            if (item.Length < 3)
                return (TelegramWants.Use, null);
            string? kind = await Task.Run(() => MarketAnswers.Pick(new ItemSearch(sales), item), cancel);
            var want = TelegramWants.Want(item, most, kind, item.IndexOf('+'));
            (head, bool changed) = TelegramWants.Add(_profile.MarketWanted, want);
            if (changed)
                Changed();
            return (head + (kind == null && sales.Count > 0 ? "\n⚠ Okunan dükkânlarda bu adda satan yok; ad yazdığın gibi aranacak." : ""), [[new("🎯 Arananlar", "arananlar"), new("🗑 Vazgeç", TelegramWants.Buttons([want])[0][0].Command)]]);
        }
        if (command == "birak")
        {
            if (TelegramWants.Meant(_profile.MarketWanted, words) is { } gone)
            {
                _profile.MarketWanted.Remove(gone);
                Changed();
                head = $"🗑 Çıkarıldı: {gone.Label()}\n\n";
            }
            else
                head = $"\"{words}\" listede bulunamadı.\n\n";
        }
        MarketWant[] list = [.. _profile.MarketWanted];
        return (head + await Task.Run(() => TelegramWants.List(list, w => sales.Where(s => w.Matches(s.Name, s.Bonuses)).MinBy(s => s.UnitPrice)), cancel), TelegramWants.Buttons(list));

        void Changed()
        {
            SaveProfile();
            WriteLog("🎯 Aranan listesi Telegram'dan değişti: " + (_profile.MarketWanted.Count == 0 ? "boş" : string.Join(", ", _profile.MarketWanted.Select(w => w.Label()))) + ".");
            ReloadSettings();
        }
    }

    /// <summary>One bot does what was written: here, or on its own computer.</summary>
    private async Task<(string Text, byte[]? Picture)> HubOrderAsync(string name, string what, string mine)
    {
        if (name.Equals(mine, StringComparison.OrdinalIgnoreCase))
            return await ObeyAsync(what);
        if (await LiveLine.OrderAsync(name, what, TimeSpan.FromSeconds(what == "ekran" ? 25 : 15)) is { } answer)
            return (answer.Text, answer.Picture);
        return (LiveLine.Up ? "⚠ Cevap gelmedi; o makinedeki PARDUS kapalı, donmuş ya da eski sürümde olabilir." : "⚠ Anlık takip hattı şu an kopuk; birazdan yeniden dene.", null);
    }

    /// <summary>A command from another computer's Telegram (or this one's): only those of <see cref="TelegramHub.Passed"/>. On the window's thread.</summary>
    private async Task<(string Text, byte[]? Picture)> ObeyAsync(string text)
    {
        string command = TelegramNotifier.Command(text);
        if (!TelegramHub.Passed.Contains(command))
            return ("⚠ Bu komut uzaktan yapılmaz.", null);
        if (command is not ("durum" or "ekran"))
            WriteLog($"Uzaktan komut geldi: {(command == "yaz" ? "yaz" : text.Trim())}");
        switch (command)
        {
            case "ekran":
                return await Task.Run(() => ScreenAsk.Take(_engine, ScreenAsk.PoolSide)) is { } picture ? ("", picture) : ("Ekran resmi alınamadı.", null);
            case "durum":
                return (StatusTitle(_engine?.CharacterName ?? "") + "\n" + TelegramStatus(), null);
            case "guncelle":
                if (_updating || _updatingAll || _checkingUpdate)
                    return ("⬆ Güncelleme zaten denetleniyor ya da kuruluyor.", null);
                Background.Forget(UpdateAndResumeAsync(null), "Güncelleme");
                return ("⬆ Yeni sürüm denetleniyor; varsa kurulup kaldığı yerden devam edilecek.", null);
            case MachineCare.ShutDown:
                return (ShutDownCommand(), null);
            default:
                return (TelegramMessage(text, ""), null);
        }
    }

    private async Task<string?> TelegramScreenshotAsync(string token, string chat, CancellationToken cancel)
    {
        var engine = _engine;
        if (engine == null) return "Oyun penceresi bağlı değil.";
        long requested = Stopwatch.GetTimestamp();
        try
        {
            while (Stopwatch.GetElapsedTime(requested) < TimeSpan.FromSeconds(4))
            {
                cancel.ThrowIfCancellationRequested();
                if (engine != _engine || !WindowService.IsAlive(engine.Window, out _)) return "Oyun penceresi kapandı veya bağlantı değişti.";
                if (engine.GameMinimized) return "Oyun penceresi küçültülmüş; fotoğraf için bilgisayarda oyunu geri aç.";
                if (!engine.UsesWindowCapture) return "Bu ekran yakalama yöntemiyle oyunun fotoğrafı gönderilemiyor.";
                using var image = engine.CopyWindowFrameSince(requested);
                if (image == null)
                {
                    await Task.Delay(100, cancel);
                    continue;
                }
                byte[] jpeg = await Task.Run(() => ScreenshotJpeg(image), cancel);
                if (!_profile.TelegramCommands || !_profile.TelegramEnabled || _profile.TelegramToken != token ||
                    _profile.TelegramChatId.Trim() != chat || engine != _engine) return null;
                return await TelegramNotifier.SendScreenshotAsync(token, chat, jpeg, cancel);
            }
            return "Oyun penceresinden dört saniye içinde yeni görüntü alınamadı.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            return "Oyun penceresinin görüntüsü hazırlanamadı.";
        }
    }

    internal static byte[] ScreenshotJpeg(Bitmap image)
    {
        double scale = Math.Min(1d, 2560d / Math.Max(image.Width, image.Height));
        using var resized = new Bitmap(image, Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
        using (var g = Graphics.FromImage(resized))
            ScreenAsk.HideAccount(g, image, (double)resized.Width / image.Width);
        using var buffer = new MemoryStream();
        resized.Save(buffer, System.Drawing.Imaging.ImageFormat.Jpeg);
        return buffer.ToArray();
    }

    /// <summary>
    /// An answer to a whisper notice ("Yanıtla" on "💬 Fısıltı — Ali …") is sent to that player in the
    /// game; "yaz Ali merhaba" too. Anything else is a command (durum / dur / başla).
    /// </summary>
    private string TelegramMessage(string text, string replyTo)
    {
        if (WhisperSender.WhisperFrom(replyTo) is string player)
            return Whisper(WhisperInbox.CharacterOf(replyTo), player, text.Trim());
        string command = TelegramNotifier.Command(text);
        // Telegram writes "/start" by itself when the bot is first opened: the list, not the farm started.
        if (command == "start" && text.TrimStart().StartsWith('/'))
            return TelegramText.Help;
        if (command is "yaz" or "cevap")
        {
            string rest = text.Trim().TrimStart('/');
            rest = rest[(rest.IndexOf(' ') is int space and > 0 ? space + 1 : rest.Length)..];
            // Answering a notice of another character ("Yanıtla" + "yaz Ali …"): written from that character.
            return WhisperSender.Parse(rest) is (string to, string message)
                ? Whisper(WhisperInbox.CharacterOf(replyTo), to, message)
                : "✍ Kullanım: yaz İsim mesaj\nÖrnek: yaz Ali selam, birazdan geliyorum\nYa da fısıltı bildirimine \"Yanıtla\" deyip cevabını yaz.";
        }
        return TelegramCommand(command, text);
    }

    /// <summary>
    /// A message to a player from <paramref name="character"/>'s game: this one's when it plays it (or none
    /// is named), else handed to the SekoBot that plays it (only the first SekoBot reads Telegram).
    /// </summary>
    private string Whisper(string? character, string to, string text)
    {
        string mine = _engine?.CharacterName ?? "";
        if (character == null || character.Equals(mine, StringComparison.OrdinalIgnoreCase))
            return _engine?.QueueWhisper(to, text) ?? "Oyun bağlı değil.";
        if (WhisperInbox.SekoBotOf(character) is int other && other != Instance.Number)
            return WhisperInbox.Send(other, to, text)
                ? $"✉ {character} ({other}. PARDUS) {to} kişisine yazacak: \"{text}\". Gidince ondan haber gelir."
                : "Mesaj öbür PARDUS'a iletilemedi; birazdan tekrar dene.";
        if (LiveLine.Up)
        {
            Background.Forget(FarWhisperAsync(character, to, text), "Uzaktaki bota mesaj");
            return $"✉ {character} (öbür makine) {to} kişisine yazacak: \"{text}\".";
        }
        return $"{character} şu an açık bir PARDUS'ta görünmüyor; mesaj gönderilemedi.";
    }

    private async Task FarWhisperAsync(string character, string to, string text)
    {
        if (await LiveLine.OrderAsync(character, $"yaz {to} {text}", TimeSpan.FromSeconds(15)) == null
            && await TelegramNotifier.SendAsync(_profile.TelegramToken, _profile.TelegramChatId, $"⚠ {character} cevap vermedi; {to} kişisine mesaj gitmedi.") is string error)
            WriteLog(error);
    }

    /// <summary>Answers the first SekoBot handed to this one (its character was whispered to): written in this game.</summary>
    private void CheckWhisperInbox()
    {
        if (_engine is not { } engine)
            return;
        List<WhisperInbox.Letter> letters;
        try { letters = WhisperInbox.Take(Instance.Number); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        foreach (var letter in letters)
        {
            string result = engine.QueueWhisper(letter.To, letter.Text);
            WriteLog(result);
            engine.Notify(result);
        }
    }

    /// <summary>"basla pazar": the work named; null: none, the one it is set to.</summary>
    internal static int? WorkMeant(string text) => text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } words
        ? Config.CharacterSettings.Fold(words[^1]) switch { "farm" => FarmMode, "pazar" => MarketMode, "balik" => FishingMode, _ => null } : null;

    /// <summary>Another work asked for while one goes on: begun once that has stopped (a fight is finished first).</summary>
    private (int Mode, DateTime AskedUtc)? _switchTo;

    private void SwitchTick()
    {
        if (_switchTo is not var (mode, asked))
            return;
        if (DateTime.UtcNow - asked > TimeSpan.FromMinutes(3))
        {
            _switchTo = null;
            WriteLog($"⚠ Çalışan iş 3 dakikada durmadı; {ModeName(mode)} başlatılmadı.");
        }
        else if (ActiveWork == null && DateTime.UtcNow - asked > TimeSpan.FromSeconds(3))
        {
            _switchTo = null;
            SetMode(mode);
            string text = TelegramCommand("basla");
            _engine?.Notify(text);
        }
    }

    /// <summary>This computer shut down, told from the main one (a virtual machine; never the main one itself).</summary>
    private string ShutDownCommand()
    {
        if (Native.Machines.Here)
            return "⚠ Burası ana bilgisayar; uzaktan kapatılmaz.";
        if (!CancelGoingOn("bilgisayar kapatılıyor") && ActiveWork != null)
            StopBot("bilgisayar kapatılıyor", byUser: true);
        _switchTo = null;
        WriteLog("🔌 Merkez'den kapatıldı: Windows 15 saniye sonra kapanacak.");
        try
        {
            using var _ = Process.Start(new ProcessStartInfo("shutdown", "/s /t 15") { UseShellExecute = false, CreateNoWindow = true });
            return "🔌 Bilgisayar kapanıyor.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return $"⚠ Bilgisayar kapatılamadı: {ex.Message}";
        }
    }

    internal static string? ActiveWorkName(bool farm, bool market, bool fishing, bool area) =>
        fishing ? ModeName(FishingMode) : market ? ModeName(MarketMode) : farm ? ModeName(FarmMode)
        : area ? "alan taraması" : null;

    private string? ActiveWork => _engine is { } e
        ? ActiveWorkName(e.BotRunning, e.ScanningMarket, e.Fishing, e.ScanningArea) : null;

    private string TelegramCommand(string command, string text = "")
    {
        switch (command)
        {
            case "yardim" or "help" or "komutlar" or "komut" or "?":
                return TelegramText.Help;
            case "durum" or "status" or "d":
                return AllStatuses();
            case "dur" or "stop":
                if (_ipBack != null && _engine == null) { _ipBack = null; WriteLog("⏹ Eski IP beklenmiyor artık; oyun açılmayacak."); return "⏹ Eski IP'nin dönmesi artık beklenmiyor; oyun kendiliğinden açılmayacak.\nAçmak için: /basla"; }
                if (CancelGoingOn("Telegram'dan durduruldu")) return "⏹ Mola / yeniden giriş iptal edildi; bot durdu.\nYeniden başlatmak için: /basla";
                if (ActiveWork is not string stopping) return "⏸ Bot zaten duruyor.\nBaşlatmak için: /basla";
                StopBot("Telegram'dan durduruldu", byUser: true, afterFight: true);
                return $"⏹ Durduruluyor ({stopping}); dövüşteyse dövüş bitince duracak.\nDurumu görmek için: /durum";
            case "restart" or "yenidenbaslat":
                return OpenGameCommand(false, "Telegram'dan oyun açıldı") ?? RestartGameCommand();
            case "kapat" or "oyunukapat" or "close":
                return CloseGameCommand();
            case "sat":
                return _engine?.SellSoon() ?? "⚠ Oyun bağlı değil.";
            case "kanal":
                return _engine?.ChannelSoon() ?? "⚠ Oyun bağlı değil.";
            case "basla" or "start":
                if (WorkMeant(text) is int meant)
                {
                    if (ActiveWork is string going && going != ModeName(meant))
                    {
                        StopBot($"{ModeName(meant)} için durduruldu", byUser: true, afterFight: true);
                        _switchTo = (meant, DateTime.UtcNow);
                        return $"🔁 {char.ToUpper(going[0])}{going[1..]} durduruluyor; durunca {ModeName(meant)} başlayacak.";
                    }
                    if (meant != _mode)
                        SetMode(meant);
                }
                if (ActiveWork is string active) return $"▶ Bot zaten çalışıyor ({active}).\nDurumu görmek için: /durum";
                if (_updating || _updatingAll) return "⬆ PARDUS şu an güncelleniyor; bitince bot kendisi devam eder.";
                if (_engine is not { } engine) return OpenGameCommand(true, "Telegram'dan başlatıldı") ?? "⚠ Başlatılamadı: oyun bağlı değil.";
                // On the login screen or the character select: logged in, "Başla" pressed, then the work started.
                if (EnterGameAndWork(engine, "Telegram'dan başlatıldı", _mode) is string entering) return entering;
                bool started = TryStartMode(engine, _mode, _dryRun.Checked, out string error);
                if (started) _stopReason = null;
                UpdateControls();
                UpdateStats();
                string reply = started ? $"▶ {char.ToUpper(ModeName(_mode)[0])}{ModeName(_mode)[1..]} başladı.\nDurumu görmek için: /durum" : $"⚠ Başlatılamadı: {error}";
                WriteLog(reply);
                return reply;
            default:
                return TelegramText.Unknown(text);
        }
    }

    private DateTime _statusSharedAt;

    /// <summary>This SekoBot's status for "durum" on Telegram: every SekoBot writes it (durum-N.txt) every
    /// 10 s, the first one (the one Telegram talks to) puts them all together.</summary>
    private DateTime _cardMadeAt;
    private string _cardMadeFor = "";

    private void ShareStatus(string name)
    {
        // Sent on once a second: no need to be made more often.
        if (DateTime.UtcNow - _cardMadeAt >= TimeSpan.FromSeconds(1) || name != _cardMadeFor)
        {
            (_cardMadeAt, _cardMadeFor) = (DateTime.UtcNow, name);
            ShareCard(name);
        }
        if (DateTime.UtcNow - _statusSharedAt < TimeSpan.FromSeconds(10))
            return;
        _statusSharedAt = DateTime.UtcNow;
        try
        {
            Directory.CreateDirectory(ProfileStore.Directory);
            File.WriteAllText(StatusFile(Instance.Number), StatusTitle(name) + "\n" + TelegramStatus());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>This bot's column in "Tüm günlükler" (written by <see cref="AllLogs"/>'s own thread).</summary>
    private void ShareCard(string name)
    {
        var e = _engine;
        var sum = SummaryNow();
        var session = e?.Stats.Session;
        var (hp, mp) = e == null ? (null, null) : _profile.ScreenPlay ? e.VisionPotionsLeft : e.PotionsLeft();
        var state = e?.State;
        AllLogs.Show(new BotCard(name, e?.World?.Level ?? e?.VisionExp?.Last?.Level ?? 0, sum.Now, sum.NowTone,
            e is { BotRunning: true } or { ScanningMarket: true } or { Fishing: true }, state?.Hp, state?.Mp,
            e?.World?.Progress?.FreeSlots(), hp, mp,
            _profile.ScreenPlay ? e?.VisionKills ?? 0 : session?.Kills ?? 0, _profile.ScreenPlay ? e?.VisionExp?.Gained ?? 0 : session?.Exp ?? 0,
            _profile.ScreenPlay ? e?.VisionYang ?? 0 : session?.Yang ?? 0, _profile.ScreenPlay ? e?.VisionDeaths ?? 0 : e?.Stats.Deaths ?? 0,
            sum.RunTime, sum.Alerts.Count > 0 ? sum.Alerts[0].Text : "", _link?.PublicIp ?? "", Environment.MachineName,
            e is { Fishing: true } or { FishingPaused: true } ? "Balık" : e is { ScanningMarket: true } ? "Pazar" : e is { BotRunning: true } ? "Farm" : "",
            Money: e?.World?.Progress?.Yang, Bag: BagNow(e?.World?.Progress), Use: _profile.ScreenPlay ? null : e?.TimeUse.Minutes,
            Potions: _profile.ScreenPlay || session == null ? null : session.HpPotionsUsed + session.MpPotionsUsed, Place: e?.PlaceNow(), Death: e?.LastDeath is { } death && DateTime.Now - death.At < TimeSpan.FromMinutes(10) ? death : null,
            Got: _profile.ScreenPlay ? null : e?.DayItems.Today(name, DateTime.Now),
            LevelExp: _profile.ScreenPlay ? null : e?.World?.Progress?.Exp, LevelLeft: _profile.ScreenPlay ? null : e?.World?.Progress?.NeedExp,
            Ping: _link?.PingMs, Vpn: _link?.Vpn ?? "", Link: _link?.Meter.Recent(), Points: _profile.ScreenPlay ? "" : e?.PointsLeft ?? "", Shops: e?.MarketNote, Bonus: e?.Bonus?.Exp, Cards: Native.Machines.CardsHere()));
    }

    private (DateTime At, BagLot[]? Lots) _bagLots;

    /// <summary>The bag for "Servet" (put together again every half minute at most).</summary>
    private BagLot[]? BagNow(SekoBot.Memory.CharacterProgress? progress)
    {
        if (progress is not { Inventory.Count: > 0 })
            return null;
        if (_bagLots.Lots == null || DateTime.UtcNow - _bagLots.At > TimeSpan.FromSeconds(30))
            _bagLots = (DateTime.UtcNow, Wealth.Lots(progress.Inventory));
        return _bagLots.Lots;
    }

    private static string StatusFile(int number) => Path.Combine(ProfileStore.Directory, $"durum-{number}.txt");

    private static string StatusTitle(string name) =>
        $"👤 {(name.Length > 0 ? name : "Karakter henüz bilinmiyor")}" + (Instance.IsFirst ? "" : $" · {Instance.Number}. PARDUS");

    /// <summary>"durum": this SekoBot's status and every other SekoBot's open now (written within the last minute).</summary>
    private string AllStatuses()
    {
        var parts = new List<string> { StatusTitle(_engine?.CharacterName ?? "") + "\n" + TelegramStatus() };
        for (int n = 1; n <= 6; n++)
        {
            if (n == Instance.Number)
                continue;
            try
            {
                var file = new FileInfo(StatusFile(n));
                if (file.Exists && DateTime.UtcNow - file.LastWriteTimeUtc < TimeSpan.FromMinutes(1))
                    parts.Add(File.ReadAllText(file.FullName).Trim());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return string.Join("\n\n", parts);
    }

    private string TelegramStatus()
    {
        if (_engine == null)
            return "🔌 PARDUS açık ama oyun bağlı değil.\nOyunu açıp farmı başlatmak için: /basla";
        if (_profile.ScreenPlay)
            return VisionTelegramStatus(_engine);
        var s = _engine.Stats;
        var world = _engine.World;
        var lines = new List<string> { _engine.BotRunning ? "▶ Bot çalışıyor" : WaitingToGoOn ? "▶ Bot çalışıyor · " + WaitingText() : "⏸ Bot duruyor" + (_stopReason != null ? $" ({_stopReason})" : "") };
        if (_engine.ScanningMarket)
        {
            var c = _engine.MarketCounts;
            lines.Add((_engine.MarketWatching ? $"🔁 Pazar takibi ({c.Round}. tur)" : "🛒 Pazar taraması") +
                      $": {c.Read:N0} dükkan okundu{(_engine.MarketNote is { PerMinute: > 0 } note ? $" (dakikada {note.Pace})" : "")}, {c.Deals} kelepir, {c.Wanted} aranan bulundu");
        }
        if (world is { Progress: { } progress })
            lines.Add($"Sv {world.Level} · %{100.0 * progress.Exp / Math.Max(1, progress.Exp + progress.NeedExp):0.0}" +
                      (s.Session?.ToLevel is TimeSpan t ? $" (seviyeye ~{Duration(t)})" : ""));
        if (world?.Stats is { } stats)
            lines.Add($"Can %{stats.HpFraction * 100:0} · MP %{stats.MpFraction * 100:0}");
        // GÖRÜNTÜ: the mobs / EXP / yang of the memory not there (it would say 0): the screen's own counts below.
        if (_profile.ScreenPlay && s.BotUptime.TotalMinutes >= 1)
            lines.Add($"{Duration(s.BotUptime)}: {_engine.VisionKills:N0} mob, yang {Short(_engine.VisionYang)}, {_engine.VisionItems:N0} eşya");
        else if (s.Session is { } session && s.BotUptime.TotalMinutes >= 1)
        {
            double hours = s.BotUptime.TotalHours;
            lines.Add($"{Duration(s.BotUptime)}: {session.Kills:N0} mob, {Short(session.Exp)} EXP (saatte {Short((long)(session.Exp / hours))}), yang {Short(session.Yang)}");
        }
        // GÖRÜNTÜ: the EXP by the character window read once a minute.
        if (_profile.ScreenPlay && _engine.VisionExp is { Last: { } sheet } exp)
            lines.Add($"Sv {sheet.Level} · bu oturumda {Short(exp.Gained)} EXP" + (exp.PerHour is double rate ? $" (saatte {Short((long)rate)})" : "")
                      + $" · seviyeye {Short(sheet.Needed)} EXP" + (exp.ToLevel is { } left ? $" (~{Duration(left)})" : ""));
        var (hp, mp) = _profile.ScreenPlay ? _engine.VisionPotionsLeft : _engine.PotionsLeft();
        lines.Add($"İksir: HP {Count(hp)} · MP {Count(mp)}");
        if (world != null)
        {
            lines.Add($"Harita {world.MapName}, yakında {world.OtherPlayers} oyuncu");
            // The nearest five: name, level, class, guild, how far.
            foreach (var pl in (world.Players ?? []).OrderBy(pl => pl.Position.DistanceXY(world.Player)).Take(5))
            {
                var bits = new List<string> { pl.IsGm ? "GM " + pl.Name : pl.Name };
                if (pl.Level > 0) bits.Add($"Sv {pl.Level}");
                if (LiveMap.PlayerClass(pl.Class) is { Length: > 0 } cls) bits.Add(cls);
                if (LiveMap.EmpireName(pl.Empire) is { Length: > 0 } empire) bits.Add(empire);
                if (pl.Guild.Length > 0) bits.Add($"[{pl.Guild}]");
                bits.Add($"{pl.Position.DistanceXY(world.Player) / 100:0} m");
                lines.Add("  👤 " + string.Join(" · ", bits) + (pl.TargetsMe ? " ⚠ seni hedef aldı" : ""));
            }
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// "durum" in GÖRÜNTÜ mode: what the bot does, the bars, then this run's numbers, the bag and the potions —
    /// everything read from the screen (no game memory).
    /// </summary>
    private string VisionTelegramStatus(BotEngine e)
    {
        var s = e.Stats;
        bool running = e.BotRunning;
        var lines = new List<string>();
        if (running)
            lines.Add("▶ Çalışıyor" + (s.BotUptime.TotalMinutes >= 1 ? " · " + Duration(s.BotUptime) : ""));
        else if (WaitingToGoOn)
            lines.Add("⏳ " + WaitingText().TrimStart('☕', '⏳', ' '));
        else if (_visionOut)
            lines.Add("🔌 Oyundan düşüldü; bot giriş ekranında, kendisi yeniden girmeye çalışıyor");
        else
            lines.Add("⏸ Duruyor" + (_stopReason != null ? $" · {_stopReason}" : ""));
        if (running && e.VisionDoingText is { Length: > 0 } doing && doing != "Durduruldu")
            lines.Add("🎯 " + doing);
        if (e.State is { } state && (state.Hp != null || state.Mp != null))
            lines.Add((state.Hp is double hp ? "❤ Can " + TelegramText.Bar(hp) : "❤ Can —") +
                      (state.Mp is double mp ? $" · 💧 Mana %{mp * 100:0}" : ""));
        if (e.VisionExp is { Last: { } sheet } exp)
            lines.Add($"⭐ Sv {sheet.Level}" + (exp.Gained > 0 ? $" · bu oturumda {Short(exp.Gained)} EXP" : "")
                      + (exp.PerHour is double rate ? $" (saatte {Short((long)rate)})" : "")
                      + (exp.ToLevel is { } left ? $" · seviyeye ~{Duration(left)}" : ""));
        if (running || s.BotUptime.TotalMinutes >= 1)
        {
            int deaths = e.VisionDeaths;
            lines.Add($"⚔ {e.VisionKills:N0} mob · 📦 {e.VisionItems:N0} eşya · 💰 {Short(e.VisionYang)} yang"
                      + (deaths > 0 ? $" · 💀 {deaths} ölüm" : " · ölüm yok"));
        }
        var (bag, bagSub, _) = BagWords(e);
        if (bag != "—")
            lines.Add("🎒 Çanta: " + bag + (bagSub.Length > 0 ? $" ({bagSub})" : ""));
        var (hpLeft, mpLeft) = e.VisionPotionsLeft;
        if (hpLeft != null || mpLeft != null)
            lines.Add($"🧪 İksir: kırmızı {Count(hpLeft)} · mavi {Count(mpLeft)}"
                      + (hpLeft is int few && _profile.BuyPotions && few < _profile.BuyPotionsBelow ? " (azaldı, satıcıdan alınacak)" : ""));
        string area = SekoBot.Vision.VisionAreas.Selected;
        if (area.Length > 0)
            lines.Add("🗺 Farm alanı: " + area);
        return string.Join("\n", lines);
    }
}
