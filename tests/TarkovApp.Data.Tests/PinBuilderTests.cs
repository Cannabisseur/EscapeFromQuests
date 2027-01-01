using System.Text.Json.Nodes;

namespace TarkovApp.Data.Tests;

public sealed class PinBuilderTests
{
    private static readonly TarkovData Data = Fixtures.Load();
    private static readonly string[] All = ["q1", "q2", "q3"];

    private static MapDetail Detail(string map, params string[] done) => Data.Pins.Detail(map, All, done)!;

    [Fact]
    public void Exact_positions_become_objective_pins()
    {
        var pin = Assert.Single(Detail("customs").Pins, p => p.Kind == "objective");

        Assert.Equal("objective:customs:o1:0", pin.Id);
        Assert.Equal((10.0, 1.0, 20.0), (pin.X, pin.Y, pin.Z));
        Assert.Equal(("Delivery", "Find the case", "q1", "o1"), (pin.Title, pin.Subtitle, pin.QuestId, pin.ObjectiveId));
        Assert.Equal(Data.Quests.Find("q1")!.Objectives.Single(o => o.Id == "o1").Type, pin.ObjectiveType);
        Assert.NotNull(pin.ObjectiveType);

        var factory = Assert.Single(Detail("night-factory").Pins, p => p.Kind == "objective");
        Assert.Equal("objective:factory:o2:0", factory.Id);
        Assert.Equal(3, factory.Outline!.Count);
        Assert.Equal((2.0, 0.0), (factory.Top, factory.Bottom));
    }

    [Fact]
    public void Extracts_and_transits_are_always_drawn_and_far_off_points_dropped()
    {
        var pins = Data.Pins.Detail("customs", [])!.Pins;

        Assert.Equal(["extract:customs:x1:pmc", "extract:customs:x1:scav", "extract:customs:x2:scav", "transit:customs:9"], pins.Select(p => p.Id));
        var zb = pins[0];
        Assert.Equal(("ZB-1011", "PMC extract · needs a switch · needs 5000 × Roubles", "pmc"), (zb.Title, zb.Subtitle, zb.Faction));
        Assert.Null(zb.QuestId);
        Assert.Equal("Transit to Factory", pins[3].Title);
    }

    [Fact]
    public void A_named_extract_is_linked_and_not_listed_as_unplaced()
    {
        var detail = Detail("customs");

        var zb = detail.Pins.Single(p => p.Id == "extract:customs:x1:pmc:q2");
        Assert.Equal(("q2", "o5", "extract"), (zb.QuestId, zb.ObjectiveId, zb.ObjectiveType)); // claimed pins too
        Assert.EndsWith("For Hunter", zb.Subtitle, StringComparison.Ordinal);
        Assert.DoesNotContain(detail.Unplaced, u => u.ObjectiveId == "o5");
        Assert.Equal(["extract:customs:x1:pmc:q2"], Data.Pins.ObjectivePinIds("q2")["o5"]);
    }

    [Fact]
    public void Key_doors_of_needed_keys_are_pinned_once()
    {
        var detail = Detail("customs");

        var door = Assert.Single(detail.Pins, p => p.Kind == "key");
        Assert.Equal(("key:customs:l1:q1", "Dorm key", "q1", "o1"), (door.Id, door.Title, door.QuestId, door.ObjectiveId));
        Assert.Equal("Locked door · needs power · For Delivery", door.Subtitle);
        Assert.Equal(["objective:customs:o1:0", "key:customs:l1:q1"], Data.Pins.ObjectivePinIds("q1")["o1"]);
    }

    [Fact]
    public async Task Quests_that_share_an_exit_or_a_door_each_get_their_own_pin()
    {
        // Hunter needs the dorm key as a whole, and Delivery now names Hunter's exit too.
        using var folder = new TestFolder();
        var tasks = JsonNode.Parse(Fixtures.Text("tasks.json"))!;
        var quests = tasks["data"]!["tasks"]!;
        quests["q2"]!["neededKeys"] = JsonNode.Parse("""[{ "map": "m-customs", "keys": ["i-key"] }]""");
        quests["q1"]!["objectives"]!.AsArray().Add(JsonNode.Parse(
            """{ "id": "o11", "type": "extract", "description": "o11", "count": 1, "maps": ["m-customs"], "exitName": " ZB" }"""));
        var file = Path.Combine(folder.Path, "tasks.json");
        await File.WriteAllTextAsync(file, tasks.ToJsonString());
        var data = await TarkovData.LoadFilesAsync(GameMode.Pve, Fixtures.Files with { Tasks = file });

        var pins = data.Pins.Detail("customs", All)!.Pins;

        var exits = pins.Where(p => p.Kind == "extract" && p.Title == "ZB-1011" && p.Faction == "pmc").ToList();
        Assert.Equal(
            [("extract:customs:x1:pmc:q1", "q1", "o11"), ("extract:customs:x1:pmc:q2", "q2", "o5")],
            exits.Select(p => (p.Id, p.QuestId!, p.ObjectiveId!)));
        Assert.EndsWith("· For Delivery", exits[0].Subtitle, StringComparison.Ordinal);
        Assert.EndsWith("· For Hunter", exits[1].Subtitle, StringComparison.Ordinal);
        var doors = pins.Where(p => p.Kind == "key").ToList();
        Assert.Equal(["key:customs:l1:q1", "key:customs:l1:q2"], doors.Select(p => p.Id));
        Assert.Equal(["o1", null], doors.Select(p => p.ObjectiveId));

        // the quest-wide key's door belongs to every objective of the quest on this map, listed once
        Assert.Equal(["extract:customs:x1:pmc:q2", "key:customs:l1:q2"], data.Pins.ObjectivePinIds("q2")["o5"]);
        Assert.Equal(["objective:customs:o1:0", "key:customs:l1:q1"], data.Pins.ObjectivePinIds("q1")["o1"]);
        Assert.Equal(["extract:customs:x1:pmc:q1", "key:customs:l1:q1"], data.Pins.ObjectivePinIds("q1")["o11"]);
    }

