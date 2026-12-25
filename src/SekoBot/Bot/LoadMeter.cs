using System.ComponentModel;
using System.Diagnostics;

namespace SekoBot.Bot;

/// <summary>
/// What PARDUS and the game take of the computer, told in the log now and then (the user, 2026-12-24: "sanki cpu ve ram
/// kullanımı artmış gibi"): the bots run in machines of their own, whose load can't be seen from outside.
/// </summary>
internal sealed class LoadMeter(int gamePid)
{
    internal static readonly TimeSpan First = TimeSpan.FromMinutes(3), Every = TimeSpan.FromMinutes(30), Often = TimeSpan.FromMinutes(10);
    private TimeSpan? _from, _lastTold;
    private TimeSpan _mine, _game;
    private int _looks, _pictures;
    private static readonly TimeSpan Listen = TimeSpan.FromSeconds(15);
    private AllocShare? _kinds;
    private double _lookMs;
    private long _reads, _allocated;
    private int _cleanups, _bigCleanups;
    private TimeSpan _paused;
    private Dictionary<int, TimeSpan> _threads = [];

    /// <param name="look">How long this look at the game took.</param>
    /// <param name="picture">The game's picture was copied for it.</param>
    /// <param name="often">In the market, where the game gets heavy within an hour or two: what grows with it.</param>
    /// <returns>The line to log, when it is time.</returns>
    public string? Tick(TimeSpan now, TimeSpan look, bool picture, bool often = false)
    {
        _looks++;
        _lookMs += look.TotalMilliseconds;
        if (picture)
            _pictures++;
        if (_from is not { } from || now < from)
        {
            Begin(now);
            return null;
        }
        var every = _lastTold == null ? First : often ? Often : Every;
        if (often && now - from >= every - Listen)
            _kinds ??= new AllocShare();
        if (now - from < every)
            return null;
        string kinds = _kinds is { } heard ? $" [en çok harcanan veri, MB/sn: {heard.Line()}]" : "";
        _kinds?.Dispose();
        _kinds = null;
        var (mine, mineMb) = Of(Environment.ProcessId);
        var (game, gameMb) = Of(gamePid);
        var memory = GC.GetGCMemoryInfo();
        var others = _others.Count == 0 ? [] : All().Where(p => p.Key.Pid != Environment.ProcessId && p.Key.Pid != gamePid && _others.TryGetValue(p.Key, out var had) && p.Value > had)
            .Select(p => (p.Key.Name, Work: (p.Value - _others[p.Key]) / (now - from))).OrderByDescending(p => p.Work).Take(2).ToList();
        string line = Line((mine - _mine) / (now - from), mineMb, _game > TimeSpan.Zero && game > _game ? (game - _game) / (now - from) : null, gameMb,
            Environment.ProcessorCount, memory.MemoryLoadBytes / 1048576d, memory.TotalAvailableMemoryBytes / 1048576d,
            others, _lookMs / _looks, _looks / (now - from).TotalSeconds, _pictures / (now - from).TotalSeconds)
            + Taken(gamePid)
            + $" [saniyede ms/MB: {WorkShare.Line(WorkShare.Take(), now - from)}; bellek okuması {(double)(Memory.ProcessMemory.Reads - _reads) / _looks:0}/bakış; "
            + $"yığın {GC.GetTotalMemory(false) / 1048576d:0} MB, ayrılan {(GC.GetTotalAllocatedBytes() - _allocated) / 1048576d / (now - from).TotalSeconds:0.0} MB/sn, temizlik {GC.CollectionCount(0) - _cleanups}+{GC.CollectionCount(2) - _bigCleanups}, {(GC.GetTotalPauseDuration() - _paused).TotalMilliseconds / (now - from).TotalSeconds:0.0} ms/sn durdurdu]"
            + $" [iş parçacıkları, saniyede ms: {ThreadShare.Line(_threads, now - from)}]"
            + kinds;
        _lastTold = now;
        Begin(now);
        return line;
    }

    /// <summary>What the game has asked for in all (the RAM it holds is cut by Windows when short) and its open handles.</summary>
    private static string Taken(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return $" [oyunun ayırdığı bellek {p.PrivateMemorySize64 / 1048576d:0} MB, {p.HandleCount} tutamaç, {p.Threads.Count} iş parçacığı]";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException) { return ""; }
    }

    private void Begin(TimeSpan now)
    {
        _from = now;
        (_mine, _game) = (Of(Environment.ProcessId).Cpu, Of(gamePid).Cpu);
        _others = All();
        _threads = ThreadShare.Now();
        _paused = GC.GetTotalPauseDuration();
        WorkShare.Take();
        (_reads, _allocated, _cleanups, _bigCleanups) = (Memory.ProcessMemory.Reads, GC.GetTotalAllocatedBytes(), GC.CollectionCount(0), GC.CollectionCount(2));
        (_looks, _pictures, _lookMs) = (0, 0, 0);
    }

    private Dictionary<(int Pid, string Name), TimeSpan> _others = [];

    /// <summary>Every program's work so far (those Windows lets us see).</summary>
    private static Dictionary<(int Pid, string Name), TimeSpan> All()
    {
        var all = new Dictionary<(int, string), TimeSpan>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.Id > 4)
                        all[(p.Id, p.ProcessName)] = p.TotalProcessorTime;
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { }
        return all;
    }

    private static (TimeSpan Cpu, double Mb) Of(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return (p.TotalProcessorTime, p.WorkingSet64 / 1048576d);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException) { return default; }
    }

    /// <param name="mine">Processors' worth of work (1: one of them all the time).</param>
    internal static string Line(double mine, double mineMb, double? game, double gameMb, int processors, double usedMb, double allMb, IReadOnlyList<(string Name, double Work)> others, double lookMs, double looks, double pictures)
    {
        string Share(double work) => $"%{work / Math.Max(1, processors) * 100:0.0}";
        return $"🖥 Yük: PARDUS işlemci {Share(mine)}, RAM {mineMb:0} MB"
            + (game is { } g ? $" · oyun işlemci {Share(g)}, RAM {gameMb:0} MB" : "")
            + (allMb > 0 ? $" · bilgisayarın RAM'i %{usedMb / allMb * 100:0} dolu" : "")
            + (others.Where(o => o.Work / Math.Max(1, processors) >= 0.02).ToList() is { Count: > 0 } busy ? " · en çok yiyen başka program: " + string.Join(", ", busy.Select(o => $"{o.Name} {Share(o.Work)}")) : "")
            + $" [bakış {looks:0.0}/sn, {lookMs:0.0} ms; ekran kopyası {pictures:0.0}/sn]";
    }
}
