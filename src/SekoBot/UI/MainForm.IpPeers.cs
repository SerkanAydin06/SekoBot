using SekoBot.Bot;
using SekoBot.Native;

namespace SekoBot.UI;

/// <summary>
/// One internet address, one game (the user 2026-12-21): this PARDUS tells the user's other machines its address and
/// hears theirs (<see cref="IpPeers"/>). While another machine is in its game with the same address this one doesn't
/// open the game, log in or choose its character; two in with one address: the one in later is stopped and closed, and
/// opened again (the same character and work) once no other machine has been on its address for a while. Only with the
/// setting "Aynı IP'den girişi yasakla" (<see cref="Config.BotProfile.ForbidSameIp"/>, on unless turned off).
/// </summary>
internal sealed partial class MainForm
{
    private IpPeers? _peers;
    private DateTime _inSinceUtc = DateTime.MinValue, _clashSince = DateTime.MinValue, _ipFreeSince = DateTime.MinValue;
    private string _peersTold = "", _takenTold = "";
    private bool _clashClosed;
    private DateTime _papersAt = DateTime.MinValue;
    private List<MachineNotes.Paper> _papers = [];
    private (int Mode, bool Work, string Character, uint Pid) _clashWork;

    /// <summary>Two in with one address this long (both have heard each other) before this one goes out.</summary>
    internal static readonly TimeSpan ClashFor = TimeSpan.FromSeconds(12);

    private void StartPeers()
    {
        _peers = new IpPeers(Environment.MachineName + "#" + Instance.Number);
        Background.Forget(Task.Run(() =>
        {
            if (IpPeers.Allow() is { } said)
                PostLog(said);
        }), "IP denetimi güvenlik duvarı izni");
    }

    /// <summary>This game in (logged in: the world, or the character select).</summary>
    private bool GameInNow(BotEngine e)
    {
        if (!Win32.IsWindow(e.Window.Handle))
            return false;
        if (_profile.ScreenPlay)
            return e.VisionInGame();
        var w = e.World;
        return w != null && w.MapName.Length > 0 && !BotEngine.IsLoginScreen(w.MapName) && !w.MapName.StartsWith('_')
               || e.CharSelectNow() != null;
    }

    /// <summary>Every 2 s: what this one says, what the others say, a clash dealt with.</summary>
    private void PeersTick()
    {
        if (_peers is not { } peers || _link is not { } link)
            return;
        var now = DateTime.Now;
        bool inGame = _engine is { } e && GameInNow(e);
        if (!inGame)
            _inSinceUtc = DateTime.MinValue;
        else if (_inSinceUtc == DateTime.MinValue)
            _inSinceUtc = DateTime.UtcNow;
        string character = _engine?.CharacterName is { Length: > 0 } name ? name : _lastCharacter;
        peers.Tell(link.PublicIp, character, inGame, _inSinceUtc);
        var heardHere = peers.Others(now);
        // Through the pool too: a machine whose VPN cuts it off from the local network (the user 2026-12-22).
        string root = Config.ProfileStore.Directory;
        MachineNotes.HostBeat(root, now);
        MachineNotes.Write(root, new IpPeers.Note(IpPeers.Hello, peers.Key, Environment.MachineName, link.PublicIp, character, inGame, _inSinceUtc), now);
        var papers = now - _papersAt >= TimeSpan.FromSeconds(20) ? MachineNotes.Others(root, peers.Key) : null;
        if (papers != null)
        {
            _papersAt = now;
            _papers = papers;
            MachineNotes.IntoAllLogs(papers, AllLogs.HostFolder);
        }
        var others = heardHere.Concat(MachineNotes.AsPeers(_papers, heardHere, now)).ToList();

        // Which machines are heard, told when it changes (to see in the log that the notes go round).
        string heard = string.Join(", ", others.Select(p => (p.Said.Character.Length > 0 ? p.Said.Character : p.Said.Machine)
            + (heardHere.Contains(p) ? "" : " (havuzdan)")).Order());
        if (heard != _peersTold)
        {
            _peersTold = heard;
            WriteLog(heard.Length > 0 ? $"🌐 IP denetimi: öbür makineler duyuluyor ({heard})." : "🌐 IP denetimi: başka makine duyulmuyor.");
        }

        var with = IpPeers.Blocks(_profile.ForbidSameIp, others, link.PublicIp);
        if (with == null)
        {
            _clashSince = DateTime.MinValue;
            _takenTold = "";
            if (_ipFreeSince == DateTime.MinValue)
                _ipFreeSince = now;
        }
        else
            _ipFreeSince = DateTime.MinValue;

        // Both in with one address: the one in later goes out.
        if (inGame && with != null && _engine is { } game
            && IpPeers.Yields(new IpPeers.Note(IpPeers.Hello, peers.Key, "", link.PublicIp, character, true, _inSinceUtc), with))
        {
            if (_clashSince == DateTime.MinValue)
                _clashSince = now;
            if (now - _clashSince >= ClashFor && _restart == RestartStage.None && !_closeOnly)
                CloseForClash(game, with, link.PublicIp);
            return;
        }
        _clashSince = DateTime.MinValue;

        // Closed for a clash: opened again once the address has been ours alone for a while.
        if (_clashClosed && _engine == null && _restart == RestartStage.None && !_closeOnly && _ipBack == null
            && IpPeers.MayReturn(_profile.ForbidSameIp, _ipFreeSince, now, IpSteadyFor) && link.PublicIp.Length > 0)
        {
            _clashClosed = false;
            var (mode, work, who, _) = _clashWork;
            string reply = OpenGameCommand(work, _profile.ForbidSameIp ? "IP artık başka makinede yok" : "aynı IP'ye izin verildi", mode, who) ?? "Oyun zaten bağlı.";
            string text = (_profile.ForbidSameIp ? $"🌐 IP ({link.PublicIp}) {IpSteadyFor.TotalMinutes:0} dk başka makinede görülmedi. " : "🌐 Aynı IP'den girişe izin verildi. ") + reply;
            WriteLog(text);
            TellTelegram(text);
        }
        else if (_clashClosed && _engine is { } opened && opened.Window.ProcessId != _clashWork.Pid)
            _clashClosed = false; // opened meanwhile (by hand)
    }

