using System.Drawing;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class AccentTests
{
    private static double Light(Color c)
    {
        static double Part(byte b) => b / 255.0 is var x && x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
    }

    private static double Contrast(Color a, Color b) => (Math.Max(Light(a), Light(b)) + 0.05) / (Math.Min(Light(a), Light(b)) + 0.05);

    [Fact]
    public void Every_colour_can_be_read_on_buttons_and_on_the_page()
    {
        foreach (var choice in Accent.All)
        {
            Color In(int r, int g, int b) => Accent.Tint(Color.FromArgb(r, g, b), choice);
            Assert.True(Contrast(In(35, 20, 0), In(212, 152, 46)) >= 4.5, choice.Name + " düğme");
            Assert.True(Contrast(In(247, 214, 140), Theme.Surface) >= 7, choice.Name + " başlık");
            Assert.True(Contrast(In(232, 180, 76), Theme.Background) >= 4.5, choice.Name + " çizgi");
        }
        Assert.Equal(Color.FromArgb(232, 180, 76).ToArgb(), Accent.Tint(Color.FromArgb(232, 180, 76), Accent.All[0]).ToArgb());
        Assert.Equal("Altın", Accent.Named("yok").Name);
    }
}
