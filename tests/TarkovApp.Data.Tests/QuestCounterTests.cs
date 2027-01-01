namespace TarkovApp.Data.Tests;

public sealed class QuestCounterTests
{
    private const string Prapor = "54cb50c76803fa8b248b4571";

    private const string Open =
        "Finish 5 of Prapor's quests from a certain loyalty level (tarkov.dev does not say which)";

    [Fact]
    public void The_words_say_how_sure_the_level_is()
    {
        static QuestCounter Counter(int? level, bool confirmed) =>
            new("c", Prapor, "Prapor", level, confirmed, [], "2027-01-01");

        Assert.Equal("Finish 3 of Prapor's loyalty level 2 quests", QuestCounters.Text(3, "Prapor", Counter(2, true)));
        Assert.Equal(
            "Finish 1 of Prapor's quests, probably from loyalty level 4",
            QuestCounters.Text(1, "Prapor", Counter(4, false)));
        Assert.Equal(Open, QuestCounters.Text(5, "Prapor", Counter(null, false)));
        Assert.Equal(Open, QuestCounters.Text(5, "Prapor", null));
    }

    [Fact]
    public void Every_entry_of_the_file_is_complete_and_no_trader_has_a_level_twice()
    {
        // an id that stood twice would already fail the loading
        Assert.NotEmpty(QuestCounters.Known);
        Assert.All(QuestCounters.Known.Values, counter =>
        {
            Assert.Matches("^[0-9a-f]{24}$", counter.Id);
            Assert.Matches("^[0-9a-f]{24}$", counter.Trader);
            Assert.False(string.IsNullOrWhiteSpace(counter.TraderName));
            Assert.Matches(@"^20\d\d-\d\d-\d\d$", counter.Date);
            if (counter.Level is { } level)
            {
                Assert.InRange(level, 1, 4);
                Assert.Contains(counter.Sources, source => source.StartsWith("https://", StringComparison.Ordinal));
            }
            else
            {
                Assert.False(counter.Confirmed);
            }
        });
        var levels = QuestCounters.Known.Values
            .Where(counter => counter.Level is not null)
            .Select(counter => (counter.Trader, counter.Level))
            .ToList();
        Assert.Equal(levels.Count, levels.Distinct().Count());
    }

    [Fact]
    public void A_quest_gets_the_level_only_from_a_counter_of_its_own_trader()
    {
        var counter = QuestCounters.Known.Values.Single(c => c is { Trader: Prapor, Level: 2 });
        using var folder = new TestFolder();

        // the fixture's first quest, given a counter the file knows and Prapor's real id or not
        string Condition(string trader)
        {
            string Copy(string name)
            {
                var path = System.IO.Path.Combine(folder.Path, trader + name);
                File.WriteAllText(path, Fixtures.Text(name)
                    .Replace("\"t1\"", $"\"{trader}\"")
                    .Replace("\"v1\"", $"\"{counter.Id}\""));
                return path;
            }

            var files = Fixtures.Files with { Tasks = Copy("tasks.json"), Traders = Copy("traders.json") };
            var data = TarkovData.LoadFilesAsync(GameMode.Pve, files).GetAwaiter().GetResult();
            return data.Quests.Find("q1")!.Rules.Single(rule => rule.Kind == "questCount").Text;
        }

        Assert.Equal("Finish 5 of Prapor's loyalty level 2 quests", Condition(Prapor));
        Assert.Equal(Open, Condition("t1"));
    }

    [Fact]
    public void A_listed_count_is_met_by_enough_finished_quests_and_failed_only_when_it_cannot_be_reached()
    {
        var quest = Fixture(
            """{ "type": "questPool", "variableId": "v1", "compareMethod": ">=", "value": 2, "quests": ["a", "b", "c"] }""");
        Assert.Equal(["a", "b", "c"], quest.Rules.Single(rule => rule.Kind == "questCount").Counted);
        Assert.Equal("Finish 2 of 3 certain quests of Prapor", quest.Rules.Single(rule => rule.Kind == "questCount").Text);

        bool? Met(params QuestProgress?[] states) =>
            Requirements.Evaluate(quest, new PlayerFacts { Quest = id => states[id[0] - 'a'] })
                .Single(r => r.Kind == "questCount").Met;

        Assert.True(Met(QuestProgress.Complete, null, QuestProgress.Complete));
        Assert.Null(Met(QuestProgress.Complete, null, QuestProgress.Active)); // the logs may not reach back far enough
        Assert.False(Met(QuestProgress.Complete, QuestProgress.Failed, QuestProgress.Active));
        Assert.Null(Requirements.Evaluate(quest).Single(r => r.Kind == "questCount").Met);
    }

    [Fact]
    public void A_condition_of_a_new_kind_is_said_and_never_met()
    {
        var quest = Fixture("""{ "type": "somethingNew", "value": 1 }""");

        var requirement = Requirements.Evaluate(quest).Single(r => r.Kind == "other");
        Assert.Contains("does not know", requirement.Text, StringComparison.Ordinal);
        Assert.Null(requirement.Met);
    }

    // the fixture's first quest with this as its other requirement
    private static Quest Fixture(string requirement)
    {
        using var folder = new TestFolder();
        var path = System.IO.Path.Combine(folder.Path, "tasks.json");
        const string old = """{ "type": "globalVariable", "variableId": "v1", "compareMethod": ">=", "value": 5 }""";
        Assert.Contains(old, Fixtures.Text("tasks.json"), StringComparison.Ordinal);
        File.WriteAllText(path, Fixtures.Text("tasks.json").Replace(old, requirement));
        return TarkovData.LoadFilesAsync(GameMode.Pve, Fixtures.Files with { Tasks = path })
            .GetAwaiter().GetResult().Quests.Find("q1")!;
    }

    [FullDataFact]
    public async Task Quests_of_the_real_data_name_their_level()
    {
        static string Full(string name) => System.IO.Path.Combine(FullDataFactAttribute.Folder, name);
        var data = await TarkovData.LoadFilesAsync(GameMode.Pve, new PayloadFiles(
            Full("tasks_pve.json"), Full("tasks_en_pve.json"), Full("maps.json"), Full("maps_en.json"), Full("mapcfg.json"),
            Traders: Full("traders.json")));

        string Condition(string quest) => data.Quests.All.Single(q => q.Name == quest)
            .Rules.Single(rule => rule.Kind == "questCount").Text;

        Assert.Equal("Finish 3 of Prapor's loyalty level 1 quests", Condition("Background Check"));
        Assert.Equal("Finish 5 of Prapor's loyalty level 2 quests", Condition("Job for a Patriot"));
        Assert.Equal("Finish 3 of Peacekeeper's loyalty level 4 quests", Condition("The Guide"));
        Assert.Equal("Finish 1 of Therapist's quests, probably from loyalty level 4", Condition("Crisis"));
        // the quests that count are all there, and the level of quest-counters.json fits them
        Assert.All(data.Quests.All.SelectMany(q => q.Rules).Where(rule => rule.Kind == "questCount"), rule =>
        {
            Assert.True(rule.Counted.Count >= rule.Value);
            Assert.All(rule.Counted, id => Assert.Equal(rule.TraderId, data.Quests.Find(id)!.Trader.Id));
        });
    }
}
