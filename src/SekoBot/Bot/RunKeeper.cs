namespace SekoBot.Bot;

/// <summary>Writes the run's counts to disk: now and then in the background, at once when the bot stops. A background save
/// that comes late doesn't put older counts over newer ones.</summary>
internal sealed class RunKeeper(string file)
{
    private readonly object _gate = new();
    private int _asked, _written;

    public void Later(string key, BotEngine.KeptMemoryRun run)
    {
        int turn = Interlocked.Increment(ref _asked);
        Background.Run(() => { Write(turn, key, run); return Task.CompletedTask; }, "Bellek oturum kaydı");
    }

    public void AtOnce(string key, BotEngine.KeptMemoryRun run) => Write(Interlocked.Increment(ref _asked), key, run);

    /// <param name="turn">Which save this is, counted from when it was asked for.</param>
    internal void Write(int turn, string key, BotEngine.KeptMemoryRun run)
    {
        lock (_gate)
        {
            if (turn < _written)
                return;
            _written = turn;
            SharedFile.Update<Dictionary<string, BotEngine.KeptMemoryRun>>(file, all => all[key] = run);
        }
    }
}
