using SekoBot.Bot;

namespace SekoBot.UI;

/// <summary>
/// Which work is going on (farm, market, fishing), told by what runs and not by the page shown: looking at PAZAR while the
/// farm runs is only looking (2027-01-02 12:36: the account's hours stood still for it).
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>The work last seen running; null: none yet.</summary>
    private int? _lastWork;

    /// <summary>The work running; null: none.</summary>
    internal static int? RunningWork(bool fishing, bool market, bool farm) =>
        fishing ? FishingMode : market ? MarketMode : farm ? FarmMode : null;

    /// <summary>The work to go back to: the one running, else the one last seen running, else the page chosen.</summary>
    internal static int WorkToGoOn(int? running, int? last, int page) => running ?? last ?? page;

    private static int? RunningWork(BotEngine e) => RunningWork(e.Fishing || e.FishingPaused, e.ScanningMarket, e.BotRunning);

    private static bool Farming(BotEngine e) => RunningWork(e) == FarmMode;
}
