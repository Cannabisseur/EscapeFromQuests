namespace TarkovApp.Data.Tests;

public sealed class GuideBuilderTests
{
    private static readonly TarkovData Data = Fixtures.Load();

    private static IReadOnlyList<GuideStepData> Steps(string quest) =>
        GuideBuilder.Steps(Data.Quests.Find(quest)!, Data.Maps, Data.Items);

    private static Objective Step(string id, string type, string? item = null, string? map = null) => new()
    {
        Id = id,
        Type = type,
        Text = id,
        InRaid = map is not null,
        Maps = map is null ? [] : [map],
        Items = item is null ? [] : [new Item(item, item, item, null)],
    };

    private static Quest Made(params Objective[] objectives) => new()
    {
        Id = "made",
        Name = "Made up",
        Trader = new Trader("t", "T", null),
        Type = "other",
        Objectives = objectives,
    };

    private static string[] Order(params Objective[] objectives) =>
        [.. GuideBuilder.Ordered(Made(objectives), Data.Maps).Select(o => o.Id)];

    [Fact]
    public void A_step_has_the_keys_items_and_marked_places_that_the_data_gives_it()
    {
        var steps = Steps("q1");

        Assert.Equal(["o1", "o2"], steps.Select(s => s.Objective.Id));
        var find = steps[0];
        Assert.Equal("i-key", Assert.Single(Assert.Single(find.KeyGroups)).Id);
        Assert.Equal("i-key", Assert.Single(find.Keys).Id);
        Assert.Equal("qi1", Assert.Single(find.Items).Id);
        Assert.Empty(find.Bring);
        var place = Assert.Single(find.Places);
        Assert.Equal("customs", place.Map);
        Assert.Equal("Ground", place.Floor);

        // what is planted is not carried in from the stash by the mark/plant rule, and one-floor maps name no floor
        var plant = steps[1];
        Assert.Equal("factory", Assert.Single(plant.Maps).Map);
        Assert.NotEmpty(plant.Places);
        Assert.All(plant.Places, p => Assert.Null(p.Floor));
    }

    [Fact]
    public void A_named_exit_is_a_place_of_its_step()
    {
        var extract = Steps("q2").Single(s => s.Objective.Type == "extract");

        var exit = Data.Maps.Find("customs")!.Extracts.Single(e => e.Key == "ZB");
        var place = Assert.Single(extract.Places);
        Assert.Equal((exit.Position.X, exit.Position.Z), (place.X, place.Z));
        Assert.Null(GuideBuilder.Missing(Steps("q2"), _ => false, Data.Maps)); // kills and exits are no marked places
    }

    [Fact]
    public void A_point_upstairs_is_on_that_floor()
    {
        var customs = Data.Maps.Find("customs")!;

        Assert.Equal("2nd Floor", GuideBuilder.FloorName(customs, 0, 4, 0));
        Assert.Equal("Ground", GuideBuilder.FloorName(customs, 500, 4, 500)); // outside the 2nd floor's rectangle
        Assert.Null(GuideBuilder.FloorName(Data.Maps.Find("factory")!, 0, 4, 0));
    }

    [Fact]
    public void What_to_bring_hand_in_and_unlock_counts_what_is_not_done()
    {
        var quest = Data.Quests.Find("q3")!;
        var steps = Steps("q3");

        var kit = GuideBuilder.Kit(quest, steps, _ => false, Data.Items);

        Assert.Empty(kit.Bring); // the only thing to carry is for an optional step
        Assert.Empty(kit.HandIn); // either of two items: a choice, not both
        var choice = Assert.Single(kit.Choices);
        Assert.Equal("handIn", choice.List);
        Assert.Equal(["i-money", "i-marker"], choice.Items.Select(i => i.Id));

        var done = GuideBuilder.Kit(quest, steps, _ => true, Data.Items);
        Assert.Empty(done.Choices);

        var planting = Made(
            Step("a", "plantItem", "m", "customs"), Step("b", "mark", "m", "customs"), Step("c", "giveItem", "g"));
        var both = GuideBuilder.Kit(planting, GuideBuilder.Steps(planting, Data.Maps, Data.Items), _ => false, Data.Items);
        var marker = Assert.Single(both.Bring);
        Assert.Equal(("m", 2), (marker.Id, marker.Count));
        Assert.Equal("g", Assert.Single(both.HandIn).Id);
        var rest = GuideBuilder.Kit(planting, GuideBuilder.Steps(planting, Data.Maps, Data.Items), id => id == "a", Data.Items);
        Assert.Equal(1, Assert.Single(rest.Bring).Count);
    }

