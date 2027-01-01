using System.Buffers;
using System.Collections.Concurrent;
using MQTTnet;
using SekoBot.Config;
using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>
/// The bots' logs at once from wherever they play: every PARDUS keeps a line open to a message server (outwards, so a VPN
/// or another house doesn't matter) and the computers whose "Tüm günlükler" is open there take the news. Beside the local
/// network and the pool, not in their place: a computer the local network reaches takes nothing twice, and while the
/// server doesn't answer the pool carries the logs as before.
/// </summary>
internal sealed class LiveLine(LiveLink link, string folder, string machine, Func<bool> listens, Func<bool> far, MqttClientOptions[] ways)
{
    /// <summary>A computer that takes the news, said now and then.</summary>
    internal sealed record HostSays(string Machine, bool Far);
    /// <summary>A bot's news; the numbers go up within one run of its PARDUS.</summary>
    internal sealed record Told(string Run, long No, BotNews News);
    internal sealed record Taken(string Run, long No, string Machine);

    /// <summary>These bots' screens are looked at now, the longest side wanted.</summary>
    internal sealed record Look(string[] Names, int Side);
    internal sealed record Shot(string Name, byte[] Jpeg);

    /// <summary>Something the user asked a bot for on Telegram (<see cref="TelegramHub"/>): which bot, the command, who asks.</summary>
    /// <param name="At">When (UTC): an old one, played again by somebody on the way, isn't obeyed.</param>
    internal sealed record Order(string Id, string Name, string Text, string From, DateTime At);
    /// <summary>What the bot answered: words, and the screen when that was asked for.</summary>
    internal sealed record OrderAnswer(string Id, string Name, string Text, byte[]? Picture = null);

    internal static readonly TimeSpan HelloEvery = TimeSpan.FromSeconds(20), HostGone = TimeSpan.FromSeconds(65),
        CardEvery = TimeSpan.FromSeconds(5), AnswerMost = TimeSpan.FromSeconds(8);
    private const int MostBots = 40, MostLetters = 100_000;

    private readonly string _run = NewRun();
    private static string NewRun() => Guid.NewGuid().ToString("N")[..12];
    private readonly ConcurrentDictionary<string, (bool Far, DateTime At)> _hosts = new();
    private readonly ConcurrentDictionary<string, DateTime> _took = new();
    private readonly ConcurrentDictionary<string, long> _last = new();
    private readonly object _saving = new();
    private volatile TaskCompletionSource? _answer;
    private long _no;
    private DateTime _helloAt, _cardAt;

    private string HostTopic => link.Place + "/h";
    private string NewsTopic => link.Place + "/n";
    private string LookTopic => link.Place + "/w";
    private string ShotTopic => link.Place + "/s";
    private string TakenTopic(string run) => link.Place + "/a/" + run;
    private string OrderTopic => link.Place + "/c";
    private string MarketTopic => link.Place + "/d";
    private string CareTopic => link.Place + "/b";
    private string CaredTopic(string run) => link.Place + "/y/" + run;
    private string AnswerTopic(string run) => link.Place + "/r/" + run;

    // ── Commands for another PARDUS ──

    /// <summary>What this PARDUS does with a command (set by the window); null: takes none.</summary>
    public static volatile Func<string, Task<(string Text, byte[]? Picture)>>? Obey;
    internal static readonly TimeSpan OrderFresh = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, DateTime> Obeyed = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<OrderAnswer>> _asked = new();
    private volatile IMqttClient? _client;

    /// <summary>The line to the others stands now.</summary>
    public static bool Up => _now?._client is { IsConnected: true };

    /// <summary>The bot does it and answers; null: no answer (closed, not on the line, an older PARDUS).</summary>
    public static Task<OrderAnswer?> OrderAsync(string name, string text, TimeSpan most) =>
        _now is { } line ? line.AskAsync(name, text, most) : Task.FromResult<OrderAnswer?>(null);

    internal async Task<OrderAnswer?> AskAsync(string name, string text, TimeSpan most)
    {
        if (_client is not { IsConnected: true } client)
            return null;
        string id = Guid.NewGuid().ToString("N");
        var answer = new TaskCompletionSource<OrderAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        _asked[id] = answer;
        try
        {
            using var stop = new CancellationTokenSource(most);
            await PublishAsync(client, OrderTopic, new Order(id, AllLogs.SafeName(name), text, _run, DateTime.UtcNow), stop.Token);
            return await answer.Task.WaitAsync(stop.Token);
        }
        catch (Exception ex) when (Broken(ex)) { return null; }
        finally { _asked.TryRemove(id, out _); }
    }

