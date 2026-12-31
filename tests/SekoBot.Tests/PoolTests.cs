using System.Text;
using System.Text.Json.Nodes;
using SekoBot.Config;
using SekoBot.Pool;
using Xunit;

namespace SekoBot.Tests;

public sealed class PoolTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pool-test-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>The pool as a list of versions, each the files it held.</summary>
    private sealed class FakePool : IPoolRemote
    {
        public readonly List<Dictionary<string, byte[]>> Versions = [];
        private readonly Dictionary<string, byte[]> _blobs = [];
        public readonly List<string[]> Writes = [];
        public int Busy;

        public Task<string?> HeadAsync(CancellationToken cancel) =>
            Task.FromResult(Versions.Count == 0 ? null : (Versions.Count - 1).ToString());

        public Task<PoolTree> TreeAsync(string version, CancellationToken cancel)
        {
            var files = Versions[int.Parse(version)].ToDictionary(f => f.Key, f => GitId.Of(f.Value));
            return Task.FromResult(new PoolTree(version, files));
        }

        public Task<byte[]> ReadAsync(string id, CancellationToken cancel) => Task.FromResult(_blobs[id]);

        public Task<string?> WriteAsync(string? parent, IReadOnlyDictionary<string, byte[]?> files, CancellationToken cancel)
        {
            Writes.Add([.. files.Keys]);
            if (Busy > 0 && Versions.Count > 0)
            {
                Busy--; // someone else writes just before
                Versions.Add(new(Versions[^1]));
            }
            if ((Versions.Count == 0 ? null : (Versions.Count - 1).ToString()) != parent)
                return Task.FromResult<string?>(null);
            var next = Versions.Count == 0 ? new Dictionary<string, byte[]>() : new Dictionary<string, byte[]>(Versions[^1]);
            foreach (var (path, content) in files)
            {
                if (content == null)
                    next.Remove(path);
                else
                {
                    next[path] = content;
                    _blobs[GitId.Of(content)] = content;
                }
            }
            Versions.Add(next);
            return Task.FromResult<string?>((Versions.Count - 1).ToString());
        }

        public string? Text(string path) =>
            Versions.Count > 0 && Versions[^1].TryGetValue(path, out var b) ? Encoding.UTF8.GetString(b) : null;
    }

    private string Pc(string name) => Path.Combine(_root, name);

    private PoolSync Sync(string pc, FakePool pool) => new(Pc(pc), pool, () => _now);

    private void Write(string pc, string path, string text)
    {
        string file = Path.Combine(Pc(pc), path.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private string? Read(string pc, string path)
    {
        string file = Path.Combine(Pc(pc), path.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(file) ? File.ReadAllText(file) : null;
    }

    private static JsonNode? J(string? text) => text == null ? null : JsonNode.Parse(text);

    private static void SameJson(string expected, string? actual) =>
        Assert.True(JsonNode.DeepEquals(J(expected), J(actual)), $"beklenen {expected}, olan {actual}");

    [Fact]
    public void Two_sides_adding_to_the_same_list_both_stay_and_what_one_took_out_goes()
    {
        byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
        string? Merge(string? b, string l, string r) =>
            Encoding.UTF8.GetString(PoolMerge.Merge(b == null ? null : Bytes(b), Bytes(l), Bytes(r))!);

        SameJson("""{"c2":[1,2,3]}""", Merge("""{"c2":[1]}""", """{"c2":[1,2]}""", """{"c2":[1,3]}"""));
        SameJson("""{"c2":[2,3]}""", Merge("""{"c2":[1,2]}""", """{"c2":[1,2,3]}""", """{"c2":[2]}"""));
        // Keys: added on both sides kept, taken out on one side gone, changed on both: this computer's.
        SameJson("""{"b":2,"c":3,"x":"here"}""", Merge("""{"a":1,"x":"old"}""", """{"a":1,"b":2,"x":"here"}""", """{"c":3,"x":"there"}"""));
        // Never alike before (joining): everything of both.
        SameJson("""{"a":1,"b":2}""", Merge(null, """{"a":1}""", """{"b":2}"""));
        // Counters: both sides' growth.
        string heat = Encoding.UTF8.GetString(PoolMerge.Merge(Bytes("""{"c":{"Trip":1,"Farm":0.5}}"""),
            Bytes("""{"c":{"Trip":3,"Farm":0.5}}"""), Bytes("""{"c":{"Trip":5,"Farm":1.5}}"""), addNumbers: true)!);
        SameJson("""{"c":{"Trip":7,"Farm":1.5}}""", heat);
        Assert.Null(PoolMerge.Merge(null, Bytes("not json"), Bytes("{}")));
    }

    [Fact]
    public async Task The_market_lies_packed_in_the_pool_and_an_older_copy_there_is_left_alone()
    {
        const string sales = "pazar/Ornek/pazar-satislar-shop.json";
        var pool = new FakePool();
        // What an older PARDUS wrote.
        await pool.WriteAsync(null, new Dictionary<string, byte[]?> { [sales] = Encoding.UTF8.GetBytes("""{"eski":1}""") }, default);
        Write("a", sales, """{"a":1}""");
        await Sync("a", pool).RoundAsync();
        Assert.Equal("""{"eski":1}""", pool.Text(sales));
        Assert.Equal("""{"a":1}""", Encoding.UTF8.GetString(PoolFiles.Unpack(pool.Versions[^1][sales + ".gz"])));

        await Sync("b", pool).RoundAsync();
        Assert.Equal("""{"a":1}""", Read("b", sales));
        // Nothing new: nothing sent, by either.
        int writes = pool.Writes.Count;
        await Sync("a", pool).RoundAsync();
        await Sync("b", pool).RoundAsync();
        Assert.Equal(writes, pool.Writes.Count);
        // Changed on both.
        _now += TimeSpan.FromHours(1);
        Write("a", sales, """{"a":1,"x":2}""");
        Write("b", sales, """{"a":1,"y":3}""");
        await Sync("a", pool).RoundAsync();
        await Sync("b", pool).RoundAsync();
        await Sync("a", pool).RoundAsync();
        SameJson("""{"a":1,"x":2,"y":3}""", Read("a", sales));
        SameJson("""{"a":1,"x":2,"y":3}""", Read("b", sales));
    }

    [Fact]
    public async Task Coming_from_the_unpacked_market_nothing_is_lost()
    {
        const string sales = "pazar/Ornek/pazar-satislar-shop.json";
        var pool = new FakePool();
        await pool.WriteAsync(null, new Dictionary<string, byte[]?> { [sales] = Encoding.UTF8.GetBytes("""{"a":1,"b":2}""") }, default);
        foreach (string pc in new[] { "a", "b" })
        {
            // As the version before left it: base and pool alike.
            Write(pc, sales, """{"a":1,"b":2}""");
            Write(pc, "havuz/taban/" + sales, """{"a":1,"b":2}""");
            string id = GitId.Of(Encoding.UTF8.GetBytes("""{"a":1,"b":2}"""));
            Write(pc, "havuz/durum.json", System.Text.Json.JsonSerializer.Serialize(new PoolSync.State { Version = "0", Tree = { [sales] = id }, Base = { [sales] = id }, Joined = true }));
        }
        Write("a", sales, """{"b":2,"c":3}"""); // took one out, put one in
        await Sync("a", pool).RoundAsync();
        await Sync("b", pool).RoundAsync();
        SameJson("""{"b":2,"c":3}""", Read("b", sales));
        SameJson("""{"b":2,"c":3}""", Read("a", sales));
    }

    [Fact]
    public void Only_the_pools_files_are_taken()
    {
        Assert.NotNull(PoolFiles.RuleOf("gorunum-engeller.json"));
        Assert.Equal(PoolKind.Json, PoolFiles.RuleOf("haritalar/c2.yollar-eklenen.json")!.Kind);
        Assert.Equal(PoolKind.Whole, PoolFiles.RuleOf("haritalar/c2.yollar.png")!.Kind);
        Assert.Equal(PoolKind.Counters, PoolFiles.RuleOf("isi-haritasi.json")!.Kind);
        Assert.NotNull(PoolFiles.RuleOf("alanlar/Alan 1.bin"));
        Assert.Null(PoolFiles.RuleOf("alanlar/secili.txt")); // which area this computer farms: its own
        Assert.Null(PoolFiles.RuleOf("gorunum-engeller.json.lock"));
        Assert.Null(PoolFiles.RuleOf("haritalar/alt/c2.json"));
        Assert.Null(PoolFiles.RuleOf("profile.json"));
        Assert.Null(PoolFiles.RuleOf("karakterler/HaViTi.json"));
        Assert.Null(PoolFiles.RuleOf("gunluk.txt"));
    }

    [Fact]
    public async Task What_one_computer_learns_the_other_gets_and_both_changes_meet()
    {
        var pool = new FakePool();
        Write("A", "gorunum-engeller.json", """{"c2":[{"X":1}]}""");
        Write("A", "gorunum-esya-gorselleri/yay.png", "png");
        Write("A", "alanlar/secili.txt", "3");
        var a = Sync("A", pool);
        var b = Sync("B", pool);

        var first = await a.RoundAsync();
        Assert.Contains("gorunum-engeller.json", first.Went);
        Assert.Null(pool.Text("alanlar/secili.txt"));
        var got = await b.RoundAsync();
        Assert.Contains("gorunum-engeller.json", got.Came);
        Assert.Equal("png", Read("B", "gorunum-esya-gorselleri/yay.png"));

        // Each adds an obstacle.
        Write("A", "gorunum-engeller.json", """{"c2":[{"X":1},{"X":2}]}""");
        Write("B", "gorunum-engeller.json", """{"c2":[{"X":1},{"X":3}]}""");
        await a.RoundAsync();
        await b.RoundAsync();
        await a.RoundAsync();
        Assert.Equal(3, J(Read("B", "gorunum-engeller.json"))!["c2"]!.AsArray().Count);
        Assert.Equal(3, J(Read("A", "gorunum-engeller.json"))!["c2"]!.AsArray().Count);

        // One takes an obstacle out: gone on the other too.
        Write("A", "gorunum-engeller.json", """{"c2":[{"X":2},{"X":3}]}""");
        await a.RoundAsync();
        await b.RoundAsync();
        Assert.Equal(2, J(Read("B", "gorunum-engeller.json"))!["c2"]!.AsArray().Count);
        Assert.DoesNotContain("\"X\":1", Read("B", "gorunum-engeller.json"));
    }

    [Fact]
    public async Task Someone_writing_first_is_tried_again_at_once_and_small_files_go_before_the_big_ones()
    {
        var pool = new FakePool();
        var a = Sync("a", pool);
        Write("a", "gorunum-engeller.json", """{"c2":[1]}""");
        await a.RoundAsync();
        _now = _now.AddHours(1);
        Write("a", "makineler/A-1.json", "{}");
        Write("a", "pazar/Ornek/pazar-shop.json", "{\"x\":\"" + new string('a', PoolSync.SmallFile + 1) + "\"}");
        pool.Writes.Clear();
        pool.Busy = 2;
        var round = await a.RoundAsync();
        Assert.False(round.Retry);
        Assert.Equal(["makineler/A-1.json"], pool.Writes[0]);
        Assert.Equal(["pazar/Ornek/pazar-shop.json.gz"], pool.Writes[^1]);
        Assert.NotNull(pool.Text("makineler/A-1.json"));
        Assert.NotNull(pool.Text("pazar/Ornek/pazar-shop.json.gz"));
        // Always someone first: given up for this round, not for ever.
        Write("a", "gorunum-engeller.json", """{"c2":[1,2]}""");
        _now = _now.AddHours(1);
        pool.Busy = 100;
        Assert.True((await a.RoundAsync()).Retry);
    }

    [Fact]
    public async Task A_file_held_by_another_program_is_not_taken_for_deleted()
    {
        var pool = new FakePool();
        Write("A", "engeller.json", """{"a":1}""");
        var a = Sync("A", pool);
        await a.RoundAsync();
        using (new FileStream(Path.Combine(Pc("A"), "engeller.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await a.RoundAsync();
        SameJson("""{"a":1}""", pool.Text("engeller.json"));
        await a.RoundAsync();
        SameJson("""{"a":1}""", Read("A", "engeller.json"));
    }

    [Fact]
    public async Task A_file_nobody_touched_is_not_read_again_but_a_touched_one_is()
    {
        var pool = new FakePool();
        Write("A", "engeller.json", """{"a":1}""");
        string file = Path.Combine(Pc("A"), "engeller.json");
        var before = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(file, before);
        var a = Sync("A", pool);
        await a.RoundAsync();
        await a.RoundAsync();
        _now += TimeSpan.FromHours(1);
        Write("A", "engeller.json", """{"a":2}""");
        File.SetLastWriteTimeUtc(file, before); // looks untouched
        await a.RoundAsync();
        SameJson("""{"a":1}""", pool.Text("engeller.json"));
        File.SetLastWriteTimeUtc(file, before.AddMinutes(1));
        await a.RoundAsync();
        SameJson("""{"a":2}""", pool.Text("engeller.json"));
        // The pool's change comes though the file here lies untouched, and one deleted here goes.
        var b = Sync("B", pool);
        await b.RoundAsync();
        _now += TimeSpan.FromHours(1);
        Write("B", "engeller.json", """{"a":3}""");
        await b.RoundAsync();
        await a.RoundAsync();
        SameJson("""{"a":3}""", Read("A", "engeller.json"));
        await a.RoundAsync();
        File.Delete(file);
        _now += TimeSpan.FromHours(1);
        await a.RoundAsync();
        Assert.Null(pool.Text("engeller.json"));
    }

    [Fact]
    public async Task Half_a_file_goes_to_nobody_and_is_made_whole_from_the_pool()
    {
        var pool = new FakePool();
        Write("A", "npc-yerleri.json", """{"a":1}""");
        PoolSync a = Sync("A", pool), b = Sync("B", pool);
        await a.RoundAsync();
        await b.RoundAsync();
        _now += TimeSpan.FromHours(1);
        Write("A", "npc-yerleri.json", """{"a":1,"b":""");
        await a.RoundAsync();
        SameJson("""{"a":1}""", pool.Text("npc-yerleri.json"));
        SameJson("""{"a":1}""", Read("A", "npc-yerleri.json"));
        Assert.Equal("""{"a":1,"b":""", Read("A", "npc-yerleri.json.bozuk"));
        await b.RoundAsync();
        SameJson("""{"a":1}""", Read("B", "npc-yerleri.json"));
        // Never in the pool yet: it waits until it is whole.
        Write("A", "ulasilamaz.json", "{");
        await a.RoundAsync();
        Assert.Null(pool.Text("ulasilamaz.json"));
    }

    [Theory]
    [InlineData(@"haritalar/..\..\x.exe")]
    [InlineData("haritalar/../x.exe")]
    [InlineData("haritalar/x:y")]
    public void A_name_in_the_pool_never_leads_out_of_the_data_folder(string name) => Assert.Null(PoolFiles.RuleOf(name));

    [Fact]
    public async Task A_deleted_farm_area_goes_from_every_computer()
    {
        var pool = new FakePool();
        Write("A", "alanlar/Eski.json", """{"Map":"c2","X":1,"Y":2}""");
        Write("A", "alanlar/Eski.bin", "izler");
        var a = Sync("A", pool);
        var b = Sync("B", pool);
        await a.RoundAsync();
        await b.RoundAsync();
        Assert.NotNull(Read("B", "alanlar/Eski.bin"));

        File.Delete(Path.Combine(Pc("B"), "alanlar", "Eski.json"));
        File.Delete(Path.Combine(Pc("B"), "alanlar", "Eski.bin"));
        await b.RoundAsync();
        Assert.Null(pool.Text("alanlar/Eski.bin"));
        await a.RoundAsync();
        Assert.Null(Read("A", "alanlar/Eski.json"));
        Assert.Null(Read("A", "alanlar/Eski.bin"));
    }

    [Fact]
    public async Task Joining_takes_the_pools_settings_and_the_heat_map_adds_up()
    {
        var pool = new FakePool();
        Write("A", PoolFiles.SettingsFile, """{"BuyPotionsUpTo":200}""");
        Write("A", "isi-haritasi.json", """{"c2":{"1,1":{"Trip":2}}}""");
        var a = Sync("A", pool);
        await a.RoundAsync();

        // B had settings of its own: the pool's are taken; its heat map is added to the pool's.
        Write("B", PoolFiles.SettingsFile, """{"BuyPotionsUpTo":50}""");
        Write("B", "isi-haritasi.json", """{"c2":{"1,1":{"Trip":3}}}""");
        var b = Sync("B", pool);
        Assert.False(b.Joined);
        await b.RoundAsync();
        Assert.True(b.Joined);
        SameJson("""{"BuyPotionsUpTo":200}""", Read("B", PoolFiles.SettingsFile));

        // Afterwards a change on B goes to everyone.
        Write("B", PoolFiles.SettingsFile, """{"BuyPotionsUpTo":120}""");
        await b.RoundAsync();
        await a.RoundAsync();
        SameJson("""{"BuyPotionsUpTo":120}""", Read("A", PoolFiles.SettingsFile));

        // The heat map: joining added B's to the pool's (2 + 3); then both grow, both growths kept.
        await a.RoundAsync();
        Assert.Equal(5, Trips("A"));
        Assert.Equal(5, Trips("B"));
        Write("A", "isi-haritasi.json", """{"c2":{"1,1":{"Trip":6}}}""");
        Write("B", "isi-haritasi.json", """{"c2":{"1,1":{"Trip":8}}}""");
        _now = _now.AddMinutes(20);
        await a.RoundAsync();
        await b.RoundAsync();
        await a.RoundAsync();
        Assert.Equal(9, Trips("B"));
        Assert.Equal(9, Trips("A"));
    }

    private double Trips(string pc) => J(Read(pc, "isi-haritasi.json"))!["c2"]!["1,1"]!["Trip"]!.GetValue<double>();

    [Fact]
    public async Task A_file_the_bot_writes_often_is_not_sent_every_minute()
    {
        var pool = new FakePool();
        var a = Sync("A", pool);
        Write("A", "isi-haritasi.json", """{"c2":{"1,1":{"Trip":1}}}""");
        await a.RoundAsync();
        Write("A", "isi-haritasi.json", """{"c2":{"1,1":{"Trip":2}}}""");
        _now = _now.AddMinutes(1);
        var soon = await a.RoundAsync();
        Assert.Empty(soon.Went);
        _now = _now.AddMinutes(15);
        var later = await a.RoundAsync();
        Assert.Contains("isi-haritasi.json", later.Went);
    }

    [Fact]
    public void Shared_settings_go_into_the_profile_and_a_newer_file_is_not_overwritten_before_it_is_put_in()
    {
        Directory.CreateDirectory(_root);
        string file = Path.Combine(_root, PoolFiles.SettingsFile);
        SharedSettings.Reset();
        var mine = new BotProfile { BuyPotionsUpTo = 150, PullMaxMobs = 9 };
        mine.VisionThrowItems.Add("Saç Boyası");
        SharedSettings.Keep(mine, file, on: true);
        Assert.Equal("Saç Boyası", J(File.ReadAllText(file))![nameof(BotProfile.VisionThrowItems)]![0]!.GetValue<string>());
        Assert.DoesNotContain(nameof(BotProfile.PullMaxMobs), File.ReadAllText(file)); // the character's own

        // Another computer's settings came: not overwritten by this one's until put in.
        File.WriteAllText(file, File.ReadAllText(file).Replace("150", "80"));
        Assert.True(SharedSettings.Waiting(file, on: true));
        SharedSettings.Keep(mine, file, on: true);
        Assert.Contains("80", File.ReadAllText(file));
        Assert.True(SharedSettings.Apply(mine, file));
        Assert.Equal(80, mine.BuyPotionsUpTo);
        Assert.Equal(9, mine.PullMaxMobs);
        Assert.False(SharedSettings.Waiting(file, on: true));
        SharedSettings.Reset();
    }

    [Theory]
    [InlineData("SerkanAydin06/havuz", "SerkanAydin06/havuz")]
    [InlineData("https://github.com/SerkanAydin06/havuz.git", "SerkanAydin06/havuz")]
    [InlineData(" github.com/a/b/ ", "a/b")]
    public void The_repository_is_written_any_way(string given, string clean)
    {
        Assert.Equal(clean, GitHubPool.Clean(given));
        Assert.True(GitHubPool.LooksRight(given));
        Assert.False(GitHubPool.LooksRight("havuz"));
    }

    [Fact]
    public void A_files_id_is_gits()
    {
        // git hash-object of "hello\n"
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", GitId.Of(Encoding.UTF8.GetBytes("hello\n")));
    }
}
