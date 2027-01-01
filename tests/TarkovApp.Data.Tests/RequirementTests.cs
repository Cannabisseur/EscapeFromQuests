namespace TarkovApp.Data.Tests;

public sealed class RequirementTests
{
    private static readonly TarkovData Data = Fixtures.Load();

    private static Quest Quest(string id) => Data.Quests.Find(id)!;

    [Fact]
    public void Without_facts_everything_is_unknown()
    {
        var requirements = Requirements.Evaluate(Quest("q1"));

        Assert.Equal(["level", "loyalty", "questCount"], requirements.Select(r => r.Kind));
        Assert.All(requirements, r => Assert.Null(r.Met));
        Assert.Equal(QuestAvailability.Unknown, Requirements.Availability(requirements));
        Assert.Equal("Reach level 5", requirements[0].Text);
        Assert.Equal("Prapor loyalty level 2", requirements[1].Text);
        Assert.Equal("Finish 5 of Prapor's quests from a certain loyalty level (tarkov.dev does not say which)", requirements[2].Text);
    }

    [Fact]
    public void Known_facts_decide_but_a_quest_count_stays_unknown()
    {
        var facts = new PlayerFacts { Level = 10, Loyalty = new Dictionary<string, int> { ["t1"] = 2 } };

        var requirements = Requirements.Evaluate(Quest("q1"), facts);

        Assert.Equal([true, true, null], requirements.Select(r => r.Met));
        Assert.Equal(QuestAvailability.Unknown, Requirements.Availability(requirements));
        Assert.Equal(
            QuestAvailability.Locked,
            Requirements.Availability(Requirements.Evaluate(Quest("q1"), facts with { Level = 4 })));
    }

    [Fact]
    public void Quest_rules_follow_the_listed_states()
    {
        var requirements = Requirements.Evaluate(Quest("q2"));

        Assert.Equal(["faction", "quest", "standing", "dialogue", "delay"], requirements.Select(r => r.Kind));
        Assert.Equal("Complete Delivery", requirements[1].Text);
        Assert.Equal("q1", requirements[1].QuestId);
        Assert.Equal("BTR Driver standing below 0", requirements[2].Text);
        Assert.Equal("Talk to BTR Driver", requirements[3].Text);
        Assert.Equal("Appears 10 hours after its other requirements are met", requirements[4].Text);

        bool? Met(string quest, QuestProgress? progress) =>
            Requirements.Evaluate(Quest(quest), new PlayerFacts { Quest = _ => progress })
                .Single(r => r.Kind == "quest").Met;

        Assert.Null(Met("q2", null)); // not in the logs is not the same as never done
        Assert.True(Met("q2", QuestProgress.Complete));
        Assert.False(Met("q2", QuestProgress.Active));
        Assert.False(Met("q2", QuestProgress.NotStarted));

        // q3 needs q2 started or failed.
        Assert.True(Met("q3", QuestProgress.Active));
        Assert.True(Met("q3", QuestProgress.Complete));
        Assert.True(Met("q3", QuestProgress.Failed));
        Assert.False(Met("q3", QuestProgress.NotStarted));
    }

    [Fact]
    public void Standing_and_faction_are_compared()
    {
        var facts = new PlayerFacts
        {
            Faction = "usec",
            Standing = new Dictionary<string, double> { ["t2"] = 0.2 },
        };

        var requirements = Requirements.Evaluate(Quest("q2"), facts);

        Assert.True(requirements[0].Met);
        Assert.False(requirements[2].Met); // below 0 wanted
        Assert.Equal(QuestAvailability.Locked, Requirements.Availability(requirements));
    }

    [Fact]
    public void No_rules_means_available() =>
        Assert.Equal(QuestAvailability.Available, Requirements.Availability([]));
}
