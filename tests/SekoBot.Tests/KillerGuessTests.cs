using SekoBot.Bot;
using SekoBot.Memory;
using Xunit;

namespace SekoBot.Tests;

public class KillerGuessTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 14, 30, 58);
    private static OtherPlayer One(string name, double metres, int empire = 1, int pvp = 0, bool attacking = false, bool skill = false) =>
        new(name, false, new Vec3(metres * 100, 0, 0), 90, empire, pvp, Attacking: attacking, SkillOnMe: skill);

    private static KillerGuess.Near? Of(KillerGuess guess, params OtherPlayer[] players) => KillerGuess.Likeliest(guess.Around(players, default, 1, Now));

    [Fact]
    public void The_one_who_attacked_just_before_stands_out_of_a_crowd()
    {
        var guess = new KillerGuess();
        guess.Look([One("Vuran", 4, pvp: 1, attacking: true)], Now.AddSeconds(-1));
        Assert.Equal("Vuran", Of(guess, One("Alici", 1), One("Duran", 3, pvp: 1), One("Vuran", 4, pvp: 1))!.Name);
        // Long ago: nothing tells the two apart any more.
        var old = new KillerGuess();
        old.Look([One("Vuran", 4, pvp: 1, attacking: true)], Now.AddSeconds(-20));
        Assert.Null(Of(old, One("Duran", 3, pvp: 1), One("Vuran", 4, pvp: 1)));
    }

    [Fact]
    public void A_skill_meant_for_us_says_most_and_peaceful_shoppers_nothing()
    {
        Assert.Equal("Buyucu", Of(new(), One("Dusman", 2, empire: 2, attacking: true), One("Buyucu", 9, empire: 3, skill: true))!.Name);
        Assert.Null(Of(new(), One("Alici", 1, attacking: true), One("Satici", 5)));
        Assert.Null(Of(new()));
    }

    [Fact]
    public void The_death_tells_it_as_a_guess()
    {
        var note = new DeathNote(Now, "c2", 26, "", "satıcının yanında", [[1, 100, 0, 13, 582, 0], [0, 0, 0, 13, 582, 0]]);
        Assert.Equal("Büyük ihtimalle Vuran öldürdü", DeathStory.Of(note with { Suspect = "Vuran" }).Title);
        Assert.Equal("Oyuncu öldürdü: Ali", DeathStory.Of(note with { Killer = "Ali" }).Title);
        Assert.Equal("Büyük ihtimalle yanımızdaki oyuncu öldürdü", DeathStory.Of(note).Title);
    }
}
