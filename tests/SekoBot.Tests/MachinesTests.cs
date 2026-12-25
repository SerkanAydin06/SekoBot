using SekoBot.Native;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class MachinesTests
{
    private static MachineCare.Row Row(string name, bool on, string bot = "") =>
        new(new(name, $@"C:\{name}\{name}.vmx", on, ""), bot.Length == 0 ? null : Bot(bot, ""), "");

    private static TelegramHub.Bot Bot(string name, string machine, double minutes = 0) =>
        new(name, new BotCard(name, 30, "Dövüşüyor", Tone.Green, true, 1, 1, 10, 5, 5, 1, 1, 1, 0, "10 dk", "", Machine: machine, Mode: "Farm"), TimeSpan.FromMinutes(minutes));

    [Fact]
    public void The_list_of_vmware_is_read()
    {
        const string list = """
            .encoding = "windows-1254"
            vmlist7.config = "C:\Bir\Bir.vmx"
            vmlist7.DisplayName = "Bir"
            vmlist8.config = ""
            vmlist8.DisplayName = "Silinmiş"
            vmlist15.config = "C:\Iki\Iki.vmx"
            """;
        Assert.Equal([("Bir", @"C:\Bir\Bir.vmx"), ("Iki", @"C:\Iki\Iki.vmx")], Machines.ParseInventory(list));
        Assert.Contains(@"c:\bir\bir.vmx", Machines.ParseRunning("Total running VMs: 1\r\nC:\\Bir\\Bir.vmx\r\n"));
        Assert.Single(Machines.ParseRunning("Total running VMs: 1\r\nC:\\Bir\\Bir.vmx\r\n"));
    }

    [Fact]
    public void The_windows_name_inside_is_the_last_one_its_network_card_gave()
    {
        Assert.Equal("00:0c:29:aa:bb:cc", Machines.CardOf("ethernet0.present = \"TRUE\"\nethernet0.address = \"00:0C:29:AA:BB:CC\"\n"));
        var names = Machines.ParseLeases("""
            lease 192.168.1.5 {
            	starts 5 2026/12/25 08:56:57;
            	hardware ethernet 00:0c:29:aa:bb:cc;
            	client-hostname "ESKI";
            }
            lease 192.168.1.5 {
            	hardware ethernet 00:0c:29:aa:bb:cc;
            	uid 01:00:0c:29:aa:bb:cc;
            	client-hostname "YENI";
            }
            """);
        Assert.Equal("YENI", names["00:0c:29:aa:bb:cc"]);
    }

    [Fact]
    public void The_bot_in_a_machine_is_the_one_that_tells_its_name()
    {
        var m = new Machines.Machine("Bir", "x.vmx", true, "PC-1");
        Assert.Equal("Ali", MachineCare.BotIn(m, [Bot("Can", "PC-2"), Bot("Ali", "pc-1")])!.Name);
        Assert.Null(MachineCare.BotIn(m, [Bot("Ali", "PC-1", minutes: 30)]));
        Assert.Null(MachineCare.BotIn(m with { Host = "" }, [Bot("Ali", "")]));
        // Its network card says it for certain; copies of one machine share the name.
        var sure = Bot("Can", "PC-1") with { Card = Bot("Can", "PC-1").Card with { Cards = ["00:0c:29:aa:bb:02"] } };
        Assert.Null(MachineCare.BotIn(m with { Card = "00:0c:29:aa:bb:01" }, [sure]));
        Assert.Equal("Can", MachineCare.BotIn(m with { Host = "", Card = "00:0C:29:aa:bb:02" }, [sure])!.Name);
        Assert.Equal(["", "", "PC-2"], Machines.Told([m, m with { Name = "Iki" }, m with { Host = "PC-2" }]).Select(x => x.Host));
        Assert.Null(MachineCare.BotIn(m with { On = false }, [Bot("Ali", "PC-1")]));
    }

    [Fact]
    public void Machines_are_named_loosely_and_listed_with_buttons()
    {
        List<MachineCare.Row> rows = [Row("Klon-1", true, "Ali"), Row("Klon-2", false)];
        Assert.Equal("Klon-1", Assert.Single(MachineCare.Meant("klon 1", rows)).Machine.Name);
        Assert.Equal(2, MachineCare.Meant("hepsi", rows).Count);
        Assert.Empty(MachineCare.Meant("klon", rows));
        Assert.Empty(MachineCare.Meant("", rows));
        var (text, buttons) = MachineCare.List(rows);
        Assert.Contains("Klon-1: Açık · Ali · Farm", text);
        Assert.Contains("Klon-2: Kapalı", text);
        Assert.Equal(["sor makinekapat Klon-1", "makineac Klon-2"], buttons[0].Select(b => b.Command));
        Assert.Equal("makinekapat Klon-1", TelegramHub.Question("sor makinekapat Klon-1")!.Value.Buttons[0][0].Command);
    }

    [Fact]
    public void The_work_to_begin_can_be_named()
    {
        Assert.Null(MainForm.WorkMeant("basla"));
        Assert.Null(MainForm.WorkMeant("basla ali"));
        Assert.NotNull(MainForm.WorkMeant("başla balık"));
        Assert.NotEqual(MainForm.WorkMeant("basla pazar"), MainForm.WorkMeant("basla farm"));
        var (what, names) = TelegramHub.Parse("/basla ali pazar", ["Ali", "Can"])!.Value;
        Assert.Equal("basla pazar", what);
        Assert.Equal(["Ali"], names);
        Assert.Equal("basla", TelegramHub.Parse("/basla ali", ["Ali", "Can"])!.Value.What);
    }
}
