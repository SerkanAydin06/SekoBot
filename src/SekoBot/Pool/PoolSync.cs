using System.Text.Json;
using SekoBot.Config;

namespace SekoBot.Pool;

/// <summary>What one round with the pool did.</summary>
internal sealed record PoolRound(List<string> Came, List<string> Went, bool Retry);

/// <summary>
/// The shared pool (the user 2026-12-14: market, maps, items and settings reached by every PARDUS, on any computer):
/// each round the pool's list of files is compared with this computer's files and with how both were last alike (the
/// base). Changed only here → sent; changed only in the pool → taken; changed on both → merged (<see cref="PoolMerge"/>),
/// both sides get the merge. A file taken out on one side (a farm area deleted) goes on the other too.
/// One PARDUS per computer does it (the others share its data folder).
/// </summary>
internal sealed class PoolSync(string root, IPoolRemote remote, Func<DateTime>? clock = null)
{
    private readonly Func<DateTime> _now = clock ?? (() => DateTime.UtcNow);

    private string Folder => Path.Combine(root, "havuz");
    private string StateFile => Path.Combine(Folder, "durum.json");
    private string BaseCopy(string path) => Path.Combine(Folder, "taban", Local(path));
    private static string Local(string path) => path.Replace('/', Path.DirectorySeparatorChar);
    private string FileOf(string path) => Path.Combine(root, Local(path));

    internal sealed class State
    {
        public string? Version { get; set; }
        public Dictionary<string, string> Tree { get; set; } = [];
        /// <summary>Each file's id as the pool and this computer last both had it.</summary>
        public Dictionary<string, string> Base { get; set; } = [];
        public Dictionary<string, DateTime> Sent { get; set; } = [];
        /// <summary>Has been with the pool at least once (until then the pool's settings aren't overwritten).</summary>
        public bool Joined { get; set; }
        /// <summary>Packed files: a content's own id → its id as it lies in the pool (packing 14 MB just to compare takes a while).</summary>
        public Dictionary<string, string> Packed { get; set; } = [];
        /// <summary>1: the market packed in the pool. Older: its unpacked copy is no longer what was last alike.</summary>
        public int Form { get; set; }
    }

    private State _state = new();
    private bool _loaded;

    public bool Joined { get { Load(); return _state.Joined; } }

    private void Load()
    {
        if (_loaded)
            return;
        _loaded = true;
        try
        {
            if (File.Exists(StateFile))
                _state = JsonSerializer.Deserialize<State>(File.ReadAllText(StateFile)) ?? new State();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _state = new State(); }
        if (_state.Form >= 1)
            return;
        _state.Form = 1;
        _state.Version = null; // the list is read again
        foreach (string path in _state.Base.Keys.Where(p => PoolFiles.RuleOf(p)?.Packed == true).ToList())
        {
            _state.Base.Remove(path); // its base copy stays: what both had, for the first merge
            _state.Sent.Remove(path);
        }
    }

    private static string? RawId(byte[]? content) => content == null ? null : GitId.Of(content);

    /// <summary>A content's id as it would lie in the pool.</summary>
    private string? PoolId(PoolRule rule, byte[]? content, string? raw)
    {
        if (content == null || raw == null || !rule.Packed)
            return raw;
        if (!_state.Packed.TryGetValue(raw, out string? id))
            KeepPacked(raw, id = GitId.Of(PoolFiles.Pack(content)));
        return id;
    }

    private void KeepPacked(string raw, string id)
    {
        if (_state.Packed.Count >= 60)
            _state.Packed.Clear();
        _state.Packed[raw] = id;
    }

    /// <summary>A file read from the pool, unpacked.</summary>
    private async Task<byte[]?> FetchAsync(PoolRule rule, string? id, CancellationToken cancel)
    {
        if (id == null)
            return null;
        byte[] content = await remote.ReadAsync(id, cancel);
        if (!rule.Packed)
            return content;
        try { content = PoolFiles.Unpack(content); }
        catch (InvalidDataException) { throw new PoolException("Havuzdaki sıkıştırılmış dosya açılamadı"); }
        KeepPacked(GitId.Of(content), id);
        return content;
    }

    /// <summary>What both had last, for a merge.</summary>
    private byte[]? BaseOf(string path, PoolRule rule, string? baseId) => baseId == null && !rule.Packed ? null : Read(BaseCopy(path));

    private void Save()
    {
        Directory.CreateDirectory(Folder);
        Trouble.WriteSafely(StateFile, JsonSerializer.Serialize(_state));
    }

