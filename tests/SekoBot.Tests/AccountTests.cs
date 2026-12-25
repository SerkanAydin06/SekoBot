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
            Assert.NotNull(book.Put("ali", ""));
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

    [Theory]
    [InlineData("Şifre hatalı.", true)]
    [InlineData("Kullanıcı bulunamadı.", true)]
    [InlineData("Bu hesap engellendi.", false)]
    [InlineData("Sunucu henüz açılmadı.", false)]
    public void A_wrong_password_is_told(string text, bool wrong) => Assert.Equal(wrong, ScreenLoginSays.Wrong(text));
}