    private async Task ObeyAsync(IMqttClient client, Order order, CancellationToken stop)
    {
        if (Obey is not { } obey || !Obeyed.TryAdd(order.Id, DateTime.UtcNow))
            return;
        foreach (var old in Obeyed.Where(o => DateTime.UtcNow - o.Value > 3 * OrderFresh))
            Obeyed.TryRemove(old.Key, out _);
        try
        {
            var (text, picture) = (DateTime.UtcNow - order.At).Duration() > OrderFresh
                ? ("⏰ Bu makinenin saati ana bilgisayardan 10 dakikadan fazla farklı; güvenlik için komut yapılmadı. Makinede Windows saatini \"Şimdi eşitle\".", null)
                : await obey(order.Text);
            string to = AnswerTopic(order.From);
            await client.PublishBinaryAsync(to, link.Close(new OrderAnswer(order.Id, order.Name, text, picture), to), MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken: stop);
        }
        catch (Exception ex) when (Broken(ex)) { }
        catch (Exception ex) { Background.Fault("Uzaktan komut", ex); }
    }

    // ── The machines looked after from the main computer (RemoteCare) ──

    /// <summary>This machine's side; made for the line's run. Null: the main computer (it obeys nobody).</summary>
    internal RemoteCare? Care { get; init; }
    /// <summary>The main computer's side: its data folder; null elsewhere.</summary>
    internal string? DeskRoot { get; init; }
    internal string Run => _run;
    private readonly ConcurrentDictionary<string, Action<CareSaid>> _cares = new();

    private async Task DeskAsync(CancellationToken stop)
    {
        // Only the one PARDUS here that takes the news: two would do everything twice.
        while (DeskRoot != null && !listens())
            await Task.Delay(3000, stop);
        while (DeskRoot != null && !stop.IsCancellationRequested)
            try { await new CareDesk(DeskRoot, CareAsync, _run).ServeAsync(stop); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(5000, stop); }
    }

    /// <param name="hear">Each answer; true: that was all.</param>
    internal async Task<bool> CareAsync(CareOrder order, Func<CareSaid, bool> hear, TimeSpan most)
    {
        if (_client is not { IsConnected: true } client || System.Text.Json.JsonSerializer.Deserialize<CareAsk>(order.Body) is not { } ask)
            return false;
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _cares[ask.Id] = said => { if (hear(said)) all.TrySetResult(); };
        try
        {
            using var stop = new CancellationTokenSource(most);
            await client.PublishBinaryAsync(CareTopic, link.Close(order, CareTopic), MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken: stop.Token);
            await all.Task.WaitAsync(stop.Token);
            return true;
        }
        catch (Exception ex) when (Broken(ex)) { return false; }
        finally { _cares.TryRemove(ask.Id, out _); }
    }

    /// <summary>The computers that take the news now (not this one).</summary>
    internal List<(string Machine, bool Far)> HostsNow() =>
        [.. _hosts.Where(h => DateTime.UtcNow - h.Value.At < HostGone).Select(h => (h.Key, h.Value.Far))];

