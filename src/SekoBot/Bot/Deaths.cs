using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SekoBot.Config;

namespace SekoBot.Bot;

/// <summary>How one death came about.</summary>
/// <param name="Killer">The player who did it; empty: a mob.</param>
/// <param name="Doing">What was going on besides the farming ("satış yolunda"…); empty: farming.</param>
/// <param name="Marks">The last half minute, two a second, oldest first: tenths of a second before the death, HP %, mobs on us,
/// players near, HP potions left (-1: not known), 1 while getting away.</param>
/// <param name="By">The mobs that were on us (<see cref="DangerNote.Attackers"/>).</param>
internal sealed record DeathNote(DateTime At, string Map, int Level, string Killer, string Doing, int[][] Marks, string? By = null, string? Suspect = null)
{
    internal const int Ago = 0, Hp = 1, Mobs = 2, Players = 3, Potions = 4, Away = 5;
}

/// <summary>Keeps the last half minute while the bot works; a death takes it along.</summary>
internal sealed class DeathRecorder
{
    internal const int EveryMs = 500, KeepMs = 30_000, KillerMs = 4000;
    private readonly Queue<(TimeSpan At, int[] Mark)> _seen = [];
    private DeathNote? _dead;
    private TimeSpan _diedAt;
    private bool _wasDead;

    /// <summary>A death is being written up (who did it is still asked for).</summary>
    public bool Waiting => _dead != null;

    /// <summary>Who most likely did it, when nobody was named (<see cref="KillerGuess"/>); asked when the death is written up.</summary>
    public Func<string?>? Suspected { get; init; }

    /// <summary>The last death, kept a while for the computer to take.</summary>
    public DeathNote? Last { get; private set; }

    /// <param name="killer">Who the game (or our own watching) says did it; asked for a few seconds after the death.</param>
    /// <returns>The death just written up.</returns>
    public DeathNote? Tick(TimeSpan now, bool dead, double? hp, int mobs, int players, int? potions, bool away, string doing, string map, int level, Func<string> killer, Func<string>? by = null)
    {
        if (dead && !_wasDead && _seen.Count > 0)
        {
            _diedAt = now;
            _dead = new DeathNote(DateTime.Now, map, level, "", doing, [.. _seen.Append((At: now, Mark: [0, 0, mobs, players, potions ?? -1, away ? 1 : 0]))
                .Select(m => { m.Mark[0] = (int)Math.Round((now - m.At).TotalMilliseconds / 100); return m.Mark; })], by?.Invoke() is { Length: > 0 } on ? on : null);
            _seen.Clear();
        }
        _wasDead = dead;
        if (_dead != null && (killer() is { Length: > 0 } || now - _diedAt >= TimeSpan.FromMilliseconds(KillerMs)))
        {
            string named = killer();
            Last = _dead with { Killer = named, Suspect = named.Length == 0 ? Suspected?.Invoke() : null };
            _dead = null;
            return Last;
        }
        if (dead || hp is not double h)
            return null;
        if (_seen.Count == 0 || now - _seen.Last().At >= TimeSpan.FromMilliseconds(EveryMs))
            _seen.Enqueue((now, [0, (int)Math.Round(h * 100), mobs, players, potions ?? -1, away ? 1 : 0]));
        while (_seen.Count > 0 && now - _seen.Peek().At > TimeSpan.FromMilliseconds(KeepMs))
            _seen.Dequeue();
        return null;
    }
}

/// <summary>The potions left with those just pressed taken off: the bag's own count comes down a while later
/// (2026-12-25: "iksir içilmedi" of a death in which HP had gone up again).</summary>
internal sealed class PotionTally
{
    private int? _read;
    private int _pressedThen;

    public int? Left(int? read, int pressed)
    {
        if (read != _read || pressed < _pressedThen)
            (_read, _pressedThen) = (read, pressed);
        return read is int left ? Math.Max(Math.Min(left, 1), left - (pressed - _pressedThen)) : null;
    }
}

/// <summary>What a death's last half minute says.</summary>
internal static class DeathStory
{
    internal enum Cause { Player, NoPotions, Fast, Crowd, LateAway, NoDrink, Trip, Mobs }

    /// <param name="FellIn">Seconds from HP last at 60 % or more to the death.</param>
    /// <param name="Drunk">Potions drunk in that time.</param>
    /// <param name="AwayHp">HP when getting away began (null: it didn't).</param>
    internal sealed record Told(Cause Cause, string Title, double? FellIn, int MostMobs, int Drunk, int? AwayHp, int? PotionsLeft, List<string> Facts);