    /// <summary>Forgets what the pool was (another pool chosen): the next round starts as when joining.</summary>
    public void Forget()
    {
        _state = new State();
        _alike.Clear();
        _loaded = true;
        try
        {
            if (File.Exists(StateFile))
                File.Delete(StateFile);
            if (Directory.Exists(Path.Combine(Folder, "taban")))
                Directory.Delete(Path.Combine(Folder, "taban"), recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>False: the file is there but another program holds it. Taken for "not there", it went out of the pool and off
    /// every other computer.</summary>
    /// <param name="content">Null with true: there is no such file.</param>
    private static bool TryRead(string file, out byte[]? content)
    {
        content = null;
        for (int i = 0; i < 5; i++)
            try
            {
                if (!File.Exists(file))
                    return true;
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                // Its size at once: a buffer doubling up to the market's 11 MB took four times that (out of memory, 2026-12-23).
                var all = new byte[stream.Length];
                stream.ReadExactly(all);
                content = all;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(40); }
        return false;
    }

    /// <summary>The files found alike here and in the pool, as they lay on the disk then: not read again every minute (the
    /// market alone is 11 MB) until something touches them.</summary>
    private readonly Dictionary<string, (Stamp Lay, string Id)> _alike = new(StringComparer.Ordinal);

    private readonly record struct Stamp(DateTime Written, long Size);

    /// <summary>Null: no such file, or written so lately that a second write could have the same time.</summary>
    private static Stamp? StampOf(string file)
    {
        try
        {
            var info = new FileInfo(file);
            return info.Exists && DateTime.UtcNow - info.LastWriteTimeUtc > TimeSpan.FromSeconds(3) ? new(info.LastWriteTimeUtc, info.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static byte[]? Read(string file) => TryRead(file, out var content) ? content : null;

    /// <summary>Half a file, or one the disk lost: neither sent nor taken.</summary>
    private static bool Broken(PoolRule rule, byte[] content) => rule.Kind != PoolKind.Whole && PoolMerge.Parse(content) == null;

    /// <summary>This computer's copy is broken: put aside, the pool's in its place.</summary>
    private bool Heal(string path, PoolRule rule, byte[] pooled, string? rawId)
    {
        try { File.Copy(FileOf(path), FileOf(path) + ".bozuk", overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        if (!Put(path, pooled, rawId))
            return false;
        KeepBase(path, rule, pooled);
        Trouble.Tell($"Bozuk dosya ortak havuzdaki sağlamıyla değiştirildi: {path}");
        return true;
    }

    /// <summary>Writes a file the pool brought, unless the bot changed it meanwhile (then it waits a round).</summary>
    private bool Put(string path, byte[]? content, string? wasId)
    {
        string file = FileOf(path);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // The JSON files the bots learn into are written under the same lock they use (SharedFile).
            bool json = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
            using var gate = json ? Bot.SharedFile.Hold(file + ".lock") : null;
            if (json && gate == null)
                return false;
            if (!TryRead(file, out var now) || (now == null ? null : GitId.Of(now)) != wasId)
                return false;
            if (content == null)
                File.Delete(file);
            else
            {
                string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temp, content);
                File.Move(temp, file, overwrite: true);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void KeepBase(string path, PoolRule rule, byte[]? content)
    {
        if (content == null)
            _state.Base.Remove(path);
        else
            _state.Base[path] = PoolId(rule, content, GitId.Of(content))!;
        if (rule.Kind == PoolKind.Whole)
            return;
        string copy = BaseCopy(path);
        try
        {
            if (content == null)
            {
                if (File.Exists(copy))
                    File.Delete(copy);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.WriteAllBytes(copy, content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Another computer wrote first: tried again at once this many times (the next minute it would only happen again).</summary>
    internal const int Tries = 4;
    /// <summary>Files up to this size go first, in a version of their own: a machine's note doesn't wait for the market's 12 MB.</summary>
    internal const int SmallFile = 256 * 1024;

    /// <summary>
    /// One round: what changed is taken and sent. Throws <see cref="PoolException"/> when the pool can't be reached.
    /// Seen 2026-12-23: five computers write every minute; the laptop's market took longer than that to go up, someone else
    /// always wrote first, and its small files (the bot's log) stayed behind with it for eight minutes.
    /// </summary>
    public async Task<PoolRound> RoundAsync(CancellationToken cancel = default)
    {
        var came = new List<string>();
        var went = new List<string>();
        for (int turn = 1; ; turn++)
        {
            var round = await OnceAsync(cancel);
            came.AddRange(round.Came.Except(came).ToList());
            went.AddRange(round.Went.Except(went).ToList());
            if (!round.Retry || turn >= Tries)
                return new PoolRound(came, went, round.Retry);
        }
    }

    private async Task<PoolRound> OnceAsync(CancellationToken cancel)
    {
        Load();
        var came = new List<string>();
        string? version = await remote.HeadAsync(cancel);
        if (version != _state.Version)
        {
            _state.Tree = [];
            if (version != null)
                foreach (var (name, id) in (await remote.TreeAsync(version, cancel)).Files)
                    if (PoolFiles.FromPool(name) is { } file)
                        _state.Tree[file] = id;
            _state.Version = version;
        }
        var paths = PoolFiles.Local(root)
            .Concat(_state.Tree.Keys.Where(p => PoolFiles.RuleOf(p) != null))
            .Concat(_state.Base.Keys)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var send = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        DateTime now = _now();
        foreach (string path in paths)
        {
            if (PoolFiles.RuleOf(path) is not { } rule)
                continue;
            string? remoteId = _state.Tree.GetValueOrDefault(path);
            string? baseId = _state.Base.GetValueOrDefault(path);
            var lay = StampOf(FileOf(path));
            if (lay != null && _alike.TryGetValue(path, out var alike) && alike.Lay == lay && alike.Id == remoteId && remoteId == baseId)
                continue;
            if (!TryRead(FileOf(path), out byte[]? local))
                continue; // held by another program just now: the next round
            string? rawId = RawId(local), localId = PoolId(rule, local, rawId);
            if (localId == remoteId)
            {
                if (lay is { } known && localId != null)
                    _alike[path] = (known, localId);
                else
                    _alike.Remove(path);
                if (baseId != localId)
                    KeepBase(path, rule, local);
                continue;
            }
            bool hereChanged = localId != baseId, poolChanged = remoteId != baseId;
            if (!hereChanged)
            {
                byte[]? pooled = await FetchAsync(rule, remoteId, cancel);
                if (pooled != null && Broken(rule, pooled))
                {
                    if (local != null && !Broken(rule, local))
                        send[path] = local; // the whole one goes back
                    continue;
                }
                if (Put(path, pooled, rawId))
                {
                    KeepBase(path, rule, pooled);
                    came.Add(path);
                }
                continue;
            }
            if (poolChanged)
            {
                // Changed on both sides.
                byte[]? pooled = await FetchAsync(rule, remoteId, cancel);
                byte[]? result;
                bool brokenHere = local != null && Broken(rule, local);
                if (pooled != null && Broken(rule, pooled))
                {
                    if (local != null && !brokenHere)
                        send[path] = local;
                    continue;
                }
                if (brokenHere)
                {
                    if (pooled != null && Heal(path, rule, pooled, rawId))
                        came.Add(path);
                    continue;
                }
                if (local == null || pooled == null)
                    result = local ?? pooled; // taken out on one side, changed on the other: the changed one stays
                else if (rule.Kind == PoolKind.PoolFirst && baseId == null)
                    result = pooled; // joining: the pool's settings are everyone's
                else if (rule.Kind == PoolKind.Whole)
                    result = local;
                else if (rule.Kind == PoolKind.Settings)
                    result = PoolMerge.MergeSettings(BaseOf(path, rule, baseId), local, pooled) ?? local;
                else if (rule.Kind == PoolKind.Market)
                    result = MarketMerge.Merge(BaseOf(path, rule, baseId), local, pooled) ?? local;
                else
                    result = PoolMerge.Merge(BaseOf(path, rule, baseId), local, pooled, rule.Kind == PoolKind.Counters) ?? local;
                if (result != null && GitId.Of(result) != rawId)
                {
                    if (!Put(path, result, rawId))
                        continue;
                    came.Add(path);
                }
                // The pool's copy is now the base: what is left different here is sent as this computer's change.
                KeepBase(path, rule, pooled);
                local = result;
                localId = PoolId(rule, local, RawId(local));
                if (localId == remoteId)
                    continue;
            }
            if (_state.Sent.TryGetValue(path, out var last) && now - last < rule.Gap && remoteId != null)
                continue; // sent a short while ago: the bot writes it often
            if (local != null && Broken(rule, local))
            {
                if (await FetchAsync(rule, remoteId, cancel) is { } whole && !Broken(rule, whole) && Heal(path, rule, whole, rawId))
                    came.Add(path);
                continue;
            }
            send[path] = local;
        }
        var went = new List<string>();
        bool retry = false;
        foreach (var part in send.GroupBy(f => f.Value is { Length: > SmallFile }).OrderBy(g => g.Key).Select(g => g.ToDictionary(StringComparer.Ordinal)))
        {
            string? made = await remote.WriteAsync(version, part.ToDictionary(f => PoolFiles.NameInPool(f.Key),
                f => f.Value is { } raw && PoolFiles.RuleOf(f.Key)!.Packed ? PoolFiles.Pack(raw) : f.Value, StringComparer.Ordinal), cancel);
            if (made == null)
            {
                retry = true; // another computer wrote first: read again, then tried again
                break;
            }
            else
            {
                foreach (var (path, content) in part)
                {
                    var rule = PoolFiles.RuleOf(path)!;
                    KeepBase(path, rule, content);
                    if (content == null)
                        _state.Tree.Remove(path);
                    else
                        _state.Tree[path] = _state.Base[path];
                    _state.Sent[path] = now;
                    went.Add(path);
                }
                _state.Version = made;
                // A new pool's first version holds a README too: the list is read again next round.
                if (version == null)
                    _state.Version = null;
                version = made;
            }
        }
        if (!retry)
            _state.Joined = true;
        Save();
        return new PoolRound(came, went, retry);
    }
}
