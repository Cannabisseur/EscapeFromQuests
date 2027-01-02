namespace TarkovApp.Data.Tests;

public sealed class BringBuilderTests
{
    private static Objective Step(string id, string type, string[] items, int? count = 1, params string[] maps) => new()
    {
        Id = id,
        Type = type,
        Text = "Do " + id,
        Target = count,
        Maps = maps,
        InRaid = true,
        Items = [.. items.Select(item => new Item(item, item, item, null, count ?? 1))],
    };

    private static Quest Quest(string id, params Objective[] steps) => new()
    {
        Id = id,
        Name = id,
        Trader = new Trader("t", "Trader", null),
        Type = "other",
        Objectives = steps,
    };

    private static IReadOnlyList<BringLine> Lines(
        string map, Quest quest, Dictionary<string, ObjectiveMark>? marks = null) =>
        BringBuilder.Lines([quest], map, (_, step) => marks?.GetValueOrDefault(step));

    [Fact]
    public void Only_what_is_taken_to_this_map_is_listed()
    {
        var quest = Quest(
            "q",
            Step("plant", "plantItem", ["p"], 3, "customs"),
            Step("mark", "mark", ["marker"], null, "customs", "woods"),
            Step("use", "useItem", ["flare-a", "flare-b"], 1, "woods"),
            Step("anywhere", "useItem", ["food"]),
            Step("optional", "plantItem", ["o"], 1, "customs") with { Optional = true },
            Step("hand", "giveItem", ["h"]),
            Step("visit", "visit", [], null, "customs"));

        Assert.Equal(
            [("plant", 3, false), ("mark", 1, false), ("anywhere", 1, true)],
            Lines("customs", quest).Select(line => (line.ObjectiveId, line.Count, line.AnyMap)));
        Assert.Equal(["mark", "use", "anywhere"], Lines("woods", quest).Select(line => line.ObjectiveId));
        Assert.Equal(["flare-a", "flare-b"], Lines("woods", quest)[1].Items.Select(item => item.Id));
    }

    [Fact]
    public void Done_steps_go_and_partly_counted_ones_shrink()
    {
        var quest = Quest("q", Step("done", "plantItem", ["a"], 2, "customs"), Step("half", "plantItem", ["b"], 5, "customs"));

        var line = Assert.Single(Lines("customs", quest, new() { ["done"] = new(true, null), ["half"] = new(false, 2) }));

        Assert.Equal(("half", 3, 3), (line.ObjectiveId, line.Count, line.Items[0].Count));
    }

    [Fact]
    public void A_quest_item_says_where_it_lies_until_it_is_found()
    {
        var quest = Quest(
            "q", Step("find", "findQuestItem", ["case"], 1, "woods"), Step("leave", "plantQuestItem", ["case"], 1, "customs"));

        var before = Assert.Single(Lines("customs", quest));
        Assert.True(before.QuestItem);
        Assert.Equal(["woods"], before.FindOn);
        Assert.Null(Assert.Single(Lines("customs", quest, new() { ["find"] = new(true, null) })).FindOn);
        Assert.Empty(Lines("woods", quest));
    }

    // With every quest being done at once, the list and the map must speak of the same steps.
    [FullDataFact]
    public async Task Every_step_of_the_maps_that_takes_something_along_is_listed()
    {
        string Full(string name) => Path.Combine(FullDataFactAttribute.Folder, name);
        var data = await TarkovData.LoadFilesAsync(GameMode.Pve, new PayloadFiles(
            Full("tasks_pve.json"), Full("tasks_en_pve.json"), Full("maps.json"), Full("maps_en.json"),
            Full("mapcfg.json"), ItemsEn: Full("items_en.json"), Traders: Full("traders.json"),
            Hideout: Full("hideout.json")));
        var types = new[] { "plantItem", "plantQuestItem", "mark", "useItem" };
        var total = 0;
        foreach (var map in data.Maps.All)
        {
            var shown = data.Pins.Detail(map.Map, data.Quests.All.Select(quest => quest.Id))!;
            var expected = shown.Pins.Where(pin => types.Contains(pin.ObjectiveType)).Select(pin => (pin.QuestId!, pin.ObjectiveId!))
                .Concat(shown.Unplaced.Where(step => types.Contains(step.Type)).Select(step => (step.QuestId, step.ObjectiveId)))
                .Distinct().Order();

            var lines = BringBuilder.Lines(data.Quests.All, map.Map, (_, _) => null);

            Assert.Equal(expected, lines.Select(line => (line.QuestId, line.ObjectiveId)).Order());
            Assert.All(lines, line => Assert.True(line.Count > 0 && line.Items.Count > 0, $"{line.QuestName}: {line.Text}"));
            total += lines.Count;
        }

        Assert.True(total > 200, $"{total} steps");
    }
}
