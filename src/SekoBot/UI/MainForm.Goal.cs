namespace SekoBot.UI;

/// <summary>The run's goal (a level, hours of play) and the side panel's ways into the settings.</summary>
internal sealed partial class MainForm
{
    /// <summary>The level the character had when this run's goal started being watched (0: not running).</summary>
    private int _goalFromLevel;
    /// <summary>The goal was reached this run (told once).</summary>
    private bool _goalDone;
    /// <summary>
    /// Time played towards the hours goal: counted here while the bot runs, not the engine's own uptime, which began
    /// again with every update, kick or break (the hours goal never came). Started afresh only when the user stops the
    /// bot, the goal is reached, or PARDUS is opened again after <see cref="GoalCarryGap"/>.
    /// </summary>
    private TimeSpan _goalPlayed;
    private DateTime _goalTickAt, _goalSavedAt;
    private bool _goalLoaded;
    private static readonly TimeSpan GoalCarryGap = TimeSpan.FromMinutes(30);

    /// <summary>The hours goal's count started afresh (and kept so).</summary>
    private void ResetGoal()
    {
        _goalPlayed = TimeSpan.Zero;
        _goalFromLevel = 0;
        _goalDone = false;
        if (_profile.GoalPlayedMinutes != 0)
        {
            _profile.GoalPlayedMinutes = 0;
            _profile.GoalSavedAt = DateTime.Now;
            SaveProfile();
        }
    }

    /// <summary>
    /// Every 2 s: the goal reached (the user: "Sv 20 olunca dur", "2 saat sonra dur") — the bot stops after the fight and
    /// it is told on Telegram too. A level goal already passed when the bot started does nothing.
    /// </summary>
    private void GoalTick()
    {
        var now = DateTime.Now;
        if (!_goalLoaded)
        {
            // Opened again soon after (an update, a crash): the time played before goes on.
            _goalLoaded = true;
            if (_profile.GoalPlayedMinutes > 0 && now - _profile.GoalSavedAt < GoalCarryGap)
                _goalPlayed = TimeSpan.FromMinutes(_profile.GoalPlayedMinutes);
        }
        if (_engine is not { BotRunning: true } e)
        {
            _goalTickAt = default;
            _goalFromLevel = 0;
            _goalDone = false;
            return;
        }
        if (_goalTickAt != default)
            _goalPlayed += TimeSpan.FromTicks(Math.Min((now - _goalTickAt).Ticks, TimeSpan.FromSeconds(10).Ticks));
        _goalTickAt = now;
        if (_profile.StopAfterHours > 0 && now - _goalSavedAt >= TimeSpan.FromMinutes(1))
        {
            _goalSavedAt = now;
            _profile.GoalPlayedMinutes = _goalPlayed.TotalMinutes;
            _profile.GoalSavedAt = now;
            SaveProfile();
        }
        // GÖRÜNTÜ: the level from the character window (C), never memory; the hours goal needs no level.
        int level = _profile.ScreenPlay ? e.VisionCharacter?.Level ?? 0 : e.World?.Level ?? 0;
        if (e.StoppingAfterFight)
            return;
        if (_goalFromLevel == 0 && level > 0)
            _goalFromLevel = level;
        string? why = null;
        if (level > 0 && _profile.StopAtLevel > 0 && _goalFromLevel < _profile.StopAtLevel && level >= _profile.StopAtLevel)
            why = $"hedef seviyeye ulaşıldı (Sv {level})";
        else if (_profile.StopAfterHours > 0 && _goalPlayed.TotalHours >= _profile.StopAfterHours)
            why = $"hedef süre doldu ({Duration(_goalPlayed)})";
        if (why == null || _goalDone)
            return;
        _goalDone = true;
        WriteLog($"🎯 {why}; dövüş bitince bot durduruluyor.");
        e.Notify($"🎯 {e.CharacterName}: {why}; bot durduruluyor.");
        StopBot("🎯 " + why, afterFight: true);
        ResetGoal();
        _goalDone = true; // until this run ends
    }

    /// <summary>The goal as a tile for the side panel (null: no goal set).</summary>
    private StatusSummary.Tile? GoalTile()
    {
        int target = _profile.StopAtLevel;
        double hours = _profile.StopAfterHours;
        if (target <= 0 && hours <= 0)
            return null;
        var e = _engine;
        int level = e?.World?.Level ?? 0;
        var parts = new List<string>();
        var notes = new List<string>();
        double? bar = null;
        if (target > 0)
        {
            parts.Add($"Sv {target}");
            if (level >= target)
                notes.Add("seviye tamam");
            else if (level > 0)
            {
                int from = _goalFromLevel > 0 ? _goalFromLevel : level;
                double now = level + (e?.World?.Progress is { } p && p.Exp + p.NeedExp > 0 ? (double)p.Exp / (p.Exp + p.NeedExp) : 0);
                bar = Math.Clamp((now - from) / Math.Max(1, target - from), 0, 1);
                notes.Add($"Sv {level} → {target}");
            }
        }
        if (hours > 0)
        {
            parts.Add(hours % 1 == 0 ? $"{hours:0} sa" : $"{hours:0.#} sa");
            var played = _goalPlayed;
            var left = TimeSpan.FromHours(hours) - played;
            notes.Add(left > TimeSpan.Zero ? $"{Duration(left)} kaldı" : "süre doldu");
            double share = Math.Clamp(played.TotalHours / hours, 0, 1);
            bar = bar is double b ? Math.Max(b, share) : share;
        }
        return new("HEDEF", string.Join(" · ", parts) + " olunca dur", string.Join(" · ", notes), Bar: bar, Icon: "target");
    }

    /// <summary>A settings page opened from the side panel (the big window comes up on it).</summary>
    private void OpenSettingsTab(int tab)
    {
        GoBig();
        SetMode(FarmTabs.Contains(tab) ? FarmMode : SettingsMode, save: false);
        SelectTab(tab);
    }
}
