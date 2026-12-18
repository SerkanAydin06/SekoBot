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
    }

    private void Save()
    {
        Directory.CreateDirectory(Folder);
        Trouble.WriteSafely(StateFile, JsonSerializer.Serialize(_state));
    }

    /// <summary>Forgets what the pool was (another pool chosen): the next round starts as when joining.</summary>
    public void Forget()
    {
        _state = new State();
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

    private static byte[]? Read(string file)
    {
        try
        {
            if (!File.Exists(file))
                return null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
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
            var now = Read(file);
            if ((now == null ? null : GitId.Of(now)) != wasId)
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
            _state.Base[path] = GitId.Of(content);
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

    /// <summary>One round: what changed is taken and sent. Throws <see cref="PoolException"/> when the pool can't be reached.</summary>
    public async Task<PoolRound> RoundAsync(CancellationToken cancel = default)
    {
        Load();
        var came = new List<string>();
        string? version = await remote.HeadAsync(cancel);
        if (version != _state.Version)
        {
            _state.Tree = version == null ? [] : (await remote.TreeAsync(version, cancel)).Files;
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
            byte[]? local = Read(FileOf(path));
            string? localId = local == null ? null : GitId.Of(local);
            string? remoteId = _state.Tree.GetValueOrDefault(path);
            string? baseId = _state.Base.GetValueOrDefault(path);
            if (localId == remoteId)
            {
                if (baseId != localId)
                    KeepBase(path, rule, local);
                continue;
            }
            bool hereChanged = localId != baseId, poolChanged = remoteId != baseId;
            if (!hereChanged)
            {
                byte[]? pooled = remoteId == null ? null : await remote.ReadAsync(remoteId, cancel);
                if (Put(path, pooled, localId))
                {
                    KeepBase(path, rule, pooled);
                    came.Add(path);
                }
                continue;
            }
            if (poolChanged)
            {
                // Changed on both sides.
                byte[]? pooled = remoteId == null ? null : await remote.ReadAsync(remoteId, cancel);
                byte[]? result;
                if (local == null || pooled == null)
                    result = local ?? pooled; // taken out on one side, changed on the other: the changed one stays
                else if (rule.Kind == PoolKind.PoolFirst && baseId == null)
                    result = pooled; // joining: the pool's settings are everyone's
                else if (rule.Kind == PoolKind.Whole)
                    result = local;
                else if (rule.Kind == PoolKind.Settings)
                    result = PoolMerge.MergeSettings(baseId == null ? null : Read(BaseCopy(path)), local, pooled) ?? local;
                else if (rule.Kind == PoolKind.Market)
                    result = MarketMerge.Merge(baseId == null ? null : Read(BaseCopy(path)), local, pooled) ?? local;
                else
                    result = PoolMerge.Merge(baseId == null ? null : Read(BaseCopy(path)), local, pooled, rule.Kind == PoolKind.Counters) ?? local;
                if (result != null && GitId.Of(result) != localId)
                {
                    if (!Put(path, result, localId))
                        continue;
                    came.Add(path);
                }
                // The pool's copy is now the base: what is left different here is sent as this computer's change.
                KeepBase(path, rule, pooled);
                local = result;
                localId = local == null ? null : GitId.Of(local);
                if (localId == remoteId)
                    continue;
            }
            if (_state.Sent.TryGetValue(path, out var last) && now - last < rule.Gap && remoteId != null)
                continue; // sent a short while ago: the bot writes it often
            send[path] = local;
        }
        var went = new List<string>();
        bool retry = false;
        if (send.Count > 0)
        {
            string? made = await remote.WriteAsync(version, send, cancel);
            if (made == null)
                retry = true; // another computer wrote first: next round reads it and tries again
            else
            {
                foreach (var (path, content) in send)
                {
                    var rule = PoolFiles.RuleOf(path)!;
                    KeepBase(path, rule, content);
                    if (content == null)
                        _state.Tree.Remove(path);
                    else
                        _state.Tree[path] = GitId.Of(content);
                    _state.Sent[path] = now;
                    went.Add(path);
                }
                _state.Version = made;
                // A new pool's first version holds a README too: the list is read again next round.
                if (version == null)
                    _state.Version = null;
            }
        }
        if (!retry)
            _state.Joined = true;
        Save();
        return new PoolRound(came, went, retry);
    }
}