    /// <summary>A crowd: this many mobs on us. Fast: from 60 % to nothing within this many seconds.</summary>
    internal const int CrowdFrom = 8;
    /// <summary>Mobs on us this long before the death still count (tenths of a second).</summary>
    internal const int CrowdAgo = 50;
    internal const double FastWithin = 5, LateAwayHp = 20;

    /// <summary>The death in a few words for Telegram.</summary>
    internal static string Notice(DeathNote? d, int deaths, bool revives)
    {
        string end = (deaths > 0 ? $"Bu oturumda {deaths}. ölüm" : "Karakter yerde") + (revives ? "; dirilip devam edecek." : "; diriltme kapalı, bekliyor.");
        if (d == null)
            return "💀 Karakter öldü.\n" + end;
        var told = Of(d);
        string where = string.Join(" · ", new[] { d.Map, d.Level > 0 ? $"Sv {d.Level}" : "" }.Where(t => t.Length > 0));
        return "💀 Karakter öldü" + (where.Length > 0 ? $" ({where})" : "") + $"\nSebep: {told.Title}\n" + string.Join(" ", told.Facts) + "\n" + end;
    }

    public static Told Of(DeathNote d)
    {
        var m = d.Marks;
        int well = Array.FindLastIndex(m, x => x[DeathNote.Hp] >= 60);
        double? fell = well >= 0 ? m[well][DeathNote.Ago] / 10.0 : null;
        var since = m.Skip(Math.Max(0, well)).ToArray();
        // The mobs that had to do with it: a crowd killed off twenty seconds before had not (2026-12-25 01:43).
        int most = m.Where((x, i) => i >= well && well >= 0 || x[DeathNote.Ago] <= CrowdAgo).Select(x => x[DeathNote.Mobs]).DefaultIfEmpty().Max();
        // Hardly a mob on us, someone beside us, and gone in a moment: a player, though the game didn't name one.
        bool byPlayer = d.Killer.Length > 0 || d.Suspect is { Length: > 0 } || fell is < FastWithin && most <= 2 && m[^1][DeathNote.Players] > 0;
        int drunk = 0;
        for (int i = 1; i < since.Length; i++)
            if (since[i][DeathNote.Potions] >= 0 && since[i - 1][DeathNote.Potions] > since[i][DeathNote.Potions])
                drunk += since[i - 1][DeathNote.Potions] - since[i][DeathNote.Potions];
        // The last time it began: an earlier flight that worked isn't this one.
        int? away = null;
        for (int i = 0; i < m.Length; i++)
            if (m[i][DeathNote.Away] == 1 && (i == 0 || m[i - 1][DeathNote.Away] == 0))
                away = m[i][DeathNote.Hp];
        int? left = m.LastOrDefault(x => x[DeathNote.Potions] >= 0) is { } last ? last[DeathNote.Potions] : null;

        var cause = byPlayer ? Cause.Player : left == 0 ? Cause.NoPotions : m.Length == 0 ? Cause.Mobs : most >= CrowdFrom ? Cause.Crowd
            : fell is < FastWithin ? Cause.Fast : left > 0 && drunk == 0 && since.Length > 3 ? Cause.NoDrink : away is < (int)LateAwayHp ? Cause.LateAway : d.Doing.Length > 0 ? Cause.Trip : Cause.Mobs;
        string title = cause switch
        {
            Cause.Player => d.Killer.Length > 0 ? $"Oyuncu öldürdü: {d.Killer}" : d.Suspect is { Length: > 0 } maybe ? $"Büyük ihtimalle {maybe} öldürdü" : "Büyük ihtimalle yanımızdaki oyuncu öldürdü", Cause.NoPotions => "Can iksiri bitmişti", Cause.Crowd => $"{most} mob birden saldırdı", Cause.Fast => "Can çok hızlı düştü",
            Cause.NoDrink => "Can düşerken iksir içilmedi", Cause.LateAway => "Kaçmaya geç başlandı", Cause.Trip => char.ToUpper(d.Doing[0], Turkish) + d.Doing[1..] + " öldü", _ => "Moblar öldürdü",
        };
        var facts = new List<string>();
        if (d.Doing.Length > 0)
            facts.Add($"Ölüm {d.Doing} oldu.");
        if (fell is double f)
            facts.Add($"Can %{m[well][DeathNote.Hp]} iken {f.ToString("0.#", Turkish)} saniyede bitti.");
        else if (m.Length > 0)
            facts.Add($"Can son {m[0][DeathNote.Ago] / 10} saniye boyunca %60'ın altındaydı.");
        if (most > 0)
            facts.Add($"En çok {most} mob birden saldırıyordu.");
        if (most > 0 && d.By is { Length: > 0 } by)
            facts.Add($"Saldıranlar: {by}.");
        if (m.Length > 0)
            facts.Add(left is null ? "İksir sayısı okunamadı." : left == 0 ? "Çantada can iksiri kalmamıştı." : drunk == 0 ? $"Bu sürede iksir içilmedi (çantada {left} vardı)." : $"Bu sürede {drunk} iksir içildi, {left} kaldı.");
        if (m.Length > 0)
            facts.Add(away is int a ? $"Kaçmaya can %{a} iken başlandı." : "Kaçmaya hiç başlanmadı.");
        if (m.Length > 0 && m[^1][DeathNote.Players] is > 0 and var near)
            facts.Add($"Yakında {near} oyuncu vardı.");
        return new(cause, title, fell, most, drunk, away, left, facts);
    }

    internal static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
}

/// <summary>Every character's deaths, on the computer that keeps all the logs (tum-gunlukler\NAME.olumler.json).</summary>
internal static partial class DeathBook
{
    public const string FileEnd = ".olumler.json";
    internal const int KeepDays = 90, Most = 300;