    [Fact]
    public void Boss_areas_help_a_kill_but_leave_it_unplaced()
    {
        var detail = Detail("customs");

        var area = Assert.Single(detail.Pins, p => p.Kind == "boss");
        Assert.Equal(("Killa", "q2", "o3"), (area.Title, area.QuestId, area.ObjectiveId));
        Assert.Equal((5.0, 5.0), (area.X, area.Z));
        Assert.Equal(4, area.Outline!.Count);
        Assert.Equal("Spawn area: Dorms · 40 % boss chance · For Hunter", area.Subtitle);

        var kill = detail.Unplaced.Single(u => u.ObjectiveId == "o3");
        Assert.StartsWith("Any map · Target: Killa", kill.Hint, StringComparison.Ordinal);
        Assert.EndsWith("Boss spawn areas are marked", kill.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Unplaced_lists_the_maps_own_objectives_first_and_only_work_done_in_raid()
    {
        var unplaced = Detail("customs").Unplaced;

        // o3 can be done anywhere; o7 (hand-in) and o10 (sell) are not places; o1 and o5 are on the map.
        Assert.Equal(["o6", "o8", "o3"], unplaced.Select(u => u.ObjectiveId));
        Assert.Equal([false, false, true], unplaced.Select(u => u.AnyMap));
        Assert.Equal("Loot, found in raid", unplaced[0].Hint);
        Assert.Equal("No position in the data", unplaced[1].Hint);
    }

    [Fact]
    public void Finished_objectives_give_no_pins_and_no_entries()
    {
        var detail = Detail("customs", "o1", "o3", "o5", "o6", "o8");

        Assert.Empty(detail.Unplaced);
        Assert.DoesNotContain(detail.Pins, p => p.QuestId is not null);
        Assert.Equal(4, detail.Pins.Count);
        Assert.Empty(Data.Pins.ObjectivePinIds("q1", ["o1", "o2"]));
    }

    [Fact]
    public void A_map_without_a_drawing_lists_positioned_objectives_instead()
    {
        var detail = Detail("end-of-the-line");

        Assert.Empty(detail.Pins);
        var visit = detail.Unplaced.Single(u => u.ObjectiveId == "o9");
        Assert.Equal("This map has no drawing", visit.Hint);
    }

    [Fact]
    public void Rows_count_the_maps_own_work()
    {
        var rows = Data.Pins.Rows(All).ToDictionary(r => r.Map);

        Assert.Equal(["customs", "end-of-the-line", "factory", "the-lab"], rows.Keys.Order());
        Assert.Equal(4, rows["customs"].ActiveObjectives); // o1, o5, o6, o8
        Assert.Equal(4, rows["customs"].PinCount); // objective, linked extract, key door and boss area
        Assert.Equal(2, rows["factory"].ActiveObjectives);
        Assert.Equal(1, rows["end-of-the-line"].ActiveObjectives);
        Assert.False(rows["end-of-the-line"].Drawable);
        Assert.Equal(0, rows["the-lab"].ActiveObjectives);
    }

    [Fact]
    public void Pin_counts_and_ids_agree_across_maps()
    {
        Assert.Equal(3, Data.Pins.PinCount("q1")); // the case, the key door and the Factory zone
        Assert.Equal(2, Data.Pins.PinCount("q2")); // extract and boss area
        Assert.Equal(0, Data.Pins.PinCount("q3"));

        foreach (var map in Data.Maps.All)
        {
            var pins = Detail(map.Map).Pins;
            Assert.Equal(pins.Count, pins.Select(p => p.Id).Distinct().Count());
        }

        var allIds = Data.Maps.All.SelectMany(m => Detail(m.Map).Pins).Select(p => p.Id).ToHashSet();
        foreach (var quest in All)
        {
            Assert.All(Data.Pins.ObjectivePinIds(quest).SelectMany(p => p.Value), id => Assert.Contains(id, allIds));
        }
    }

    [Fact]
    public void Unknown_maps_and_quests_are_ignored()
    {
        Assert.Null(Data.Pins.Detail("nowhere", All));
        Assert.Empty(Data.Pins.Build("nowhere", All).Pins);
        Assert.Empty(Data.Pins.Build("customs", ["unknown"]).Unplaced);
    }
}
