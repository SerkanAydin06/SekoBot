using SekoBot.Bot;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>A character name read off the screen changes only when two looks in a row agree.</summary>
public class NameVoteTests
{
    [Fact]
    public void The_first_name_and_the_same_name_are_taken()
    {
        var vote = new NameVote();
        Assert.True(vote.Take(null, "HaViTi"));
        Assert.True(vote.Take("HaViTi", "HaViTi"));
        Assert.True(vote.Take("HaViTi", "HaVİTİ")); // the i's read capital: the same character
    }

    [Fact]
    public void A_misread_look_alone_is_not_taken()
    {
        // Seen 2026-12-07: "HaViTi" read "İTİ", "HZVİTİ", "!İTİ" between good looks.
        var vote = new NameVote();
        Assert.False(vote.Take("HaViTi", "İTİ"));
        Assert.True(vote.Take("HaViTi", "HaViTi"));
        Assert.False(vote.Take("HaViTi", "HZVİTİ"));
        Assert.False(vote.Take("HaViTi", "!İTİ"));
        Assert.True(vote.Take("HaViTi", "HaViTi"));
    }

    [Fact]
    public void Another_character_read_twice_in_a_row_is_taken()
    {
        var vote = new NameVote();
        Assert.False(vote.Take("HaViTi", "MoYuN"));
        Assert.True(vote.Take("HaViTi", "MoYuN"));
    }

    [Fact]
    public void The_exp_meter_keeps_counting_when_only_the_is_differ()
    {
        var m = new VisionExpMeter();
        var t0 = new DateTime(2026, 12, 7, 1, 0, 0);
        m.Add(new CharacterSheet("HaViTi", 18, 100_000, 553_730), t0);
        m.Add(new CharacterSheet("HaVİTİ", 18, 110_000, 543_730), t0.AddMinutes(1));
        Assert.Equal(10_000, m.Gained);
    }

    [Fact]
    public void A_letter_read_otherwise_is_the_same_name()
    {
        Assert.True(NameVote.Alike("HaViTi", "HZVİTİ"));
        Assert.True(NameVote.Alike("HaViTi", "İaViTi"));
        Assert.False(NameVote.Alike("HaViTi", "İTİ"));
        Assert.False(NameVote.Alike("HaViTi", "MoYuN"));
        Assert.True(NameVote.Alike("Bardolay", "Kartolaw"));
        Assert.False(NameVote.Alike("Bardolay", "BeKiRiXY"));
    }

    [Fact]
    public void The_names_end_alone_is_the_same_character_not_a_new_one()
    {
        Assert.True(NameVote.Piece("Bardolay", "olay"));
        Assert.True(NameVote.Piece("Bardolay", "'olay"));
        Assert.True(NameVote.Piece("Bardolay", "I'olay"));
        Assert.True(NameVote.Piece("Bardolay", "Bardo"));
        Assert.False(NameVote.Piece("Bardolay", "Bardolay"));
        Assert.False(NameVote.Piece("Bardolay", "ol"));
        Assert.False(NameVote.Piece("Bardolay", "Kartal"));
        Assert.False(NameVote.Piece("Bardolay", "blartolav"));
    }
}