    /// <summary>That computer took something this way just now.</summary>
    internal bool Took(string who) => _took.TryGetValue(who, out var at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(90);

    /// <summary>Connects (one way, then the other) and works until the line breaks. Throws what went wrong.</summary>
    public async Task RunAsync(Action connected, CancellationToken stop)
    {
        using var client = new MqttClientFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync += e => TakeAsync(client, e.ApplicationMessage, stop);
        Exception? wrong = null;
        foreach (var way in ways)
        {
            try
            {
                using var most = CancellationTokenSource.CreateLinkedTokenSource(stop);
                most.CancelAfter(TimeSpan.FromSeconds(15));
                var said = await client.ConnectAsync(way, most.Token);
                if (said.ResultCode == MqttClientConnectResultCode.Success)
                {
                    wrong = null;
                    break;
                }
                wrong = new LoginException(said.ResultCode);
                break; // it answered: the other way says the same
            }
            catch (Exception ex) when (!stop.IsCancellationRequested) { wrong = ex; }
        }
        if (wrong != null)
            throw wrong;
        foreach (string topic in new[] { HostTopic, NewsTopic, LookTopic, TakenTopic(_run), OrderTopic, AnswerTopic(_run), MarketTopic, CareTopic, CaredTopic(_run) })
            await client.SubscribeAsync(topic, cancellationToken: stop);
        _client = client;
        connected();
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var screens = Task.WhenAll(LookAsync(client, end.Token), ShowAsync(client, end.Token), MarketAsync(client, end.Token), DeskAsync(end.Token));
        try { await NewsAsync(client, stop); }
        finally
        {
            end.Cancel();
            await screens.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        throw new IOException("Bağlantı koptu");
    }

    private async Task NewsAsync(IMqttClient client, CancellationToken stop)
    {
        while (client.IsConnected)
        {
            await Task.Delay(1000, stop);
            if (listens() && DateTime.UtcNow - _helloAt >= HelloEvery)
            {
                await PublishAsync(client, HostTopic, new HostSays(machine, far()), stop);
                _helloAt = DateTime.UtcNow;
            }
            await TellAsync(client, stop);
        }
    }

    // ── The screens (the user 2026-12-23: "canlı ekranları da yap") ──

    private DateTime _lookedAt;
    private volatile int _side;

    /// <summary>The computer: whose screen a window here shows is told, and their pictures come only while it does.</summary>
    private async Task LookAsync(IMqttClient client, CancellationToken stop)
    {
        bool takes = false;
        for (; client.IsConnected; await Task.Delay(1000, stop))
            try
            {
                // One the local network brings is answered there.
                string[] names = listens() ? [.. ScreenAsk.Looked(folder).Where(n => !AllLogsNet.TookLately(n))] : [];
                if (names.Length > 0 != takes)
                {
                    if (takes)
                        await client.UnsubscribeAsync(ShotTopic, stop);
                    else
                        await client.SubscribeAsync(ShotTopic, cancellationToken: stop);
                    takes = !takes;
                }
                if (names.Length > 0)
                    await PublishAsync(client, LookTopic, new Look(names, names.Length > 1 ? ScreenAsk.ManySide : ScreenAsk.PoolSide), stop);
            }
            catch (Exception ex) when (Broken(ex) && !stop.IsCancellationRequested) { }
    }

    /// <summary>The machine: a picture about every second while somebody looks; the next one only when the server has the last
    /// (a slow line brings fewer pictures, not old ones).</summary>
    private async Task ShowAsync(IMqttClient client, CancellationToken stop)
    {
        for (; client.IsConnected; await Task.Delay(300, stop))
            try
            {
                if (DateTime.UtcNow - _lookedAt > ScreenAsk.Looking || Me() is not { Length: > 0 } name || ScreenAsk.Camera is not { } camera)
                    continue;
                var next = Task.Delay(700, stop);
                if (await Task.Run(() => camera(_side), stop) is { } picture)
                    await client.PublishBinaryAsync(ShotTopic, link.Close(new Shot(name, picture), ShotTopic), MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken: stop);
                await next;
            }
            catch (Exception ex) when (Broken(ex) && !stop.IsCancellationRequested) { }
    }

    /// <summary>The market one bot read, for the others that read it (<see cref="Bot.MarketTogether"/>).</summary>
    internal sealed record MarketSaid(string Run, Bot.MarketTogether.Said Said);

    private async Task MarketAsync(IMqttClient client, CancellationToken stop)
    {
        for (; client.IsConnected; await Task.Delay(300, stop))
            try
            {
                if (Bot.MarketTogether.Take(DateTime.Now) is { } said)
                    await PublishAsync(client, MarketTopic, new MarketSaid(_run, said), stop);
            }
            catch (Exception ex) when (Broken(ex) && !stop.IsCancellationRequested) { }
    }

    private static string Me() => AllLogs.CardNow()?.Name is { Length: > 0 } name ? AllLogs.SafeName(name) : "";

    private static bool Broken(Exception ex) => ex is IOException or UnauthorizedAccessException or OperationCanceledException or MQTTnet.Exceptions.MqttCommunicationException or InvalidOperationException;

    private Task PublishAsync<T>(IMqttClient client, string topic, T said, CancellationToken stop) =>
        client.PublishBinaryAsync(topic, link.Close(said, topic), cancellationToken: stop);

    /// <summary>This bot's news to the computers that take it; what none answered for stays and goes again.</summary>
    private async Task TellAsync(IMqttClient client, CancellationToken stop)
    {
        // A computer on the local network has it all already; one far off hasn't.
        bool near = AllLogs.CutOff(DateTime.UtcNow);
        if (!HostsNow().Any(h => h.Far || near))
            return;
        bool withCard = DateTime.UtcNow - _cardAt >= CardEvery;
        if (AllLogs.LiveNews(withCard, MostLetters) is not { } news)
            return;
        // Not answered: the same number goes again only with the same lines, so a new number each time; the computer
        // finds lines it has by itself.
        long no = Interlocked.Increment(ref _no);
        var answer = _answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _waitsFor, no);
        await PublishAsync(client, NewsTopic, new Told(_run, no, news), stop);
        await Task.WhenAny(answer.Task, Task.Delay(AnswerMost, stop));
        if (withCard)
            _cardAt = DateTime.UtcNow;
        if (answer.Task.IsCompleted)
            AllLogs.LiveTaken(news);
    }

    private long _waitsFor;

    private async Task TakeAsync(IMqttClient client, MqttApplicationMessage message, CancellationToken stop)
    {
        try
        {
            string topic = message.Topic;
            var bytes = message.Payload.ToArray();
            if (topic == HostTopic)
            {
                if (link.Open<HostSays>(bytes, topic) is { Machine.Length: > 0 } host && host.Machine != machine)
                    _hosts[host.Machine] = (host.Far, DateTime.UtcNow);
            }
            else if (topic == LookTopic)
            {
                if (Me() is { Length: > 0 } me && link.Open<Look>(bytes, topic) is { Names: not null } look && look.Names.Contains(me))
                    (_side, _lookedAt) = (Math.Clamp(look.Side, 320, ScreenAsk.LocalSide), DateTime.UtcNow);
            }
            else if (topic == ShotTopic)
            {
                if (listens() && link.Open<Shot>(bytes, topic) is { Name: not null } shot && ScreenAsk.Wanted(folder, shot.Name))
                    ScreenAsk.Save(ScreenAsk.LocalShot(folder, shot.Name), shot.Jpeg);
            }
            else if (topic == MarketTopic)
            {
                if (link.Open<MarketSaid>(bytes, topic) is { Said.Market.Length: > 0 } read && read.Run != _run)
                    Bot.MarketTogether.Heard(read.Said, DateTime.UtcNow);
            }
            else if (topic == OrderTopic)
            {
                // Not waited for: the line goes on meanwhile.
                if (link.Open<Order>(bytes, topic) is { Id.Length: > 0, Text.Length: > 0 and <= 1000, From.Length: > 0 } order && order.From != _run && Me() is { Length: > 0 } mine
                    && string.Equals(order.Name, mine, StringComparison.OrdinalIgnoreCase))
                    Background.Forget(Task.Run(() => ObeyAsync(client, order, stop), CancellationToken.None), "Anlık takip emri");
            }
            else if (topic == CareTopic)
            {
                if (Care is { } care && link.Open<CareOrder>(bytes, topic) is { Body: not null, Sign: not null, Key: not null, From.Length: > 0 } wanted && wanted.From != _run)
                    Background.Forget(Task.Run(async () =>
                    {
                        try
                        {
                            if (await care.TakeAsync(wanted) is not { } said)
                                return;
                            string to = CaredTopic(wanted.From);
                            await client.PublishBinaryAsync(to, link.Close(said, to), MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken: stop);
                        }
                        catch (Exception ex) when (Broken(ex)) { }
                        catch (Exception ex) { Background.Fault("Uzaktan bakım", ex); }
                    }, CancellationToken.None), "Anlık takip");
            }
            else if (topic == CaredTopic(_run))
            {
                if (link.Open<CareSaid>(bytes, topic) is { Id: not null, Text: not null } said && _cares.TryGetValue(said.Id, out var hear))
                    hear(said);
            }
            else if (topic == AnswerTopic(_run))
            {
                if (link.Open<OrderAnswer>(bytes, topic) is { Id: not null, Text: not null } said && _asked.TryGetValue(said.Id, out var waits))
                    waits.TrySetResult(said);
            }
            else if (topic == TakenTopic(_run))
            {
                if (link.Open<Taken>(bytes, topic) is { } taken && taken.Run == _run)
                {
                    _took[taken.Machine] = DateTime.UtcNow;
                    if (taken.No == Interlocked.Read(ref _waitsFor))
                        _answer?.TrySetResult();
                }
            }
            else if (topic == NewsTopic && listens() && link.Open<Told>(bytes, topic) is { Run.Length: > 0, News: { Name.Length: > 0 and <= 40, Lines: not null } } told && told.Run != _run)
            {
                if (Keep(told))
                    await PublishAsync(client, TakenTopic(told.Run), new Taken(told.Run, told.No, machine), stop);
            }
        }
        catch (Exception ex) when (Broken(ex)) { }
    }

    /// <summary>A bot's news into the folder the window reads. True: it is there (now or already).</summary>
    internal bool Keep(Told told)
    {
        lock (_saving)
        {
            if (_last.TryGetValue(told.Run, out long last) && told.No <= last)
                return true; // come twice
            string name = AllLogs.SafeName(told.News.Name);
            Directory.CreateDirectory(folder);
            if (!File.Exists(Path.Combine(folder, name + AllLogs.StatusEnd)) && Directory.GetFiles(folder, "*" + AllLogs.LogEnd).Length >= MostBots)
                return false;
            // The local network brings the same bot here itself: this is for another computer.
            if (!AllLogsNet.TookLately(name))
                AllLogs.Save(folder, new BotNews(name, Fresh(told.News.Lines, AllLogs.LastSaved(folder, name)),
                    told.News.Card is { } card ? card with { Via = "anlık" } : null, AllLogs.SafeName(told.News.Before ?? "")));
            _last[told.Run] = told.No;
            return true;
        }
    }

    /// <summary>Without the lines the file has: another way (the pool, the local network) may have brought them.</summary>
    internal static string[] Fresh(string[] lines, string? last)
    {
        if (lines.Length == 0 || last == null)
            return lines;
        string bare = last.TrimEnd('\r', '\n');
        bool known = lines.Any(l => l.TrimEnd('\r', '\n') == bare),
            older = MachineNotes.Dated(lines[0]) && MachineNotes.Dated(last) && string.CompareOrdinal(lines[0], 0, last, 0, 21) < 0;
        return known || older ? MachineNotes.New(lines, last) : lines;
    }

    internal sealed class LoginException(MqttClientConnectResultCode code) : IOException(code is MqttClientConnectResultCode.BadUserNameOrPassword or MqttClientConnectResultCode.NotAuthorized
        ? "Kullanıcı adı ya da şifre kabul edilmedi." : "Sunucu kabul etmedi (" + code + ").");

    /// <summary>On the server's own computer straight to it; from everywhere else through the tunnel, like a web page.</summary>
    internal static MqttClientOptions[] Ways(LiveLink link, int here)
    {
        var way = new MqttClientOptionsBuilder().WithClientId("p" + Guid.NewGuid().ToString("N")[..16])
            .WithCredentials(link.User, link.Password).WithCleanSession().WithKeepAlivePeriod(TimeSpan.FromSeconds(30)).WithTimeout(TimeSpan.FromSeconds(10));
        return
        [
            here > 0 ? way.WithTcpServer("127.0.0.1", here).Build()
                : way.WithWebSocketServer(o => o.WithUri($"wss://{link.Host}/{link.Place}/m")).WithTlsOptions(o => o.UseTls()).Build(),
        ];
    }

    // ── This PARDUS's one line ──

    private static volatile LiveLine? _now;
    /// <summary>One for the whole run of PARDUS: what was done once isn't done again after the line broke.</summary>
    private static RemoteCare? _care;
    private static readonly string CareRun = NewRun();
    private static CancellationTokenSource _again = new();
    private static int _started;
    private static FileStream? _held;

    /// <summary>For the settings page.</summary>
    public static volatile string Status = "Kapalı.";
    public static event Action<string>? Said;

    /// <summary>The news reaches that computer over the server: the pool needn't carry it there.</summary>
    public static bool Reaches(string machine) => _now?.Took(machine) == true;

    /// <summary>The user changed the settings: tried at once.</summary>
    public static void Again() => Interlocked.Exchange(ref _again, new CancellationTokenSource()).Cancel();

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            Background.Forget(Task.Run(KeepUpAsync), "Anlık takip bağlantısı");
            Background.Forget(Task.Run(ServeAsync), "Anlık takip sunucusu");
        }
    }

    /// <summary>One PARDUS on a computer takes the news (two windows would write every line twice).</summary>
    private static bool Listens()
    {
        if (!AllLogs.Listening)
            return false;
        if (_held != null)
            return true;
        try
        {
            _held = new FileStream(Path.Combine(AllLogs.HostFolder, "anlik.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The server's port here; 0: it isn't in this PARDUS.</summary>
    private static volatile int _here;
    /// <summary>For the settings page, on the server's computer: is it reached from outside.</summary>
    public static volatile string ServerStatus = "";

    /// <summary>On the server's computer: the key for looking after the machines can't be opened by this Windows.</summary>
    public static volatile bool CareKeyLost;

    /// <summary>On the computer the user chose: the server and its tunnel, kept up; a new address is written for the pool.</summary>
    private static async Task ServeAsync()
    {
        string root = ProfileStore.Directory;
        FileStream? held = null;
        int failed = 0;
        string toldWrong = "";
        while (true)
        {
            var link = LiveLink.Read(root);
            if (!link.RunsOn(Environment.MachineName))
            {
                ServerStatus = "";
                held?.Dispose();
                held = null;
                await Task.Delay(3000);
                continue;
            }
            try { held ??= new FileStream(Path.Combine(root, "anlik-sunucu.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ServerStatus = "Sunucu bu bilgisayardaki öbür PARDUS'ta.";
                await Task.Delay(5000);
                continue;
            }
            try
            {
                link = LiveLink.Signed(root, link, CareDesk.PublicKey(root));
                CareKeyLost = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or System.Security.Cryptography.CryptographicException)
            {
                // The line works without it; the machines can't be looked after until the user has it made anew.
                if (!CareKeyLost && ex is (FormatException or System.Security.Cryptography.CryptographicException))
                    Said?.Invoke("⚠ Uzaktan bakım anahtarı açılamıyor (Windows yeniden kurulmuş olabilir). \"Anlık takip\" penceresinden yenileyebilirsin.");
                CareKeyLost = ex is FormatException or System.Security.Cryptography.CryptographicException;
                Background.Quiet("Uzaktan bakım anahtarı", ex);
            }
            LiveHost? host = null;
            var left = LiveTunnel.Left(root, out int port);
            try
            {
                try { host = await LiveHost.StartAsync(link, port); }
                catch (System.Net.Sockets.SocketException) when (port > 0)
                {
                    left?.Dispose();
                    left = null;
                    host = await LiveHost.StartAsync(link);
                }
                _here = host.Port;
                Again();
                while (Still())
                {
                    var kept = left;
                    left = null;
                    try
                    {
                        await TunnelAsync(root, link, host, kept, Still, () =>
                        {
                            failed = 0;
                            toldWrong = "";
                        });
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        ServerStatus = "Dışarıdan ulaşılamıyor: " + ex.Message;
                        if (failed == 3 && toldWrong != ex.Message)
                            Said?.Invoke("⚠ Anlık takip tüneli açılamadı; uzaktaki günlükler havuzdan geliyor. " + (toldWrong = ex.Message));
                        // Not too often: Cloudflare gives only so many addresses.
                        var until = DateTime.UtcNow.AddSeconds(Math.Min(600, 15 * Math.Pow(2, Math.Min(6, failed))));
                        while (DateTime.UtcNow < until && Still())
                            await Task.Delay(2000);
                    }
                }
            }
            catch (Exception ex)
            {
                ServerStatus = "Sunucu açılamadı: " + ex.Message;
                await Task.Delay(15_000);
            }
            finally
            {
                _here = 0;
                left?.Dispose();
                if (host != null)
                    await host.DisposeAsync();
            }

            bool Still() => LiveLink.Read(root) with { Host = "", Care = "" } == link with { Host = "", Care = "" };
        }
    }

    /// <summary>One tunnel, from its opening until it no longer brings anyone (then it throws) or isn't wanted.</summary>
    private static async Task TunnelAsync(string root, LiveLink link, LiveHost host, LiveTunnel? kept, Func<bool> still, Action reached)
    {
        if (!File.Exists(LiveTunnel.ProgramPath(root)))
            ServerStatus = "Cloudflare programı iniyor (56 MB)…";
        using var most = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        string program = await LiveTunnel.ProgramAsync(root, most.Token);
        ServerStatus = "Tünel açılıyor…";
        using var tunnel = kept ?? LiveTunnel.Open(root, program, host.DoorPort);
        if (kept == null)
        {
            await tunnel.ConnectAsync(most.Token);
            ServerStatus = "Cloudflare adresi hazırlıyor (20 dakikayı bulabilir)…";
            // Asked for too early, "no such name" would be remembered for a while.
            await Task.Delay(8000);
        }
        // Cloudflare opens a new address minutes late (December 2026: 4 to 17), so one is given up only after long.
        var since = DateTime.UtcNow;
        bool open = false, known = tunnel.Address == link.Host;
        while (still())
        {
            if (!tunnel.Alive)
                throw new IOException("Tünel kapandı.");
            if (await ReachedAsync(tunnel.Address, link))
            {
                since = DateTime.UtcNow;
                if (!open)
                {
                    if (!LiveLink.Moved(root, link, tunnel.Address))
                        return;
                    open = true;
                    reached();
                    ServerStatus = $"Öbür bilgisayarlara açık ✓ ({DateTime.Now:HH:mm})";
                    Said?.Invoke("⚡ Anlık takip: bu bilgisayar sunucu, tünel açıldı.");
                }
            }
            else if (DateTime.UtcNow - since > TimeSpan.FromMinutes(open || known ? 6 : 40))
                throw new IOException("Tünelin adresi cevap vermiyor.");
            for (int i = 0; i < (open && DateTime.UtcNow - since < TimeSpan.FromSeconds(5) ? 30 : 8) && still() && tunnel.Alive; i++)
                await Task.Delay(2000);
        }
    }

    private static async Task<bool> ReachedAsync(string address, LiveLink link)
    {
        try
        {
            using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            return await web.GetStringAsync($"https://{address}/{link.Place}/ok") == "ok";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return false; }
    }

    private static async Task KeepUpAsync()
    {
        int failed = 0;
        bool told = false;
        string toldWrong = "";
        while (true)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(_again.Token);
            var link = Link();
            try
            {
                int here = _here;
                if (!link.Set || here == 0 && !link.Ready)
                {
                    Status = link.Set ? $"Sunucunun ({link.Server}) adresi bekleniyor…" : "Kapalı.";
                    failed = 0;
                    await Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
                    continue;
                }
                Status = "Bağlanıyor…";
                var line = new LiveLine(link, AllLogs.HostFolder, Environment.MachineName, Listens, () => AllLogsNet.HostAddress() == null, Ways(link, here))
                {
                    // Neither the server's computer nor the one the virtual machines are on is looked after from elsewhere.
                    Care = here > 0 || link.RunsOn(Environment.MachineName) || Machines.Here ? null
                        : _care ??= new RemoteCare(ProfileStore.Directory, CareRun, Me, text => Said?.Invoke(text)),
                    DeskRoot = here > 0 ? ProfileStore.Directory : null,
                };
                var work = line.RunAsync(() =>
                {
                    _now = line;
                    Status = $"Bağlı ✓ ({DateTime.Now:HH:mm})";
                    failed = 0;
                    toldWrong = "";
                    if (!told)
                        Said?.Invoke("⚡ Anlık takip sunucusuna bağlanıldı.");
                    told = true;
                }, stop.Token);
                // Changed on another computer (the pool brought it): with the new settings from the start.
                while (await Task.WhenAny(work, Task.Delay(5000, stop.Token)) != work && !stop.IsCancellationRequested)
                    if (Link() != link)
                        stop.Cancel();
                await work;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { failed = 0; }
            catch (Exception ex)
            {
                failed++;
                Status = "Bağlanamadı: " + ex.Message;
                // One short break says nothing: the pool carries the logs meanwhile.
                if (failed == 3 && toldWrong != ex.Message)
                    Said?.Invoke("⚠ Anlık takip sunucusuna bağlanılamadı; günlükler havuzdan gidiyor. " + (toldWrong = ex.Message));
                _now = null;
                var until = DateTime.UtcNow.AddSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Min(6, failed))));
                try
                {
                    // A new address (the pool brought it) is tried at once.
                    while (DateTime.UtcNow < until && Link() == link)
                        await Task.Delay(3000, stop.Token);
                }
                catch (OperationCanceledException) { }
            }
            finally { _now = null; }
        }

        // The server's own computer goes straight to it: the address outside doesn't matter there.
        static LiveLink Link() => LiveLink.Read(ProfileStore.Directory) is var now && _here > 0 ? now with { Host = "" } : now;
    }
}
