using SekoBot.Bot;
using SekoBot.Config;

namespace SekoBot.UI;

/// <summary>Back on the channel the character was on when the game was lost (the user, 2026-12-25).</summary>
internal sealed partial class MainForm
{
    private LastChannel? _lastChannel;
    private Task<(bool Done, string Text)>? _choosing;
    private string _channelTold = "";

    private LastChannel LastOne => _lastChannel ??= new();

    /// <summary>Before "Giriş Yap": the last channel chosen in the login screen. True: the button may be pressed (chosen or not).</summary>
    private bool _channelBoxMissing;

    private bool ChannelChosen(BotEngine e, DateTime now)
    {
        if (_choosing is { } job)
        {
            if (!job.IsCompleted)
                return false;
            _choosing = null;
            var (done, text) = job.IsCompletedSuccessfully ? job.Result : (false, "kanal seçimi yarıda kaldı");
            _channelBoxMissing = !done && text == BotEngine.NoChannelBox;
            string line = done ? $"📡 Giriş ekranı: {text}." : $"📡 Giriş ekranında {text}; oyuna girince önceki kanala ({LastOne.Back}) geçilecek.";
            if (line != _channelTold)
                WriteLog(_channelTold = line);
            return true;
        }
        if (LastOne.Channel == 0)
            return true;
        LastOne.GoBack();
        _enlargedAt = now; // not put back small in the middle of it
        _choosing = Task.Run(() => e.ChooseLoginChannelAsync(LastOne.Channel));
        _ = _choosing.ContinueWith(_ =>
        {
            try { BeginInvoke(() => Background.Step("Oyuna yeniden giriş", LoginTick)); }
            catch (InvalidOperationException) { } // closing
        }, TaskScheduler.Default);
        return false;
    }

    /// <summary>Every look in the game: the channel noted; another one than meant after a login: the bot changes over.</summary>
    private void ChannelTick(BotEngine e, int channel)
    {
        _channelTold = "";
        try
        {
            if (LastOne.InGame(channel, e.BotRunning, e.Fishing || e.ScanningMarket, DateTime.Now) is > 0 and var to)
                e.BackToChannel(to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trouble.Tell("Son kanal yazılamadı", ex); }
    }
}
