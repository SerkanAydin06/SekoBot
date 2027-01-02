using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Update;

namespace SekoBot.UI;

/// <summary>The report picture on Telegram: asked for ("/rapor"), and yesterday's by itself every morning, from the computer
/// that keeps all the bots' logs.</summary>
internal sealed partial class MainForm
{
    private const int ReportHour = 9;
    private static string ReportNote => Path.Combine(ProfileStore.Directory, "rapor-gonderildi.txt");
    private bool _reporting;

    private async Task<string?> TelegramReportAsync(string token, string chat, string words, CancellationToken cancel)
    {
        var span = ReportPicture.SpanOf(words);
        if (!Directory.Exists(AllLogs.HostFolder))
            return "📊 Rapor yalnız \"Tüm günlükler\"in açıldığı bilgisayardan alınır.";
        return await SendReportAsync(token, chat, span, cancel) switch
        {
            null => null,
            "" => $"📊 {ReportPicture.TitleOf(span, DateTime.Now)}: kayıt yok.",
            var error => error,
        };
    }

    /// <returns>Null: sent. Empty: nobody worked then. Else what went wrong.</returns>
    private static async Task<string?> SendReportAsync(string token, string chat, Growth.Span span, CancellationToken cancel)
    {
        var now = DateTime.Now;
        var (all, book) = await Task.Run(() => (Growth.All(AllLogs.HostFolder), PlayerBook.Read(AllLogs.HostFolder)), cancel);
        return ReportPicture.Make(all, span, now, ReportPicture.Killers(book, span, now)) is { } picture
            ? await TelegramNotifier.SendScreenshotAsync(token, chat, picture, cancel, buttons: ReportPicture.Buttons) : "";
    }

    /// <summary>After nine in the morning, once a day: yesterday's picture.</summary>
    private async void MorningReport()
    {
        var now = DateTime.Now;
        if (_reporting || now.Hour < ReportHour || !_profile.TelegramReport || !_profile.TelegramEnabled || !Instance.IsFirst || !AllLogs.Listening
            || _profile.TelegramToken.Length == 0 || _profile.TelegramChatId.Length == 0)
            return;
        _reporting = true;
        try
        {
            string today = now.ToString("yyyy-MM-dd");
            if (File.Exists(ReportNote) && File.ReadAllText(ReportNote).Trim() == today)
            {
                await Task.Delay(TimeSpan.FromMinutes(5));
                return;
            }
            string? error = await SendReportAsync(_profile.TelegramToken, _profile.TelegramChatId, Growth.Span.Yesterday, CancellationToken.None);
            if (error is null or "")
            {
                File.WriteAllText(ReportNote, today);
                if (error == null)
                    WriteLog("📊 Dünün raporu Telegram'a gönderildi.");
            }
            else
                await Task.Delay(TimeSpan.FromMinutes(10)); // no connection: tried again later
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(TimeSpan.FromMinutes(5)); }
        catch (Exception ex) { Background.Fault("Telegram raporu", ex); await Task.Delay(TimeSpan.FromHours(1)); }
        finally { _reporting = false; }
    }
}
