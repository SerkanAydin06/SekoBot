using SekoBot.Config;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// The game's own field names written to a file once for each build of the game (the user: "belleği derinlemesine kontrol et"):
/// shows what could still be read. On its own thread with its own reader; nothing the bot does depends on it.
/// </summary>
internal sealed partial class BotEngine
{
    internal static string FieldListFile => Path.Combine(ProfileStore.Directory, "bellek-alanlari.txt");
    private int _fieldListAsked;

    private void FieldListTick()
    {
        if (!BotRunning || Interlocked.Exchange(ref _fieldListAsked, 1) != 0)
            return;
        uint game = _window.ProcessId;
        Background.Run(() => WriteFieldListAsync(game), "Bellek alan listesi");
    }

    private async Task WriteFieldListAsync(uint game)
    {
        using var reader = GameWorldReader.Open(game, out _);
        if (reader == null)
            return;
        string head = $"Oyun boyutu {reader.BuildSize}, liste 1";
        if (File.Exists(FieldListFile) && File.ReadLines(FieldListFile).FirstOrDefault() == head)
            return;
        var looks = new List<Dictionary<string, string>>();
        for (int i = 0; i < 4; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            if (reader.FieldNumbers() is { } numbers)
                looks.Add(numbers);
        }
        if (looks.Count == 0 || reader.FieldList(() => Thread.Sleep(5)) is not { Count: > 0 } classes)
            return; // not in the world: at the next start
        string part = FieldListFile + "." + Environment.ProcessId;
        await File.WriteAllTextAsync(part, GameWorldReader.FieldReport(head, looks, classes));
        File.Move(part, FieldListFile, overwrite: true);
        _log($"🧠 Oyunun bellek alanları listelendi: {classes.Count(l => l[0] != ' ')} sınıf ({Path.GetFileName(FieldListFile)}).");
    }
}
