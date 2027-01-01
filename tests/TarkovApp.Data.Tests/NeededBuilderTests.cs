namespace TarkovApp.Data.Tests;

public sealed class NeededBuilderTests
{
    private const string Roubles = "5449016a4bdc2d6f028b456f";

    private static Item Item(string id, int count = 1, bool fir = false) => new(id, id, id, null, count, fir);

    private static Objective Objective(string id, string type, string[] items, int? count = 1, bool fir = false) => new()
    {
        Id = id,
        Type = type,
        Text = "Do " + id,
        Target = count,
        FoundInRaid = fir,
        Items = [.. items.Select(item => Item(item, count ?? 1, fir))],
    };

    private static Objective Hand(string id, string item, int count = 1, bool fir = false) =>
        Objective(id, "giveItem", [item], count, fir);

    private static Quest Quest(string id, params Objective[] objectives) => new()
    {
        Id = id,
        Name = id,
        Trader = new Trader("t", "Trader", null),
        Type = "other",
        Objectives = objectives,
        RequiredKeys = [.. objectives.SelectMany(o => o.RequiredKeys.SelectMany(g => g)).Distinct().Select(k => Item(k))],
    };

    private static UnlockRule Needs(string quest, params string[] statuses) =>
        new() { Kind = "quest", Text = quest, QuestId = quest, Statuses = statuses };

    private static HideoutStation Station(string id, params Item[][] levels) =>
        new(id, id, [.. levels.Select((items, index) => new HideoutLevel(index + 1, items))]);

    private static NeededLists Build(
        Quest[] quests, NeededScope scope = NeededScope.All, Dictionary<string, QuestProgress>? states = null,
        Dictionary<(string, string), ObjectiveMark>? marks = null, string? faction = null,
        HideoutStation[]? hideout = null, Dictionary<string, int>? built = null) =>
        NeededBuilder.Build(quests, hideout ?? [], new NeededInput
        {
            Quest = id => states?.GetValueOrDefault(id) ?? QuestProgress.NotStarted,
            Objective = (quest, objective) => marks?.GetValueOrDefault((quest, objective)),
            Faction = faction,
            HideoutLevel = station => built?.TryGetValue(station, out var level) == true ? level : null,
        }, scope);

    private static (string, int, int)[] Counts(IReadOnlyList<NeededRow> rows) =>
        [.. rows.Select(row => (row.Item.Id, row.Need, row.NeedFir))];

    [Fact]
    public void Hand_ins_count_and_their_finds_do_not()
    {
        var quest = Quest("q", Objective("find", "findItem", ["a"], 3, fir: true), Hand("give", "a", 3, fir: true));

        var row = Assert.Single(Build([quest]).Items);

        Assert.Equal(("a", 3, 3), (row.Item.Id, row.Need, row.NeedFir));
        Assert.Equal(("quest", "q", 3, true), (row.Sources[0].Kind, row.Sources[0].Id, row.Sources[0].Count, row.Sources[0].FoundInRaid));
    }

    [Fact]
    public void Quests_that_share_an_item_add_up()
    {
        var lists = Build([Quest("q1", Hand("o", "a", 2, fir: true)), Quest("q2", Hand("o", "a", 5))]);

        Assert.Equal([("a", 7, 2)], Counts(lists.Items));
        Assert.Equal(2, lists.Items[0].Sources.Count);
    }

    [Fact]
    public void Ticked_objectives_go_and_partly_counted_ones_shrink()
    {
        var quest = Quest("q", Hand("done", "a", 4), Hand("half", "b", 5), Hand("all", "c", 2));
        var lists = Build([quest], marks: new()
        {
            [("q", "done")] = new(true, 4),
            [("q", "half")] = new(false, 2),
            [("q", "all")] = new(false, 2),
        });

        Assert.Equal([("b", 3, 0)], Counts(lists.Items));
    }

