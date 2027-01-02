using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SekoBot.Pool;

/// <summary>The pool's files as they are now: the version's id and each file's id (git blob sha).</summary>
internal sealed record PoolTree(string? Version, Dictionary<string, string> Files);

/// <summary>Something that went wrong talking to the pool, told to the user as it is.</summary>
internal sealed class PoolException(string message) : Exception(message);

/// <summary>Where the pool is kept (a private GitHub repository; a fake one in the tests).</summary>
internal interface IPoolRemote
{
    /// <summary>The newest version's id; null when the pool is still empty.</summary>
    Task<string?> HeadAsync(CancellationToken cancel);
    Task<PoolTree> TreeAsync(string version, CancellationToken cancel);
    Task<byte[]> ReadAsync(string id, CancellationToken cancel);
    /// <summary>Files written (null: taken out) on top of <paramref name="parent"/>; the new version's id, or null when
    /// someone else wrote a newer version first (read again, then try again).</summary>
    Task<string?> WriteAsync(string? parent, IReadOnlyDictionary<string, byte[]?> files, CancellationToken cancel);
}

/// <summary>Ids of files as git gives them, so one read of the pool's list tells which files differ.</summary>
internal static class GitId
{
    public static string Of(byte[] content)
    {
        byte[] head = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
        using var sha = SHA1.Create();
        sha.TransformBlock(head, 0, head.Length, null, 0);
        sha.TransformFinalBlock(content, 0, content.Length);
        return Convert.ToHexStringLower(sha.Hash!);
    }
}

/// <summary>The pool in a private GitHub repository ("kullanıcı/depo"), reached with a key (token) that may read and write it.</summary>
internal sealed class GitHubPool : IPoolRemote
{
    private static readonly HttpClient Http = MakeClient();
    private readonly string _repo, _token;
    private string? _branch;
    /// <summary>Contents sent already: a write someone else got before is made again without sending them anew.</summary>
    private readonly HashSet<string> _uploaded = [];

    public GitHubPool(string repo, string token)
    {
        _repo = Clean(repo);
        _token = token.Trim();
    }

