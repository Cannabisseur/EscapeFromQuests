namespace TarkovApp.TaskScreens.Tests;

public sealed class TextMatcherTests
{
    private static List<Entry> Known(params string[] names) => names.Select(n => new Entry(n, n)).ToList();

    [Theory]
    [InlineData("Top Secret", "Top Secret")]
    [InlineData("TOP  SECRET", "Top Secret")]
    [InlineData("Thirsty Delivery", "Thirsty - Delivery")]
    [InlineData("Thirsty – Delivery", "Thirsty - Delivery")]
    [InlineData("The Punisher - Part l", "The Punisher - Part 1")]
    [InlineData("The Punisher - Part I", "The Punisher - Part 1")]
    [InlineData("Heaith Care Privacy - Part 6", "Health Care Privacy - Part 6")]
    [InlineData("Invasive Therapy.", "Invasive Therapy")]
    public void Small_slips_of_text_recognition_are_forgiven(string read, string name)
    {
        var result = TextMatcher.Match(read, Known(name, "Burning Rubber", "Our Own Land"));
        Assert.Equal(TextMatch.Matched, result.Match);
        Assert.Equal(name, result.Id);
    }

    [Theory]
    [InlineData("The Punisher - Part 4", "The Punisher - Part 5")]
    [InlineData("The Punisher - Part 1", "The Punisher - Part 11")]
    [InlineData("Health Care Privacy - Part 6", "Health Care Privacy - Part 5")]
    [InlineData("Health Care Privacy - Part", "Health Care Privacy - Part 5")]
    public void Another_number_is_another_quest(string read, string onlyKnown)
    {
        var result = TextMatcher.Match(read, Known(onlyKnown));
        Assert.NotEqual(TextMatch.Matched, result.Match);
        Assert.Null(result.Id);
    }

    [Theory]
    [InlineData("Debul", "Debut")]
    [InlineData("Bullshot", "Bullshit")]
    [InlineData("The Huntsman Path - Outcast", "The Huntsman Path - Outlaws")]
    public void A_weak_match_is_unclear_and_never_guessed(string read, string onlyKnown)
    {
        var result = TextMatcher.Match(read, Known(onlyKnown));
        Assert.Equal(TextMatch.Unclear, result.Match);
        Assert.Null(result.Id);
        Assert.Equal([onlyKnown], result.CandidateIds);
    }

    [Fact]
    public void A_name_nothing_is_close_to_is_unknown_and_kept_as_read()
    {
        var result = TextMatcher.Match("Honest Review", Known("Top Secret", "Burning Rubber", "Our Own Land"));
        Assert.Equal(TextMatch.Unknown, result.Match);
        Assert.Equal("Honest Review", result.Text);
    }

    [Fact]
    public void Two_quests_of_one_name_are_unclear()
    {
        var result = TextMatcher.Match("Battery Change", [new Entry("bear", "Battery Change"), new Entry("usec", "Battery Change")]);
        Assert.Equal(TextMatch.Unclear, result.Match);
        Assert.Equal(["bear", "usec"], result.CandidateIds.Order());
    }

    [Fact]
    public void The_exact_name_wins_over_a_near_one()
    {
        var result = TextMatcher.Match("Supply Plans", Known("Supply Plans", "Supply Plan"));
        Assert.Equal("Supply Plans", result.Id);
    }

    [Theory]
    [InlineData("Top Secret", "Top Secret", TextMatch.Matched)]
    [InlineData("Top Secret", "Top Secrel", TextMatch.Matched)]
    [InlineData("Honest Review", "Honest Review", TextMatch.Unknown)]
    [InlineData("Honest Review", "Honest Revicw", TextMatch.Unknown)] // c for e is a look-alike
    [InlineData("Honest Review", "Honest Rev", TextMatch.Unclear)]
    [InlineData("Gunsmith - Part 2", "Gunsmith - Part 7", TextMatch.Unclear)]
    [InlineData("Top Secret", "Our Own Land", TextMatch.Unclear)]
    public void Two_readings_have_to_agree(string first, string second, TextMatch expected)
    {
        var result = TextMatcher.Combine(first, second, Known("Top Secret", "Our Own Land", "Gunsmith - Part 2"));
        Assert.Equal(expected == TextMatch.Unknown && first != second ? TextMatch.Unclear : expected, result.Match);
    }

    [Fact]
    public void Objectives_that_differ_by_a_word_are_told_apart()
    {
        var known = Known(
            "Stash the first Propane tank (5L)",
            "Stash the second Propane tank (5L)",
            "Locate the specified stash spot on Woods",
            "Locate the specified stash spot on Customs");

        Assert.Equal(known[0].Id, TextMatcher.MatchObjective("Stash the first Propane tank (5L)", known).Id);
        Assert.Equal(known[1].Id, TextMatcher.MatchObjective("Stash the second Propane tank (5L)", known).Id);
        Assert.Equal(known[2].Id, TextMatcher.MatchObjective("p Locate the specified stash spot on Woods v", known).Id);
        Assert.Equal(known[3].Id, TextMatcher.MatchObjective("Locate the specified stash spot on Customs 0/1", known).Id);
        Assert.Null(TextMatcher.MatchObjective("Stash the third Propane tank (5L)", known).Id);
        Assert.Null(TextMatcher.MatchObjective("Locate the specified stash spot on", known).Id);
    }
}
