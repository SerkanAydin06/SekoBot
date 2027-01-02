using SekoBot.Bot;
using SekoBot.Config;
using SekoBot.Native;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

public class AccountTests
{
    [Fact]
    public void The_password_is_nowhere_in_plain()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(folder, AccountBook.FileName);
        try
        {
            var book = AccountBook.Load(file);
            Assert.NotNull(book.Put(" ", "x"));
            Assert.Null(book.Put("ali", ""));
            Assert.Equal("", book.Find("ali")!.Password);
            Assert.Null(book.Put(" ali ", "Gizli-123"));
            Assert.Null(book.Put("veli", "Baska-9"));
            Assert.Null(book.Current);
            book.Chosen = book.SignedIn = "ali";
            book.Entered("Can");
            string written = File.ReadAllText(file);
            Assert.DoesNotContain("Gizli", written);
            var again = AccountBook.Load(file);
            Assert.Equal("Can", again.Current!.Character);
            Assert.Equal("", again.Find("veli")!.Character);
            Assert.Equal("Gizli-123", Secret.Unprotect(again.Current.Password));
            again.Remove("ali");
            Assert.Null(AccountBook.Load(file).Current);
        }
        finally { Directory.Delete(folder, true); }
        Assert.DoesNotContain("Gizli", new TypeTextAction("Gizli-123") { Hidden = true }.ToString());
        Assert.True(RemoteCare.Secret(file));
        Assert.DoesNotContain(Pool.PoolFiles.Rules, r => r.Matches(AccountBook.FileName));
    }

    [Fact]
    public void An_account_goes_in_with_its_own_character()
    {
        var book = new AccountBook { Chosen = "yeni", SignedIn = "yeni" };
        Assert.Equal("Veli", book.CharacterFor("", "Veli", ["Veli"])); // the first time
        Assert.Equal("Veli", book.CharacterFor("Ali", "Veli", ["Veli"])); // Ali is another account's
        Assert.Equal("Ali", book.CharacterFor("Ali", "Veli", ["Veli", "Ali"])); // chosen in the list then
        Assert.Equal("Ali", book.CharacterFor("Ali", "", [])); // not read yet
        // No account chosen: only with the character that was playing, as before.
        Assert.Equal("Ali", new AccountBook().CharacterFor("Ali", "Veli", ["Veli"]));
    }

    [Fact]
    public void The_accounts_take_turns_in_the_lists_order()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(folder, AccountBook.FileName);
        try
        {
            var book = AccountBook.Load(file);
            foreach (string name in new[] { "a", "b", "c", "d" })
                Assert.Null(book.Put(name, ""));
            book.Find("b")!.Hours = 0; // left out
            book.Find("c")!.Closed = DateTime.Now;
            Assert.Equal("d", book.After("a")!.Name);
            Assert.Equal("a", book.After("d")!.Name);
            Assert.Null(book.After("a", new HashSet<string> { "d" })); // the only other one couldn't be logged in with
            Assert.Equal("a", book.After("")!.Name);

            var first = book.Find("a")!;
            Assert.Equal(3, first.Hours); // the user's own example, until changed
            first.PlayedMinutes = 179;
            Assert.False(first.TurnDone);
            first.PlayedMinutes = 180;
            Assert.True(first.TurnDone);
            book.Save();
            Assert.Equal(180, AccountBook.Load(file).Find("a")!.PlayedMinutes); // goes on after a restart

            book.BeginTurn(book.Find("d")!);
            Assert.Equal("d", book.Chosen);
            Assert.Equal(0, first.PlayedMinutes);
            Assert.False(book.Find("b")!.TurnDone);

            // The user, 2027-01-01: stopped, updated or changed over half way, the time left stays.
            book.Find("d")!.PlayedMinutes = 70;
            book.BeginTurn(first);
            Assert.Equal(70, book.Find("d")!.PlayedMinutes);
            book.BeginTurn(book.Find("d")!);
            Assert.Equal(70, book.Find("d")!.PlayedMinutes);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Each_account_keeps_its_own_work()
    {
        string file = Path.Combine(Path.GetTempPath(), "sekobot-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            // A list from before there was a choice: all of them farm.
            File.WriteAllText(file, """{"Accounts":[{"Name":"bir","Hours":3,"PlayedMinutes":64},{"Name":"iki","Hours":3}],"Rotate":true}""");
            var book = AccountBook.Load(file);
            Assert.All(book.Accounts, a => Assert.Equal(Account.Farm, a.Work));
            book.Accounts[1].Work = Account.Fishing;
            book.Save();
            var again = AccountBook.Load(file);
            Assert.Equal(Account.Fishing, again.After("bir")!.Work);
            Assert.Equal(64, again.Accounts[0].PlayedMinutes);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Work_that_does_not_begin_is_tried_for_a_minute()
    {
        var at = new DateTime(2027, 1, 2, 15, 0, 0);
        Assert.Equal(SekoBot.UI.MainForm.Idle.Wait, SekoBot.UI.MainForm.NotBegun(at, at, at.AddSeconds(4)));
        Assert.Equal(SekoBot.UI.MainForm.Idle.TryAgain, SekoBot.UI.MainForm.NotBegun(at, at, at.AddSeconds(10)));
        Assert.Equal(SekoBot.UI.MainForm.Idle.Over, SekoBot.UI.MainForm.NotBegun(at, at.AddSeconds(50), at.AddSeconds(60)));
    }

    [Fact]
    public void Turns_need_two_accounts_and_go_on_with_the_one_playing()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(folder, AccountBook.FileName);
        try
        {
            var book = AccountBook.Load(file);
            Assert.Null(book.Put("a", ""));
            Assert.Null(book.Put("b", ""));
            Assert.True(book.CanRotate);
            book.Find("a")!.Hours = 0;
            Assert.False(book.CanRotate);
            book.Find("a")!.Hours = 3;
            book.Find("b")!.Character = "Veli";

            book.SetRotate(true, "Veli");
            Assert.Equal("b", book.Chosen);
            Assert.True(AccountBook.Load(file).Rotate);
            book.SetRotate(false, "Veli");
            Assert.Equal("b", book.Chosen);
            Assert.False(AccountBook.Load(file).Rotate);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_account_played_is_known_by_its_character()
    {
        var book = new AccountBook { Accounts = [new() { Name = "a", Character = "Ali" }, new() { Name = "b", Character = "Veli" }], Chosen = "a" };
        Assert.Equal("b", book.Playing("Veli")!.Name); // logged in by hand, another one chosen
        Assert.Null(book.Playing("Yeni")); // not Ali: some other account, logged in by hand
        book.Accounts[0].Character = "";
        Assert.Equal("a", book.Playing("Yeni")!.Name); // the chosen one was never in the game yet
        book.SignedIn = "b"; // its first time in the game
        Assert.Equal("b", book.Playing("Yeni")!.Name);
        Assert.Null(new AccountBook().Playing("Ali"));
    }

    [Fact]
    public void The_name_and_password_boxes_are_found()
    {
        using var frame = ScreenWindowTests.Screen(("giris-ekrani.png", 1150, 150));
        var boxes = ScreenLogin.Boxes(frame);
        Assert.NotNull(boxes);
        // Drawn at 26-55 and 90-119 of the picture at two thirds.
        Assert.InRange(boxes.Value.Name.Top, 150 + 34, 150 + 44);
        Assert.InRange(boxes.Value.Name.Bottom, 150 + 80, 150 + 92);
        Assert.InRange(boxes.Value.Password.Top, 150 + 130, 150 + 140);
        Assert.InRange(boxes.Value.Password.Bottom, 150 + 174, 150 + 188);
        Assert.Null(ScreenLogin.Boxes(ScreenWindowTests.Screen()));
    }

    [Fact]
    public void The_screen_is_still_known_with_the_name_written_and_the_mouse_on_a_box()
    {
        // 2026-12-25 16:16: the name's box paler, the mouse across the channel's lowest line; never logged in.
        using var frame = ScreenWindowTests.Screen(("giris-ekrani-yazili.png", 1157, 150));
        Assert.NotNull(ScreenLogin.Fields(frame)); // covered before a picture leaves
        var button = ScreenLogin.Button(frame);
        Assert.NotNull(button);
        Assert.InRange(button.Value.Top + button.Value.Height / 2, 770, 800);
        var boxes = ScreenLogin.Boxes(frame);
        Assert.NotNull(boxes);
        Assert.InRange(boxes.Value.Name.Top, 184, 194);
        Assert.InRange(boxes.Value.Password.Top, 280, 290);
    }

    [Theory]
    [InlineData("Şifre hatalı.", true)]
    [InlineData("Kullanıcı bulunamadı.", true)]
    [InlineData("Bu hesap engellendi.", false)]
    [InlineData("Sunucu henüz açılmadı.", false)]
    public void A_wrong_password_is_told(string text, bool wrong) => Assert.Equal(wrong, ScreenLoginSays.Wrong(text));
}
