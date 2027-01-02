using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// An account's turn whose work ended by itself or never began (no bait, no rod in hand, the market watch given up): the
/// character would stand there for good, since only time worked counts. The next account's turn comes instead.
/// </summary>
internal sealed partial class MainForm
{
    internal enum Idle { Wait, TryAgain, Over }

    /// <summary>A refusal right after the login may pass (the memory not read yet): tried again this often, for this long.</summary>
    internal static readonly TimeSpan StartAgainEvery = TimeSpan.FromSeconds(10), StartAgainFor = TimeSpan.FromMinutes(1);

    /// <summary>The market or fishing that was refused when the account came in, since when, and when last tried.</summary>
    private (int Mode, DateTime Since, DateTime TriedAt)? _notBegun;
    /// <summary>Why the account has nothing more to do in this turn; null: it has.</summary>
    private string? _workOver;
    /// <summary>The work stopped to leave the game: begun again when leaving fails. Null: none ran.</summary>
    private int? _leftWork;
    /// <summary>The fishing or the market watch was told to stop for the change; its end is waited for.</summary>
    private bool _activityStopping;

    internal static Idle NotBegun(DateTime since, DateTime triedAt, DateTime now) =>
        now - since >= StartAgainFor ? Idle.Over : now - triedAt >= StartAgainEvery ? Idle.TryAgain : Idle.Wait;

    private void WorkOverForget() => (_notBegun, _workOver) = (null, null);

    /// <summary>Nothing runs: true when that is so for good and the next account's name is set.</summary>
    private bool WorkOver(BotEngine e, DateTime now)
    {
        if (RunningWork(e) != null || _resume != null || _updating || _updatingAll || _pinnedAgainAt != null || now < _turnNotBefore || !_profile.AutoLogin
            || e.World is not { MapName.Length: > 0 } world || BotEngine.IsLoginScreen(world.MapName) || e.CharSelectNow() != null)
            return false;
        if (_notBegun is { } refused)
        {
            switch (NotBegun(refused.Since, refused.TriedAt, now))
            {
                case Idle.TryAgain:
                    _notBegun = refused with { TriedAt = now };
                    if (StartWork(e, refused.Mode, $"Sıra {e.CharacterName} karakterinde"))
                        _notBegun = null;
                    return false;
                case Idle.Wait:
                    return false;
            }
            (_notBegun, _workOver) = (null, $"{ModeName(refused.Mode)} başlatılamadı");
        }
        else if (e.ActivityEndedItself)
        {
            e.ActivityEndedItself = false;
            // Tried out by the user on an account that is there to farm: left alone.
            if (_accounts.Playing(e.CharacterName ?? "") is not { Work: not FarmMode })
                return false;
            _workOver = "işi kendiliğinden bitti";
        }
        if (_workOver is not { } why || _accounts.Playing(e.CharacterName ?? "") is not { } playing)
            return false;
        _turnFailed.Add(playing.Name);
        string text = $"⚠ {InWords(playing)}: {why}.";
        if (_accounts.After(playing.Name, _turnFailed) is not { } next)
        {
            _workOver = null;
            text += " Sırada oynanabilecek başka hesap yok; bot bekliyor.";
            WriteLog(text);
            e.Notify(text);
            return false;
        }
        _turnTo = next.Name;
        text += $" Beklemek yerine sıradaki hesaba geçiliyor: {WithWork(next)}.";
        WriteLog(text);
        e.Notify(text);
        return true;
    }

    /// <summary>On the way out for a change of account: fishing or the market watch stopped first, its end waited for.
    /// True: nothing runs any more, the game can be left. Null: this is the farm's (or a break's) way out.</summary>
    private bool? ActivityLeft(BotEngine e)
    {
        if (_turnTo == null || e.BotRunning)
            return null;
        if (e.Fishing || e.ScanningMarket)
        {
            if (!_activityStopping)
            {
                _activityStopping = true;
                _leftWork = RunningWork(e);
                Remember(e);
                StopBot("hesap değişimi");
            }
            return false;
        }
        // Stopped by us, or there was nothing running to begin with; else the user stopped it meanwhile.
        return _activityStopping || _workOver != null ? true : null;
    }
}
