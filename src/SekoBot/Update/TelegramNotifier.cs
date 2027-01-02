using System.Net.Http.Json;
using System.Text.Json;

namespace SekoBot.Update;

/// <summary>
/// Sends messages to the user's own Telegram bot (made with @BotFather): the bot's token and the
/// user's chat number are set in the "Bildirim" tab. Only api.telegram.org is contacted.
/// </summary>
/// <summary>Something the user did in the chat: wrote a message, or pressed a button under one of ours.</summary>
/// <param name="Press">The press's own number, to be answered; empty: a written message.</param>
/// <param name="Message">The message whose button was pressed.</param>
internal sealed record TelegramSaid(long Id, string Chat, string Text, string ReplyTo = "", string Press = "", long Message = 0);

/// <summary>A button under a message: what it shows and the command it stands for (at most 64 bytes).</summary>
internal readonly record struct TelegramButton(string Text, string Command);

internal static class TelegramNotifier
{
    /// <summary>The buttons as Telegram wants them; null: none.</summary>
    private static object? Keyboard(TelegramButton[][]? rows) => rows is not { Length: > 0 } ? null
        : new { inline_keyboard = rows.Select(row => row.Where(b => System.Text.Encoding.UTF8.GetByteCount(b.Command) is > 0 and <= 64)
            .Select(b => new { text = b.Text, callback_data = b.Command }).ToArray()).Where(row => row.Length > 0).ToArray() };

    private static readonly HttpClient Http = new(KnownAddresses.Handler()) { Timeout = TimeSpan.FromSeconds(15) };

    private static string Url(string token, string method) => $"https://api.telegram.org/bot{token.Trim()}/{method}";