    /// <summary>"https://github.com/a/b.git", "a/b/" … → "a/b".</summary>
    internal static string Clean(string repo)
    {
        string r = repo.Trim();
        int at = r.IndexOf("github.com", StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
            r = r[(at + "github.com".Length)..];
        r = r.Trim('/', ':', ' ');
        if (r.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            r = r[..^4];
        return r;
    }

    public static bool LooksRight(string repo) =>
        Clean(repo).Split('/') is [{ Length: > 0 }, { Length: > 0 }];

    private static HttpClient MakeClient()
    {
        var client = new HttpClient(Update.KnownAddresses.Handler()) { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PARDUS", "1"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private async Task<(HttpStatusCode Code, JsonNode? Body)> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(method, $"https://api.github.com/repos/{_repo}{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (body != null)
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        try { response = await Http.SendAsync(request, cancel); }
        catch (HttpRequestException ex) { throw new PoolException("İnternete ulaşılamadı (" + ex.Message + ")"); }
        catch (TaskCanceledException) when (!cancel.IsCancellationRequested) { throw new PoolException("GitHub cevap vermedi (zaman aşımı)"); }
        using (response)
        {
            string text = await response.Content.ReadAsStringAsync(cancel);
            JsonNode? node = null;
            try { node = text.Length > 0 ? JsonNode.Parse(text) : null; } catch (JsonException) { }
            return (response.StatusCode, node);
        }
    }

    private async Task<JsonNode> OkAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancel)
    {
        var (code, node) = await SendAsync(method, path, body, cancel);
        if ((int)code is >= 200 and < 300 && node != null)
            return node;
        throw new PoolException(Why(code, node));
    }

    private static string Why(HttpStatusCode code, JsonNode? node) => code switch
    {
        HttpStatusCode.Unauthorized => "Anahtar geçersiz ya da süresi dolmuş",
        HttpStatusCode.NotFound => "Depo bulunamadı (adı yanlış ya da anahtarın bu depoya izni yok)",
        HttpStatusCode.Forbidden => "Anahtarın bu depoya yazma izni yok ya da istek sınırı doldu",
        _ => $"GitHub hatası {(int)code}: {node?["message"]?.GetValue<string>() ?? ""}",
    };

    private async Task<string> BranchAsync(CancellationToken cancel)
    {
        if (_branch != null)
            return _branch;
        var repo = await OkAsync(HttpMethod.Get, "", null, cancel);
        if (repo["private"]?.GetValue<bool>() != true)
            throw new PoolException("Depo gizli değil: herkes görebilir. GitHub'da depoyu Private yap");
        return _branch = repo["default_branch"]?.GetValue<string>() ?? "main";
    }

    public async Task<string?> HeadAsync(CancellationToken cancel)
    {
        string branch = await BranchAsync(cancel);
        var (code, node) = await SendAsync(HttpMethod.Get, "/git/ref/heads/" + branch, null, cancel);
        if (code is HttpStatusCode.Conflict or HttpStatusCode.NotFound)
            return null; // empty repository
        if (code != HttpStatusCode.OK || node == null)
            throw new PoolException(Why(code, node));
        return node["object"]?["sha"]?.GetValue<string>();
    }

    public async Task<PoolTree> TreeAsync(string version, CancellationToken cancel)
    {
        var commit = await OkAsync(HttpMethod.Get, "/git/commits/" + version, null, cancel);
        string tree = commit["tree"]?["sha"]?.GetValue<string>() ?? throw new PoolException("GitHub'ın cevabı okunamadı");
        var list = await OkAsync(HttpMethod.Get, $"/git/trees/{tree}?recursive=1", null, cancel);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in list["tree"]?.AsArray() ?? [])
            if (item?["type"]?.GetValue<string>() == "blob" && item["path"]?.GetValue<string>() is { } path && item["sha"]?.GetValue<string>() is { } sha)
                files[path] = sha;
        return new PoolTree(version, files);
    }

    public async Task<byte[]> ReadAsync(string id, CancellationToken cancel)
    {
        var blob = await OkAsync(HttpMethod.Get, "/git/blobs/" + id, null, cancel);
        string content = blob["content"]?.GetValue<string>() ?? "";
        return Convert.FromBase64String(content.Replace("\n", "").Replace("\r", ""));
    }

    public async Task<string?> WriteAsync(string? parent, IReadOnlyDictionary<string, byte[]?> files, CancellationToken cancel)
    {
        string branch = await BranchAsync(cancel);
        if (parent == null)
        {
            // An empty repository takes no blobs: its first version made with one file, the rest written on top of it.
            var first = new JsonObject
            {
                ["message"] = "Güncelleme",
                ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("PARDUS\n")),
                ["branch"] = branch,
            };
            var (code, node) = await SendAsync(HttpMethod.Put, "/contents/README.md", first, cancel);
            if (code is not (HttpStatusCode.Created or HttpStatusCode.OK))
            {
                if (code == HttpStatusCode.UnprocessableEntity)
                    return null; // someone else made it first
                throw new PoolException(Why(code, node));
            }
            parent = node?["commit"]?["sha"]?.GetValue<string>() ?? throw new PoolException("GitHub'ın cevabı okunamadı");
        }
        var commit = await OkAsync(HttpMethod.Get, "/git/commits/" + parent, null, cancel);
        string baseTree = commit["tree"]?["sha"]?.GetValue<string>() ?? throw new PoolException("GitHub'ın cevabı okunamadı");
        var entries = new JsonArray();
        foreach (var (path, content) in files)
        {
            string? sha = null;
            if (content != null && _uploaded.Contains(GitId.Of(content)))
                sha = GitId.Of(content);
            else if (content != null)
            {
                var blob = await OkAsync(HttpMethod.Post, "/git/blobs",
                    new JsonObject { ["content"] = Convert.ToBase64String(content), ["encoding"] = "base64" }, cancel);
                sha = blob["sha"]?.GetValue<string>();
                if (sha != null)
                    _uploaded.Add(sha);
            }
            entries.Add(new JsonObject { ["path"] = path, ["mode"] = "100644", ["type"] = "blob", ["sha"] = sha });
        }
        var tree = await OkAsync(HttpMethod.Post, "/git/trees", new JsonObject { ["base_tree"] = baseTree, ["tree"] = entries }, cancel);
        var made = await OkAsync(HttpMethod.Post, "/git/commits", new JsonObject
        {
            ["message"] = "Güncelleme",
            ["tree"] = tree["sha"]?.GetValue<string>(),
            ["parents"] = new JsonArray(parent),
        }, cancel);
        string version = made["sha"]?.GetValue<string>() ?? throw new PoolException("GitHub'ın cevabı okunamadı");
        if (_uploaded.Count > 2000)
            _uploaded.Clear();
        var (refCode, refNode) = await SendAsync(HttpMethod.Patch, "/git/refs/heads/" + branch,
            new JsonObject { ["sha"] = version, ["force"] = false }, cancel);
        if (refCode == HttpStatusCode.UnprocessableEntity || refCode == HttpStatusCode.Conflict)
            return null; // another computer wrote first
        if (refCode != HttpStatusCode.OK)
            throw new PoolException(Why(refCode, refNode));
        return version;
    }
}
