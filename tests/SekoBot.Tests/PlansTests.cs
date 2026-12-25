using SekoBot.Bot;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

[Collection("AllLogs")] // a broken file is written in the log
public class PlansTests
{
    // A Friday.
    private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0);
    private static Plan At(int hour, PlanDays days, DateTime? since = null) => new() { At = hour * 60, Days = days, What = "dur", Since = since ?? Now.AddDays(-9) };

    [Fact]
    public void A_plan_is_done_once_when_its_time_comes()
    {
        var plans = new List<Plan> { At(12, PlanDays.Daily) };
        var (todo, missed) = Plans.Take(plans, Now.AddSeconds(5));
        Assert.Single(todo);
        Assert.Empty(missed);
        Assert.Empty(Plans.Take(plans, Now.AddSeconds(15)).Do);
        Assert.Equal(Now.AddDays(1), Plans.Next(plans[0], Now.AddSeconds(15)));
        Assert.Single(Plans.Take(plans, Now.AddDays(1)).Do);
    }

    [Fact]
    public void Too_late_isnt_made_up_for_nor_a_time_before_it_was_made()
    {
        var plans = new List<Plan> { At(11, PlanDays.Once) };
        var (todo, missed) = Plans.Take(plans, Now);
        Assert.Empty(todo);
        Assert.Contains("atlandı", Assert.Single(missed).Result);
        Assert.False(plans[0].On);
        Assert.Null(Plans.Came(At(11, PlanDays.Daily, since: Now.AddMinutes(-5)), Now));
        // Just before midnight, seen just after.
        var night = new Plan { At = 23 * 60 + 58, Days = PlanDays.Daily, Since = Now };
        Assert.Equal(new DateTime(2026, 12, 25, 23, 58, 0), Plans.Came(night, new DateTime(2026, 12, 26, 0, 3, 0)));
    }

    [Fact]
    public void Working_days_and_weekends()
    {
        Assert.Equal(new DateTime(2026, 12, 28, 9, 0, 0), Plans.Next(At(9, PlanDays.Weekdays), Now));
        Assert.Equal(new DateTime(2026, 12, 26, 9, 0, 0), Plans.Next(At(9, PlanDays.Weekend), Now));
        Assert.Null(Plans.Next(new Plan { At = 5, On = false }, Now));
    }

    [Theory]
    [InlineData("09:00 her gün makine kapat hepsi", "Her gün 09:00 · Makineyi kapat · Bütün makineler")]
    [InlineData("9 hergün makineleri kapat", "Her gün 09:00 · Makineyi kapat · Bütün makineler")]
    [InlineData("01.30 farma başlat ali", "Bir kez 01:30 · Farma başlat · Ali")]
    [InlineData("23:30 hafta içi pazar", "Hafta içi 23:30 · Pazar takibine başlat · Bütün botlar")]
    [InlineData("7:05 makine aç klon 1", "Bir kez 07:05 · Makineyi aç · Klon-1")]
    [InlineData("08:00 ali kapat", "Bir kez 08:00 · Oyunu kapat · Ali")]
    public void Telegram_words_make_a_plan(string text, string words) =>
        Assert.Equal(words, Plans.Words(Plans.Parse(text, ["Ali", "Can"], ["Klon-1", "Klon-2"], Now).Plan!));

    [Theory]
    [InlineData("farm ali", "Saat")]
    [InlineData("25:00 farm", "Saat")]
    [InlineData("09:00 ali", "Ne yapılacağı")]
    [InlineData("09:00 farm veli", "veli")]
    [InlineData("09:00 makine kapat klon", "klon")]
    public void What_isnt_understood_is_said(string text, string wrong)
    {
        var (plan, said) = Plans.Parse(text, ["Ali", "Can"], ["Klon-1", "Klon-2"], Now);
        Assert.Null(plan);
        Assert.Contains(wrong, said);
    }

    [Fact]
    public void They_are_kept_and_a_broken_file_isnt_written_over()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("plan").FullName, "p.json");
        Assert.True(Plans.Change(all => all.AddRange([At(13, PlanDays.Daily), At(9, PlanDays.Once)]), file));
        Assert.Equal([540, 780], Plans.Load(file)!.Select(p => p.At));
        var (text, buttons) = PlansText.List(Plans.Load(file)!, "", Now);
        Assert.Contains("1 sa 0 dk sonra", text);
        Assert.StartsWith("plansil ", buttons![0][0].Command);
        File.WriteAllText(file, "{bozuk");
        Assert.Null(Plans.Load(file));
        Assert.False(Plans.Change(all => all.Clear(), file));
        Assert.Equal("{bozuk", File.ReadAllText(file));
    }
}