    /// <summary>Waits before a notice that could not be sent is tried again (the line was away for a moment, Telegram busy).</summary>
    internal static readonly TimeSpan[] TryAgain = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5),
        .. Enumerable.Repeat(TimeSpan.FromMinutes(10), 24)];
    /// <summary>The first of them, for who can't wait for hours (the watcher).</summary>
    internal const int FewTries = 3;
    /// <summary>A notice arriving this much later says when it was written.</summary>
    internal static readonly TimeSpan LateFrom = TimeSpan.FromMinutes(2);

    /// <summary>Like <see cref="SendAsync"/>, tried again when it did not go out (2026-12-20 17:01: a level up never arrived).</summary>
    /// <param name="waiting">Told once what is wrong, when the first few tries didn't help either and it goes on trying.</param>
    public static Task<string?> SendSurelyAsync(string token, string chatId, string text, TelegramButton[][]? buttons = null, int tries = int.MaxValue, Action<string>? waiting = null)
    {
        var written = DateTime.Now;
        return SurelyAsync(() => SendAsync(token, chatId, Late(text, written, DateTime.Now), buttons), Task.Delay, tries, waiting);
    }

    /// <summary>A notice that waited for the line says when it happened: Telegram shows only when it arrived.</summary>
    internal static string Late(string text, DateTime written, DateTime now) => now - written < LateFrom ? text
        : text + $"\n🕒 Olay saati: {(written.Date == now.Date ? written.ToString("HH:mm") : written.ToString("dd.MM HH:mm"))} (bağlantı yoktu, geç geldi)";

    internal static async Task<string?> SurelyAsync(Func<Task<string?>> send, Func<TimeSpan, Task> wait, int tries = int.MaxValue, Action<string>? waiting = null)
    {
        string? error = await send();
        int tried = 0;
        foreach (var pause in TryAgain.Take(tries))
        {
            if (error == null || !WorthAnotherTry(error))
                break;
            if (tried++ == FewTries)
                waiting?.Invoke(error);
            await wait(pause);
            error = await send();
        }
        return error;
    }

    private const string Unreachable = "Telegram'a ulaşılamadı: ", TooMany = "Telegram'a kısa sürede çok mesaj gitti";

    /// <summary>Not a wrong key or chat number: those stay wrong.</summary>
    internal static bool WorthAnotherTry(string error) =>
        error.StartsWith(Unreachable, StringComparison.Ordinal) || error.StartsWith(TooMany, StringComparison.Ordinal)
        || error.StartsWith("Telegram mesajı gönderilemedi (5", StringComparison.Ordinal);

    /// <returns>Null when sent, else what went wrong (Turkish, for the log).</returns>
    public static async Task<string?> SendAsync(string token, string chatId, string text, TelegramButton[][]? buttons = null)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId))
            return "Telegram ayarları eksik: bot anahtarı ve sohbet numarası girilmeli.";
        // Telegram takes 4096 characters a message ("durum" of several PARDUS could be longer): sent in parts.
        var parts = Parts(text);
        for (int i = 0; i < parts.Count; i++)
            if (await SendOneAsync(token, chatId, parts[i], i == parts.Count - 1 ? buttons : null) is string error)
                return error;
        return null;
    }

    /// <summary>The text cut into messages Telegram takes (at most <paramref name="most"/> characters), at blank lines, else lines.</summary>
    internal static List<string> Parts(string text, int most = 4000)
    {
        var parts = new List<string>();
        while (text.Length > most)
        {
            int cut = text.LastIndexOf("\n\n", most, StringComparison.Ordinal);
            if (cut <= 0)
                cut = text.LastIndexOf('\n', most - 1);
            if (cut <= 0)
                cut = most;
            parts.Add(text[..cut].TrimEnd());
            text = text[cut..].TrimStart('\n');
        }
        parts.Add(text);
        return parts;
    }

    /// <summary>One of our messages written anew in its place (a button under it was pressed). Null when done; the same words again are fine too.</summary>
    internal static async Task<string?> EditAsync(string token, string chatId, long message, string text, TelegramButton[][]? buttons, CancellationToken cancel)
    {
        try
        {
            using var response = await Http.PostAsJsonAsync(Url(token, "editMessageText"),
                new { chat_id = chatId.Trim(), message_id = message, text = Parts(text)[0], reply_markup = Keyboard(buttons) }, Plain, cancel);
            return response.IsSuccessStatusCode || (await response.Content.ReadAsStringAsync(cancel)).Contains("not modified", StringComparison.Ordinal)
                ? null : $"Telegram mesajı yenilenemedi ({(int)response.StatusCode}).";
        }
        catch (Exception ex) when (ex is HttpRequestException or UriFormatException or InvalidOperationException || ex is TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return Unreachable + ex.Message;
        }
    }

    /// <summary>Tells Telegram the press was taken (the button stops turning); <paramref name="note"/> shows for a moment.</summary>
    internal static async Task PressedAsync(string token, string press, string note, CancellationToken cancel)
    {
        try { using var _ = await Http.PostAsJsonAsync(Url(token, "answerCallbackQuery"), new { callback_query_id = press, text = note }, cancel); }
        catch (Exception ex) when (ex is HttpRequestException or UriFormatException or InvalidOperationException || ex is TaskCanceledException && !cancel.IsCancellationRequested) { }
    }

    /// <summary>No empty "reply_markup": Telegram refuses a null one.</summary>
    private static readonly JsonSerializerOptions Plain = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private static async Task<string?> SendOneAsync(string token, string chatId, string text, TelegramButton[][]? buttons = null)
    {
        try
        {
            using var response = await Http.PostAsJsonAsync(Url(token, "sendMessage"),
                new { chat_id = chatId.Trim(), text, reply_markup = Keyboard(buttons) }, Plain);
            if (response.IsSuccessStatusCode)
                return null;
            return (int)response.StatusCode switch
            {
                401 or 404 => "Telegram bot anahtarını kabul etmedi; @BotFather'ın verdiği anahtarı tam yapıştır.",
                400 or 403 => "Telegram bu sohbete yazamadı; sohbet numarasını kontrol et (\"Sohbeti bul\") ve botu engellemediğinden emin ol.",
                429 => TooMany + "; biraz sonra yine denenecek.",
                int code => $"Telegram mesajı gönderilemedi ({code}).",
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Unreachable + ex.Message;
        }
        catch (Exception ex) when (ex is UriFormatException or InvalidOperationException)
        {
            // A key with characters no web address may hold (pasted with something else).
            return "Telegram anahtarı geçersiz: " + ex.Message;
        }
    }

    internal static async Task<string?> SendScreenshotAsync(string token, string chatId, byte[] jpeg, CancellationToken cancel, string caption = "", TelegramButton[][]? buttons = null)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(chatId.Trim()), "chat_id");
        var photo = new ByteArrayContent(jpeg);
        photo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "photo", "oyun.jpg");
        if (caption.Length > 0)
            form.Add(new StringContent(caption.Length > 1000 ? caption[..1000] : caption), "caption");
        if (Keyboard(buttons) is { } keyboard)
            form.Add(new StringContent(JsonSerializer.Serialize(keyboard, Plain)), "reply_markup");
        try
        {
            using var response = await Http.PostAsync(Url(token, "sendPhoto"), form, cancel);
            return response.IsSuccessStatusCode ? null : $"Fotoğraf gönderilemedi (HTTP {(int)response.StatusCode}).";
        }
        catch (HttpRequestException) { return "Fotoğraf gönderilemedi; Telegram bağlantısı kurulamadı."; }
        catch (Exception ex) when (ex is UriFormatException or InvalidOperationException) { return "Telegram anahtarı geçersiz: " + ex.Message; }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return "Fotoğraf gönderimi zaman aşımına uğradı."; }
    }

    /// <summary>
    /// The command menu Telegram shows when "/" is typed in the chat (setMyCommands). Null when set, else why not.
    /// </summary>
    internal static async Task<string?> SetMenuAsync(string token, IEnumerable<(string Command, string Description)> menu, CancellationToken cancel)
    {
        try
        {
            var commands = menu.Select(m => new { command = m.Command, description = m.Description }).ToArray();
            using var response = await Http.PostAsJsonAsync(Url(token, "setMyCommands"), new { commands }, cancel);
            return response.IsSuccessStatusCode ? null : $"Telegram komut menüsü kurulamadı ({(int)response.StatusCode}).";
        }
        catch (Exception ex) when (ex is HttpRequestException or UriFormatException or InvalidOperationException
                                       || ex is TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return "Telegram komut menüsü kurulamadı: " + ex.Message;
        }
    }

    private static readonly HttpClient LongHttp = new(KnownAddresses.Handler()) { Timeout = TimeSpan.FromSeconds(45) };

    /// <summary>
    /// Messages written to the bot since <paramref name="offset"/>, waiting up to
    /// <paramref name="waitSeconds"/> for one (Telegram's long polling).
    /// </summary>
    /// <returns>Each message with the text of the message it answers ("Yanıtla" in Telegram), if any.</returns>
    public static async Task<(List<TelegramSaid> Messages, string? Error)> ReadAsync(
        string token, long offset, int waitSeconds, CancellationToken cancel)
    {
        var messages = new List<TelegramSaid>();
        try
        {
            using var response = await LongHttp.GetAsync(Url(token, $"getUpdates?offset={offset}&timeout={waitSeconds}"), cancel);
            // 409: another program reads this bot's messages too (the same bot key in a PARDUS on another computer).
            if ((int)response.StatusCode == 409)
                return (messages, "Telegram komutları okunamadı: bu Telegram botu başka bir bilgisayardaki PARDUS'ta da açık. " +
                                  "Ayarlar › Bildirim'de \"Telegram'dan komut al\"ı yalnız ana bilgisayarda açık bırak; öbür makinelerdeki botlar da oradan yönetilir (/botlar).");
            if (!response.IsSuccessStatusCode)
                return (messages, $"Telegram komutları okunamadı ({(int)response.StatusCode}).");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            messages = Said(json.RootElement);
            return (messages, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException
                                       or UriFormatException
                                       || ex is TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return (messages, "Telegram'a ulaşılamadı: " + ex.Message);
        }
    }

    /// <summary>What "getUpdates" brought.</summary>
    internal static List<TelegramSaid> Said(JsonElement root)
    {
        var messages = new List<TelegramSaid>();
        foreach (var update in root.GetProperty("result").EnumerateArray())
        {
            long id = update.GetProperty("update_id").GetInt64();
            string chat = "", text = "", replyTo = "", press = "";
            long of = 0;
            if (update.TryGetProperty("callback_query", out var pressed))
            {
                press = pressed.TryGetProperty("id", out var p) ? p.GetString() ?? "" : "";
                text = pressed.TryGetProperty("data", out var d) ? d.GetString() ?? "" : "";
                if (pressed.TryGetProperty("message", out var under))
                {
                    if (under.TryGetProperty("chat", out var uc) && uc.TryGetProperty("id", out var ui))
                        chat = ui.GetRawText();
                    if (under.TryGetProperty("message_id", out var um))
                        of = um.GetInt64();
                }
            }
            else if (update.TryGetProperty("message", out var message))
            {
                if (message.TryGetProperty("chat", out var c) && c.TryGetProperty("id", out var chatId))
                    chat = chatId.GetRawText();
                if (message.TryGetProperty("text", out var t))
                    text = t.GetString() ?? "";
                if (message.TryGetProperty("reply_to_message", out var r) && (r.TryGetProperty("text", out var rt) || r.TryGetProperty("caption", out rt)))
                    replyTo = rt.GetString() ?? "";
            }
            messages.Add(new(id, chat, text, replyTo, press, of));
        }
        return messages;
    }

    /// <summary>A command written to the bot, cleaned up: "/Durum " is "durum", "başla" is "basla".</summary>
    internal static bool IsUpdateCommand(string text, string replyTo) =>
        (text.TrimStart().StartsWith('/') || string.IsNullOrEmpty(replyTo)) && Command(text) == "guncelle"
        && !text.Trim().Any(char.IsWhiteSpace);

    public static string Command(string text) =>
        text.Trim().TrimStart('/').Split(' ', '@')[0].Replace("İ", "i").Replace("I", "ı").ToLowerInvariant()
            .Replace('ş', 's').Replace('ı', 'i').Replace('ğ', 'g').Replace('ü', 'u').Replace('ö', 'o').Replace('ç', 'c');

    /// <summary>The chat of the last message sent to the bot (the user writes to it once).</summary>
    public static async Task<(string? ChatId, string? Error)> FindChatAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return (null, "Önce bot anahtarını (token) yapıştır.");
        try
        {
            using var response = await Http.GetAsync(Url(token, "getUpdates"));
            if (!response.IsSuccessStatusCode)
                return (null, $"Anahtar kabul edilmedi ({(int)response.StatusCode}). @BotFather'ın verdiği anahtarı tam yapıştır.");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            string? chat = null;
            foreach (var update in json.RootElement.GetProperty("result").EnumerateArray())
                if (update.TryGetProperty("message", out var message) &&
                    message.TryGetProperty("chat", out var c) && c.TryGetProperty("id", out var id))
                    chat = id.GetRawText();
            return chat == null
                ? (null, "Sohbet bulunamadı: Telegram'da kendi botuna bir mesaj (ör. \"merhaba\") yaz, sonra \"Sohbeti bul\" düğmesine tekrar bas.")
                : (chat, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            return (null, "Telegram'a ulaşılamadı: " + ex.Message);
        }
        catch (Exception ex) when (ex is UriFormatException or InvalidOperationException)
        {
            // A key with a space or a sign no web address may hold (pasted with something else): the click crashed PARDUS.
            return (null, "Bot anahtarı geçersiz: @BotFather'ın verdiği anahtarı boşluksuz, tam yapıştır.");
        }
    }
}
