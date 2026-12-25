using SekoBot.Bot;
using SekoBot.Update;

namespace SekoBot.UI;

internal sealed record AskReply(string Text, TelegramButton[][]? Buttons = null, byte[]? Picture = null);

/// <summary>What is written in the center's box done by the same hands as Telegram's commands, answered in the center.</summary>
internal sealed partial class MainForm
{
    /// <param name="answer">Called for each answer, on the window's thread.</param>
    /// <param name="exact">A button of an answer, not somebody's words.</param>
    private async Task AskAsync(string typed, bool exact, Action<AskReply> answer)
    {
        try
        {
            var names = (await Task.Run(HubBots)).ConvertAll(b => b.Name);
            if (_engine?.CharacterName is { Length: > 0 } mine && !names.Contains(mine, StringComparer.OrdinalIgnoreCase))
                names.Add(mine);
            var machines = !exact && Native.Machines.Here ? (await Care.LookAsync()).ConvertAll(r => r.Machine.Name) : [];
            string text = Meaning.Of(typed, names, machines, exact);
            if (text.Contains(Meaning.Who, StringComparison.Ordinal))
            {
                if (names.Count == 0)
                {
                    answer(new("Şu an haber veren bot yok; botların PARDUS'u açık olmalı."));
                    return;
                }
                if (names.Count > 1)
                {
                    answer(new("Hangisi?", [.. names.Append("hepsi").Select(n => new TelegramButton(n == "hepsi" ? "Hepsi" : n, text.Replace(Meaning.Who, n))).Chunk(4)]));
                    return;
                }
                text = text.Replace(Meaning.Who, names[0]);
            }
            string command = TelegramNotifier.Command(text), words = MarketAnswers.Words(text);
            if (command is "ara" or "fiyat")
            {
                var (said, picture) = await MarketAnswerAsync(command == "fiyat", words, CancellationToken.None);
                string item = words.Trim();
                answer(new(said ?? "", item.Length == 0 ? null : [[command == "ara" ? new("📈 Fiyat geçmişi", "fiyat " + item) : new("🔎 Satanlar", "ara " + item), new("🎯 Aranan listesi", "arananlar")]], picture));
                return;
            }
            if (command == "rapor")
            {
                var (span, now) = (ReportPicture.SpanOf(words), DateTime.Now);
                var picture = await Task.Run(() => ReportPicture.Make(Growth.All(AllLogs.HostFolder), span, now, ReportPicture.Killers(PlayerBook.Read(AllLogs.HostFolder), span, now)));
                answer(new(picture == null ? $"{ReportPicture.TitleOf(span, now)}: kayıt yok." : "", [[new("Dün", "rapor dün"), new("Hafta", "rapor hafta"), new("Ay", "rapor ay")]], picture));
                return;
            }
            // One answer in several parts (the screens, then who gave none): the words under the picture don't take its place.
            AskReply? shown = null;
            void Part(string said, TelegramButton[][]? buttons, byte[]? picture) =>
                answer(shown = new(shown?.Picture != null && picture == null && shown.Text.Length > 0 ? shown.Text + "\n" + said : said, shown?.Picture != null && picture == null ? shown.Buttons ?? buttons : buttons, picture ?? shown?.Picture));
            var talk = new HubTalk((said, buttons, _) => { Part(said, buttons, null); return Task.CompletedTask; },
                (picture, said, buttons) => { Part(said, buttons, picture); return Task.FromResult<string?>(null); });
            if (!await HubAsync(text, talk, CancellationToken.None))
                answer(new($"Bunu yapamadım: \"{typed.Trim()}\". O adda bir bot olmayabilir.", [[new("🤖 Botlar", "botlar"), new("🗓 Planlar", "planlar")]]));
        }
        catch (Exception ex)
        {
            Background.Fault("Merkez komutu", ex);
            answer(new("⚠ Yapılamadı; ayrıntı PARDUS günlüğünde."));
        }
    }
}