    public static List<DeathNote> Load(string path)
    {
        try { return File.Exists(path) && JsonSerializer.Deserialize<List<DeathNote>>(File.ReadAllText(path)) is { } all ? all : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>A death told by a bot (told again and again for a while: taken once).</summary>
    public static bool Took(string folder, string name, DeathNote death)
    {
        string path = Path.Combine(folder, name + FileEnd);
        var all = File.Exists(path) ? Load(path) : FromLog(folder, name);
        if (all.Any(d => d.At == death.At))
            return false;
        // The same one read out of the log before this was kept.
        all.RemoveAll(d => d.Marks.Length == 0 && Math.Abs((d.At - death.At).TotalSeconds) < 15);
        all.Add(death);
        all.RemoveAll(d => d.At < death.At.AddDays(-KeepDays));
        Trouble.WriteSafely(path, JsonSerializer.Serialize(all.OrderBy(d => d.At).TakeLast(Most)));
        return true;
    }

    public static List<(string Name, DeathNote Of)> All(string folder)
    {
        if (!Directory.Exists(folder))
            return [];
        var names = Directory.EnumerateFiles(folder, "*" + FileEnd).Select(f => Path.GetFileName(f)[..^FileEnd.Length])
            .Union(Directory.EnumerateFiles(folder, "*" + UI.AllLogs.LogEnd).Select(f => Path.GetFileName(f)[..^UI.AllLogs.LogEnd.Length]));
        return [.. names.SelectMany(n => (File.Exists(Path.Combine(folder, n + FileEnd)) ? Load(Path.Combine(folder, n + FileEnd)) : FromLog(folder, n)).Select(d => (n, d)))
            .OrderByDescending(d => d.d.At)];
    }

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\d) \[(\d\d:\d\d:\d\d)\] (.*)$")] private static partial Regex Line();
    [GeneratedRegex(@"öldüren:? ([^\s,.()]+)")] private static partial Regex Who();

    /// <summary>The deaths a log tells of, from before their last half minute was kept: when, and which player did it.</summary>
    internal static List<DeathNote> FromLog(string folder, string name)
    {
        var all = new List<DeathNote>();
        foreach (string end in new[] { UI.AllLogs.OldEnd, UI.AllLogs.LogEnd })
        {
            string path = Path.Combine(folder, name + end);
            if (!File.Exists(path))
                continue;
            try
            {
                using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                FromLines(Lines(reader), all);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return all;

        static IEnumerable<string> Lines(StreamReader reader)
        {
            while (reader.ReadLine() is { } line)
                yield return line;
        }
    }

    internal static void FromLines(IEnumerable<string> lines, List<DeathNote> all)
    {
        (DateTime At, string Name) killer = default;
        foreach (string line in lines)
        {
            bool died = line.Contains("] Karakter öldü;", StringComparison.Ordinal);
            if (!died && !line.Contains("öldüren", StringComparison.Ordinal) || Line().Match(line) is not { Success: true } m
                || !DateTime.TryParseExact(m.Groups[1].Value + " " + m.Groups[2].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                continue;
            if (died)
                all.Add(new DeathNote(at, "", 0, (at - killer.At).TotalSeconds < 15 ? killer.Name ?? "" : "", "", []));
            else if (Who().Match(m.Groups[3].Value) is { Success: true } who && who.Groups[1].Value != "kesin")
            {
                string by = who.Groups[1].Value;
                killer = (at, by);
                // Told a moment after the death.
                if (all.Count > 0 && all[^1].Killer.Length == 0 && at >= all[^1].At && (at - all[^1].At).TotalSeconds < 15)
                    all[^1] = all[^1] with { Killer = by };
            }
        }
    }
}