    [Fact]
    public void What_is_not_known_is_said_in_plain_words()
    {
        Assert.Equal(
            "The data does not mark 1 of the 2 places. There is no drawing of End of the Line yet.",
            GuideBuilder.Missing(Steps("q3"), _ => false, Data.Maps));

        var visit = Made(Step("a", "visit", map: "customs"), Step("b", "visit", map: "customs"));
        var steps = GuideBuilder.Steps(visit, Data.Maps, Data.Items);
        Assert.Equal("The data marks none of the 2 places.", GuideBuilder.Missing(steps, _ => false, Data.Maps));
        Assert.Equal("The data does not mark 1 of the 2 places.", GuideBuilder.Missing(steps, id => id == "a", Data.Maps));
        Assert.Null(GuideBuilder.Missing(steps, _ => true, Data.Maps));
        Assert.Equal("The data lists no steps for this quest.", GuideBuilder.Missing([], _ => false, Data.Maps));
    }

    [Fact]
    public void A_step_comes_after_the_one_that_gets_its_item()
    {
        Assert.Equal(["find", "give"], Order(Step("give", "giveItem", "x"), Step("find", "findItem", "x")));
        Assert.Equal(
            ["findA", "giveA", "findB", "giveB"],
            Order(
                Step("giveA", "giveItem", "a"), Step("giveB", "giveItem", "b"),
                Step("findA", "findItem", "a"), Step("findB", "findItem", "b")));
        // nothing is moved when the item is got before, or never in the quest
        Assert.Equal(["find", "plant", "again"], Order(
            Step("find", "findQuestItem", "q"), Step("plant", "plantQuestItem", "q"), Step("again", "findQuestItem", "q")));
        Assert.Equal(["plant", "give"], Order(Step("plant", "plantItem", "m"), Step("give", "giveItem", "z")));
        // handing in and leaving by an exit stay where the data has them
        Assert.Equal(["give", "visit"], Order(Step("give", "giveItem", "x"), Step("visit", "visit", map: "customs")));
    }

    [Fact]
    public void Leaving_a_map_comes_after_what_has_to_be_done_there()
    {
        Assert.Equal(["find", "out", "plant"], Order(
            Step("out", "extract", map: "customs"),
            Step("find", "findQuestItem", map: "customs"),
            Step("plant", "plantItem", map: "factory")));

        // a visit the data ties to no map goes with the map its words name
        var passage = Step("passage", "visit") with { Text = "Locate the passage on Customs" };
        Assert.Equal(["passage", "out", "inside"], Order(
            Step("out", "extract", map: "customs"), Step("inside", "visit", map: "factory"), passage));

        // anything else without a map stays where it was
        var key = Step("key", "findItem") with { Text = "Obtain the key on Factory" };
        Assert.Equal(["a", "key", "b"], Order(Step("a", "visit", map: "customs"), key, Step("b", "visit", map: "customs")));
    }

    [Fact]
    public void Steps_that_jump_between_maps_are_taken_one_map_at_a_time()
    {
        Assert.Equal(
            ["w1", "w2", "c1", "c2"],
            Order(
                Step("w1", "visit", map: "woods"), Step("c1", "visit", map: "customs"),
                Step("w2", "plantItem", map: "woods"), Step("c2", "plantItem", map: "customs")));

        // steps that are at no one map keep their places
        Assert.Equal(
            ["a", "shoot", "a2", "b"],
            Order(Step("a", "visit", map: "woods"), Step("shoot", "shoot"), Step("b", "visit", map: "customs"), Step("a2", "visit", map: "woods")));
    }
}