    [Fact]
    public void Any_of_these_stays_a_row_of_its_own()
    {
        var quest = Quest("q", Objective("o", "giveItem", ["a", "b"], 3, fir: true), Hand("p", "a", 1));

        var lists = Build([quest]);

        var choice = Assert.Single(lists.Choices);
        Assert.Equal(("items", 3, true, "Do o"), (choice.List, choice.Count, choice.FoundInRaid, choice.Text));
        Assert.Equal(["a", "b"], choice.Items.Select(item => item.Id));
        Assert.Equal([("a", 1, 0)], Counts(lists.Items));
    }

    [Fact]
    public void Money_raid_items_and_the_rest_go_to_their_own_lists()
    {
        var quest = Quest(
            "q",
            Hand("money", Roubles, 1000),
            Objective("plant", "plantItem", ["p"], 2),
            Objective("mark", "mark", ["marker"]),
            Objective("use", "useItem", ["flare-a", "flare-b"]),
            Objective("quest-item", "giveQuestItem", ["x"]),
            Objective("build", "buildWeapon", ["gun", "part"]),
            Objective("sell", "sellItem", ["s"], 10),
            Objective("lone-find", "findItem", ["f"]));

        var lists = Build([quest]);

        Assert.Equal([(Roubles, 1000, 0)], Counts(lists.Currency));
        Assert.Equal([("marker", 1, 0), ("p", 2, 0)], Counts(lists.IntoRaid));
        Assert.Equal("intoRaid", Assert.Single(lists.Choices).List);
        Assert.Empty(lists.Items);
        Assert.Empty(lists.Keys);
    }

    [Fact]
    public void A_key_is_needed_once_and_only_while_an_objective_still_wants_it()
    {
        Objective Locked(string id, params string[] keys) =>
            Objective(id, "visit", [], null) with { RequiredKeys = [keys] };
        var quests = new[]
        {
            Quest("q1", Locked("o1", "k"), Locked("o2", "k")),
            Quest("q2", Locked("o", "k"), Locked("either", "left", "right"), Locked("again", "right", "left")),
        };

        var lists = Build(quests);

        var key = Assert.Single(lists.Keys);
        Assert.Equal(("k", 1, 2), (key.Item.Id, key.Need, key.Sources.Count));
        var either = Assert.Single(lists.Choices);
        Assert.Equal(("keys", 1), (either.List, either.Count));

        var ticked = Build(quests, marks: new() { [("q1", "o1")] = new(true, null), [("q2", "o")] = new(true, null) });
        Assert.Equal(["q1"], Assert.Single(ticked.Keys).Sources.Select(source => source.Id));
    }

    [Fact]
    public void Hideout_counts_the_next_level_or_every_level_left_and_skips_built_ones()
    {
        var bench = Station("bench", [Item("a", 1)], [Item("a", 2, fir: true)], [Item("a", 4), Item(Roubles, 100)]);

        Assert.Equal([("a", 1, 0)], Counts(Build([], NeededScope.Active, hideout: [bench]).Items));
        Assert.Equal([("a", 7, 2)], Counts(Build([], hideout: [bench]).Items));

        var built = new Dictionary<string, int> { ["bench"] = 1 };
        Assert.Equal([("a", 2, 2)], Counts(Build([], NeededScope.Active, hideout: [bench], built: built).Items));
        var rest = Build([], hideout: [bench], built: built);
        Assert.Equal([("a", 6, 2)], Counts(rest.Items));
        Assert.Equal([(Roubles, 100, 0)], Counts(rest.Currency));
        Assert.Equal(["bench level 2", "bench level 3"], rest.Items[0].Sources.Select(source => source.Name));
    }

    [Fact]
    public void A_station_every_character_starts_with_begins_above_that_level()
    {
        var stash = Station("stash", [], [Item("a", 3)]) with { StartLevel = 1 };

        Assert.Equal([("a", 3, 0)], Counts(Build([], NeededScope.Active, hideout: [stash]).Items));
    }

    [Fact]
    public void Finished_and_failed_quests_are_left_out_and_the_active_scope_holds_accepted_ones_only()
    {
        var quests = new[] { "done", "failed", "running", "new" }.Select(id => Quest(id, Hand("o", id))).ToArray();
        var states = new Dictionary<string, QuestProgress>
        {
            ["done"] = QuestProgress.Complete,
            ["failed"] = QuestProgress.Failed,
            ["running"] = QuestProgress.Active,
        };

        Assert.Equal(["new", "running"], Build(quests, states: states).Items.Select(row => row.Item.Id));
        Assert.Equal(["running"], Build(quests, NeededScope.Active, states).Items.Select(row => row.Item.Id));
    }