    private void CloseForClash(BotEngine game, IpPeers.Note with, string ip)
    {
        bool work = game.BotRunning || game.Fishing || game.FishingPaused || game.ScanningMarket;
        int mode = game.Fishing || game.FishingPaused ? FishingMode : game.ScanningMarket ? MarketMode : game.BotRunning ? FarmMode : _mode;
        string character = game.CharacterName.Length > 0 ? game.CharacterName : _lastCharacter;
        _clashWork = (mode, work, character, game.Window.ProcessId);
        _clashClosed = true;
        _clashSince = DateTime.MinValue;
        _closeOnly = true;
        _restartWork = false;
        _restartPid = game.Window.ProcessId;
        _closingCharacter = character;
        StopBot("IP başka makineyle aynı", byUser: true);
        CloseGameNow(game);
        string text = $"🔴 IP aynı: {Who(with)} de {ip} ile oyunda (o daha önce girmişti). Bu oyun kapatılıyor (ayar: Aynı IP'den girişi yasakla); " +
                      $"IP {IpSteadyFor.TotalMinutes:0} dk başka makinede görülmezse oyun açılıp " +
                      (work ? $"{ModeName(mode)} devam edecek." : "girilecek (bot çalışmıyordu; başlatılmayacak).");
        WriteLog(text);
        TellTelegram(text);
    }

    private static string Who(IpPeers.Note n) => n.Character.Length > 0 ? $"{n.Character} ({n.Machine})" : n.Machine;

    /// <summary>
    /// Before opening the game, logging in or choosing the character: true (told once) while another machine is in its
    /// game with this address. An address not known yet (no answer from the internet) doesn't stop it.
    /// </summary>
    private bool IpTaken(string what)
    {
        var now = DateTime.Now;
        if (_peers is not { } peers || _link is not { PublicIp.Length: > 0 } link)
            return false;
        var heard = peers.Others(now);
        if (IpPeers.Blocks(_profile.ForbidSameIp, heard.Concat(MachineNotes.AsPeers(_papers, heard, now)), link.PublicIp) is not { } with)
            return false;
        string key = with.Key + link.PublicIp;
        if (_takenTold != key)
        {
            _takenTold = key;
            string text = $"⛔ IP aynı: {Who(with)} de {link.PublicIp} ile oyunda; {what}. IP farklı olunca devam edilecek (ayar: Aynı IP'den girişi yasakla).";
            WriteLog(text);
            TellTelegram(text);
        }
        return true;
    }
}
