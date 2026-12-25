using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

public class BonusBookFilesTests
{
    [Theory]
    [InlineData("[{\"at\":\"2026-12-18\"}]")]
    [InlineData("{\"Bilezik\":[]}")]
    [InlineData("{\"shops\":5}")]
    [InlineData("{\"shops\":[7]}")]
    [InlineData("yarım")]
    public void Another_kind_of_file_is_passed_over(string json)
    {
        var book = new BonusBook();
        book.LearnFrom(json);
        Assert.Equal(0, book.Listings);
    }
}