    [Fact]
    public void Rival_quests_are_not_added_up_and_say_what_rules_them_out()
    {
        var quests = new[]
        {
            Quest("a", Hand("o", "m", 2)) with { FailsWhenComplete = ["b", "c"] },
            Quest("b", Hand("o", "m", 3, fir: true)) with { FailsWhenComplete = ["a", "c"] },
            Quest("c", Hand("o", "m", 1)) with { FailsWhenComplete = ["a", "b"] },
            Quest("d", Hand("o", "m", 4)),
        };

        var row = Assert.Single(Build(quests).Items);

        Assert.Equal((7, 3), (row.Need, row.NeedFir));
        Assert.Equal(["b", "c"], row.Sources.Single(source => source.Id == "a").NotNeededIf.Select(rival => rival.Id));
        Assert.Empty(row.Sources.Single(source => source.Id == "d").NotNeededIf);
    }

    [Fact]
    public void Two_quests_that_each_exclude_a_third_still_add_up_with_each_other()
    {
        // One way, as in the data: the chain fails when the single quest is done, not the other way round.
        var quests = new[]
        {
            Quest("single", Hand("o", "m", 3)),
            Quest("chain1", Hand("o", "m", 2)) with { FailsWhenComplete = ["single"] },
            Quest("chain2", Hand("o", "m", 2)) with { FailsWhenComplete = ["single"] },
        };

        var row = Assert.Single(Build(quests).Items);

        Assert.Equal(4, row.Need);
        Assert.Empty(row.Sources.Single(source => source.Id == "single").NotNeededIf);
        Assert.Equal("single", row.Sources.Single(source => source.Id == "chain1").NotNeededIf[0].Id);
    }

    [Fact]
    public void Once_a_side_is_finished_the_other_side_and_what_follows_it_are_dropped()
    {
        var quests = new[]
        {
            Quest("chosen"),
            Quest("lost", Hand("o", "a")) with { FailsWhenComplete = ["chosen"] },
            Quest("after-lost", Hand("o", "b")) with { Rules = [Needs("lost", "complete")] },
            Quest("after-that", Hand("o", "c")) with { Rules = [Needs("after-lost", "complete")] },
            Quest("retry", Hand("o", "d")) with { Rules = [Needs("chosen", "failed")] },
            Quest("after-chosen", Hand("o", "e")) with { Rules = [Needs("chosen", "complete")] },
        };

        var lists = Build(quests, states: new() { ["chosen"] = QuestProgress.Complete });

        Assert.Equal(["e"], lists.Items.Select(row => row.Item.Id));
    }

    [Fact]
    public void A_retry_quest_is_not_added_to_the_quest_it_retries()
    {
        var quests = new[]
        {
            Quest("first", Hand("o", "m")),
            Quest("retry", Hand("o", "m")) with { Rules = [Needs("first", "failed")] },
        };

        var row = Assert.Single(Build(quests).Items);

        Assert.Equal(1, row.Need);
        Assert.Equal("first", row.Sources.Single(source => source.Id == "retry").NotNeededIf[0].Id);
    }

    [Fact]
    public void The_other_faction_is_left_out_when_known_and_never_added_up_when_not()
    {
        var quests = new[]
        {
            Quest("bear", Hand("o", "a", 2)) with { Faction = "BEAR", Name = "Kit" },
            Quest("usec", Hand("o", "a", 3)) with { Faction = "USEC", Name = "Kit" },
            Quest("any", Hand("o", "a", 1)),
        };

        Assert.Equal([("a", 3, 0)], Counts(Build(quests, faction: "BEAR").Items));
        var unknown = Assert.Single(Build(quests).Items);
        Assert.Equal(4, unknown.Need);
        Assert.Equal(["any", "Kit (BEAR)", "Kit (USEC)"], unknown.Sources.Select(source => source.Name));
    }
}
